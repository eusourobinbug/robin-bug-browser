using System.Text.Json;
using System.Text.RegularExpressions;

namespace RobinBug.Browser;

public sealed record VideoCandidate(string Url, string Label, bool Downloadable, string? Reason);

/// <summary>
/// "Salvar vídeo": só oferece arquivos de vídeo acessíveis por link direto (http/https) ou com
/// opção de download da própria página (&lt;a download&gt;). Não contorna DRM nem remonta streams
/// segmentados (blob:/MediaSource, HLS .m3u8, DASH .mpd) — esses aparecem desabilitados com o motivo.
/// </summary>
public static class VideoScanner
{
    private static readonly string[] Ext = { ".mp4", ".webm", ".mkv", ".mov", ".m4v", ".ogv", ".avi" };

    public static bool HasVideoExtension(string url)
    {
        var path = url.Split('?', '#')[0].ToLowerInvariant();
        return Ext.Any(path.EndsWith);
    }

    public static bool IsStreamingManifest(string url, string? contentType)
    {
        var path = url.Split('?')[0].ToLowerInvariant();
        var ct = (contentType ?? "").ToLowerInvariant();
        return path.EndsWith(".m3u8") || path.EndsWith(".mpd") || path.EndsWith(".ts") || path.EndsWith(".m4s")
               || ct.Contains("mpegurl") || ct.Contains("dash+xml") || ct.Contains("mp2t");
    }

    /// <summary>Remove parâmetros de faixa de bytes usados por players (ex.: &amp;range=0-1000).</summary>
    public static string StripRange(string url) => Regex.Replace(url, "([?&])(range|bytestart|byteend)=[^&]*&?", "$1").TrimEnd('&', '?');

    /// <summary>Script que lista os vídeos da página e diz se cada um é baixável.</summary>
    public const string ScanScript = """
(function(){
 var out=[];var seen={};
 function add(u,label,drm,kind){if(!u||seen[u])return;seen[u]=1;out.push({u:u,l:label||'',drm:!!drm,k:kind});}
 var vids=document.querySelectorAll('video');
 for(var i=0;i<vids.length;i++){var v=vids[i];var drm=!!v.mediaKeys;
   var src=v.currentSrc||v.src;var label=(v.videoWidth?v.videoWidth+'x'+v.videoHeight:'')+(v.duration&&isFinite(v.duration)?' · '+Math.round(v.duration)+'s':'');
   if(src)add(src,label,drm,'video');
   var ss=v.querySelectorAll('source');for(var j=0;j<ss.length;j++){add(ss[j].src,(ss[j].type||'')+' '+label,drm,'source');}}
 var as=document.querySelectorAll('a[download],a[href]');
 for(var k=0;k<as.length&&k<3000;k++){var a=as[k];var h=a.href||'';var low=h.split('?')[0].toLowerCase();
   if(a.hasAttribute('download')&&/\.(mp4|webm|mkv|mov|m4v|ogv|avi)$/.test(low))add(h,'Link de download da página',false,'download');
   else if(/\.(mp4|webm|mkv|mov|m4v|ogv)$/.test(low))add(h,'Link direto',false,'link');}
 return JSON.stringify(out);
})();
""";

    public static List<VideoCandidate> Parse(string scriptResult, IEnumerable<(string url, string type)> responses)
    {
        var list = new List<VideoCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            // ExecuteScriptAsync devolve o JSON da string retornada (string dentro de string).
            var inner = JsonSerializer.Deserialize<string>(scriptResult) ?? "[]";
            using var doc = JsonDocument.Parse(inner);
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                var u = el.GetProperty("u").GetString() ?? "";
                var label = el.GetProperty("l").GetString() ?? "";
                var drm = el.GetProperty("drm").GetBoolean();
                if (!seen.Add(u)) continue;
                list.Add(Classify(u, label, drm));
            }
        }
        catch { }

        foreach (var (url, type) in responses)
            if (seen.Add(url)) list.Add(Classify(url, "Arquivo de vídeo carregado pela página " + type, false));
        return list;
    }

    private static VideoCandidate Classify(string url, string label, bool drm)
    {
        var name = Core.Downloads.FileNameUtil.FromUrl(url);
        if (drm) return new(url, name, false, "Protegido por DRM — não é possível salvar");
        if (url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("mediasource:", StringComparison.OrdinalIgnoreCase))
            return new(url, "Vídeo em stream (blob)", false, "Stream segmentado da página — sem arquivo direto para salvar");
        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return new(url, "Vídeo embutido", false, "Vídeo embutido sem link de arquivo");
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return new(url, name, false, "Endereço não suportado");
        if (IsStreamingManifest(url, null)) return new(url, name, false, "Lista de reprodução HLS/DASH — não é um arquivo único");
        return new(url, $"{name} {label}".Trim(), true, null);
    }
}
