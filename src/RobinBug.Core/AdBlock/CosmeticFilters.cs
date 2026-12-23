using System.Text;
using System.Text.Json;

namespace RobinBug.Core.AdBlock;

/// <summary>Filtros cosméticos (##seletor) — escondem anúncios e os espaços vazios que eles deixam.</summary>
public sealed class CosmeticFilters
{
    private readonly HashSet<string> _generic = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _specific = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _exceptions = new(StringComparer.Ordinal);
    private readonly HashSet<string> _globalExceptions = new(StringComparer.Ordinal);

    public int GenericCount => _generic.Count;
    public int SpecificCount => _specific.Values.Sum(s => s.Count);

    private static readonly string[] ProceduralMarkers =
    {
        ":-abp-", ":has-text(", ":contains(", ":upward(", ":xpath(", ":matches-css", ":style(", ":remove(", ":remove-attr(", ":remove-class(",
        ":min-text-length(", ":watch-attr(", ":others(", ":matches-path(", ":matches-attr(", ":matches-media(", ":matches-prop(", ":if(", ":if-not(", ":nth-ancestor(", ":spath(", ":shadow(", "+js(", ":properties(",
    };

    public static bool IsSupportedSelector(string selector)
    {
        if (selector.Length == 0 || selector.Length > 2000) return false;
        foreach (var m in ProceduralMarkers)
            if (selector.Contains(m, StringComparison.Ordinal)) return false;
        // Evita quebrar o bloco <style> com conteúdo malicioso.
        if (selector.Contains('{') || selector.Contains('}') || selector.Contains("</", StringComparison.Ordinal)) return false;
        return true;
    }

    public void Add(string domainsPart, string selector, bool isException)
    {
        var include = new List<string>();
        var exclude = new List<string>();
        foreach (var d in domainsPart.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var dd = d.ToLowerInvariant();
            if (dd.Contains('*') || dd.StartsWith('/')) continue; // curingas de entidade (ex.: google.*) não suportados
            if (dd.StartsWith('~')) exclude.Add(dd[1..]); else include.Add(dd);
        }

        if (isException)
        {
            if (include.Count == 0) _globalExceptions.Add(selector);
            foreach (var d in include) Get(_exceptions, d).Add(selector);
            return;
        }

        if (include.Count == 0)
        {
            _generic.Add(selector);
            foreach (var d in exclude) Get(_exceptions, d).Add(selector);
        }
        else
        {
            foreach (var d in include) Get(_specific, d).Add(selector);
            foreach (var d in exclude) Get(_exceptions, d).Add(selector);
        }
    }

    private static HashSet<string> Get(Dictionary<string, HashSet<string>> map, string key)
    {
        if (!map.TryGetValue(key, out var set)) map[key] = set = new HashSet<string>(StringComparer.Ordinal);
        return set;
    }

    /// <summary>Seletores finais para um host (útil para testes e diagnósticos).</summary>
    public IReadOnlyCollection<string> SelectorsFor(string host, bool includeGeneric = true)
    {
        host = host.ToLowerInvariant();
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (includeGeneric) foreach (var g in _generic) if (!_globalExceptions.Contains(g)) result.Add(g);
        foreach (var h in HostChain(host))
            if (_specific.TryGetValue(h, out var s)) result.UnionWith(s);
        foreach (var h in HostChain(host))
            if (_exceptions.TryGetValue(h, out var x)) result.ExceptWith(x);
        return result;
    }

    private static IEnumerable<string> HostChain(string host)
    {
        var h = host;
        while (h.Length > 0)
        {
            yield return h;
            var dot = h.IndexOf('.');
            if (dot < 0) yield break;
            h = h[(dot + 1)..];
        }
    }

    /// <summary>
    /// Script injetado em toda página (AddScriptToExecuteOnDocumentCreated). Contém os dados
    /// cosméticos de todos os domínios; monta o CSS do host atual dentro da página, insere com
    /// insertRule em blocos (um seletor inválido não derruba os outros) e esconde elementos cujas
    /// requisições o host bloqueou (mensagem rbBlocked) para não sobrar espaço vazio.
    /// </summary>
    public string BuildInjectionScript()
    {
        var generic = _generic.Where(g => !_globalExceptions.Contains(g)).ToArray();
        var data = new
        {
            g = generic,
            s = _specific.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()),
            x = _exceptions.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()),
        };
        var json = JsonSerializer.Serialize(data);
        var sb = new StringBuilder(json.Length + 4096);
        sb.Append("(function(){if(window.__rbCosmetic)return;window.__rbCosmetic=1;var D=");
        sb.Append(json);
        sb.Append(";");
        sb.Append(InjectionBody);
        sb.Append("})();");
        return sb.ToString();
    }

    private const string InjectionBody = """
var host=(location.hostname||'').toLowerCase();if(!host)return;
var chain=[];var h=host;while(h){chain.push(h);var i=h.indexOf('.');if(i<0)break;h=h.slice(i+1);}
var ex={};chain.forEach(function(c){(D.x[c]||[]).forEach(function(s){ex[s]=1;});});
var sel=[];var add=function(s){if(!ex[s])sel.push(s);};
if(window===window.top){D.g.forEach(add);}
chain.forEach(function(c){(D.s[c]||[]).forEach(add);});
var RULE='{display:none!important;}';
function inject(){var root=document.head||document.documentElement;if(!root)return false;
 var st=document.createElement('style');st.id='rb-cosmetic';st.setAttribute('data-rb','1');root.appendChild(st);var sh=st.sheet;
 for(var k=0;k<sel.length;k+=40){var chunk=sel.slice(k,k+40);
  try{sh.insertRule(chunk.join(',')+RULE,sh.cssRules.length);}catch(e){
   for(var j=0;j<chunk.length;j++){try{sh.insertRule(chunk[j]+RULE,sh.cssRules.length);}catch(e2){}}}}
 return true;}
if(sel.length&&!inject()){var mo=new MutationObserver(function(){if(inject())mo.disconnect();});mo.observe(document,{childList:true,subtree:true});}
var blocked={};
function collapse(url){try{var els=document.querySelectorAll('img,iframe,embed,object,video,source');
 for(var i=0;i<els.length;i++){var e=els[i];var src=e.currentSrc||e.src||e.data||'';if(src&&blocked[src]){var t=e.tagName==='SOURCE'?e.parentElement:e;if(t){t.style.setProperty('display','none','important');}}}}catch(e){}}
document.addEventListener('error',function(ev){var t=ev.target;if(t&&t.src&&blocked[t.src]){t.style.setProperty('display','none','important');}},true);
if(window.chrome&&window.chrome.webview){window.chrome.webview.addEventListener('message',function(ev){var d=ev.data;if(d&&d.rbBlocked){blocked[d.rbBlocked]=1;collapse(d.rbBlocked);}});}
document.addEventListener('DOMContentLoaded',function(){collapse();});
window.addEventListener('load',function(){collapse();});
""";
}
