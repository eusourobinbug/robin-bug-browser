using System.Text;

namespace RobinBug.Core.AdBlock;

public enum ResourceType
{
    Document, Subdocument, Script, Image, Stylesheet, XmlHttpRequest, Media, Font, Object, Ping, WebSocket, Popup, Other,
}

[Flags]
internal enum TypeMask : ushort
{
    None = 0,
    Document = 1 << 0, Subdocument = 1 << 1, Script = 1 << 2, Image = 1 << 3, Stylesheet = 1 << 4,
    XmlHttpRequest = 1 << 5, Media = 1 << 6, Font = 1 << 7, Object = 1 << 8, Ping = 1 << 9,
    WebSocket = 1 << 10, Popup = 1 << 11, Other = 1 << 12,
    DefaultNetwork = Subdocument | Script | Image | Stylesheet | XmlHttpRequest | Media | Font | Object | Ping | WebSocket | Other,
}

internal sealed class NetworkRule
{
    public required string Raw;
    public required string Pattern;      // em minúsculas, sem âncoras
    public bool HostAnchor;              // ||
    public bool StartAnchor;             // |inicio
    public bool EndAnchor;               // fim|
    public bool IsException;             // @@
    public bool Important;
    public TypeMask Types = TypeMask.DefaultNetwork;
    public bool? ThirdParty;
    public string[]? IncludeDomains;
    public string[]? ExcludeDomains;
    public bool DocumentAllow;           // @@...$document
    public bool ElemHideAllow;           // @@...$elemhide
    public bool GenericHideAllow;        // @@...$generichide
    public string[] Segments = Array.Empty<string>();
}

public readonly record struct BlockDecision(bool Blocked, string? Rule)
{
    public static readonly BlockDecision Allow = new(false, null);
}

public sealed class FilterStats
{
    public int Lines { get; set; }
    public int NetworkRules { get; set; }
    public int ExceptionRules { get; set; }
    public int CosmeticRules { get; set; }
    public int Unsupported { get; set; }
    public Dictionary<string, int> UnsupportedByReason { get; } = new();
    public TimeSpan BuildTime { get; set; }

    internal void Skip(string reason)
    {
        Unsupported++;
        UnsupportedByReason[reason] = UnsupportedByReason.GetValueOrDefault(reason) + 1;
    }
}

/// <summary>
/// Motor de filtros compatível com o subconjunto principal da sintaxe Adblock Plus / EasyList:
/// regras de rede (||dominio^, |inicio, fim|, *, ^), exceções @@, tipos de recurso, $third-party,
/// $domain=, $important, $popup, $document/$elemhide em exceções, e filtros cosméticos ##, #@#.
/// Regras não suportadas (regex /.../, $redirect, $csp, $removeparam, scriptlets ##+js, filtros
/// procedurais #?#) são ignoradas e contadas em <see cref="Stats"/>.
/// Compartilhado entre todas as abas; thread-safe para leitura depois de construído.
/// </summary>
public sealed class FilterEngine
{
    private readonly Dictionary<string, List<NetworkRule>> _byToken = new(StringComparer.Ordinal);
    private readonly List<NetworkRule> _untokenized = new();
    public CosmeticFilters Cosmetics { get; } = new();
    public FilterStats Stats { get; } = new();

    public static FilterEngine Build(IEnumerable<string> listTexts)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var engine = new FilterEngine();
        foreach (var text in listTexts)
        {
            using var reader = new StringReader(text);
            string? line;
            while ((line = reader.ReadLine()) is not null) engine.AddLine(line);
        }
        engine.Stats.BuildTime = sw.Elapsed;
        return engine;
    }

    public static FilterEngine Build(params string[] listTexts) => Build((IEnumerable<string>)listTexts);

    // ------------------------------------------------------------------ parsing

    internal void AddLine(string rawLine)
    {
        var line = rawLine.Trim();
        if (line.Length == 0 || line[0] == '!' || line[0] == '[') return;
        Stats.Lines++;

        // Cosméticos (verificar antes de rede: "##" pode conter "$").
        var cosIdx = IndexOfCosmeticSeparator(line, out var sepLen, out var sepKind);
        if (cosIdx >= 0)
        {
            if (sepKind is null) { Stats.Skip("cosmético procedural/scriptlet"); return; }
            var domains = line[..cosIdx];
            var selector = line[(cosIdx + sepLen)..].Trim();
            if (!CosmeticFilters.IsSupportedSelector(selector)) { Stats.Skip("seletor procedural"); return; }
            Cosmetics.Add(domains, selector, sepKind == "#@#");
            Stats.CosmeticRules++;
            return;
        }

        var rule = ParseNetwork(line, out var skipReason);
        if (rule is null)
        {
            if (skipReason is not null) Stats.Skip(skipReason);
            return;
        }
        if (rule.IsException) Stats.ExceptionRules++; else Stats.NetworkRules++;
        Index(rule);
    }

    private static int IndexOfCosmeticSeparator(string line, out int len, out string? kind)
    {
        len = 0; kind = null;
        // Ordem importa: separadores mais longos primeiro.
        foreach (var (sep, k) in new[] { ("#@?#", (string?)null), ("#@$#", null), ("#@%#", null), ("#?#", null), ("#$#", null), ("#%#", null), ("##+js", null), ("##^", null), ("#@#", "#@#"), ("##", "##") })
        {
            var idx = line.IndexOf(sep, StringComparison.Ordinal);
            if (idx >= 0)
            {
                len = sep.Length; kind = k;
                return idx;
            }
        }
        return -1;
    }

    internal static NetworkRule? ParseNetwork(string line, out string? skipReason)
    {
        skipReason = null;
        var raw = line;
        var isException = false;
        if (line.StartsWith("@@", StringComparison.Ordinal)) { isException = true; line = line[2..]; }

        if (line.Length >= 2 && line[0] == '/' && line.IndexOf('/', 1) > 0 && (line.EndsWith('/') || line.Contains("/$")))
        {
            skipReason = "regex";
            return null;
        }

        var rule = new NetworkRule { Raw = raw, Pattern = "", IsException = isException };

        var dollar = line.LastIndexOf('$');
        if (dollar >= 0 && dollar < line.Length - 1)
        {
            var opts = line[(dollar + 1)..];
            if (LooksLikeOptions(opts))
            {
                if (!ApplyOptions(rule, opts, out skipReason)) return null;
                line = line[..dollar];
            }
        }

        if (line.StartsWith("||", StringComparison.Ordinal)) { rule.HostAnchor = true; line = line[2..]; }
        else if (line.StartsWith('|')) { rule.StartAnchor = true; line = line[1..]; }
        if (line.EndsWith('|')) { rule.EndAnchor = true; line = line[..^1]; }

        // Curingas redundantes.
        while (line.StartsWith('*') ) { line = line[1..]; rule.HostAnchor = false; rule.StartAnchor = false; }
        while (line.EndsWith('*')) { line = line[..^1]; rule.EndAnchor = false; }

        if (line.Length == 0 && !rule.DocumentAllow && !rule.ElemHideAllow && !rule.GenericHideAllow && rule.IncludeDomains is null)
        {
            skipReason = "regra vazia";
            return null;
        }

        rule.Pattern = line.ToLowerInvariant();
        rule.Segments = rule.Pattern.Split('*', StringSplitOptions.None);
        return rule;
    }

    private static bool LooksLikeOptions(string opts)
    {
        foreach (var ch in opts)
            if (!(char.IsLetterOrDigit(ch) || ch is ',' or '~' or '-' or '_' or '=' or '|' or '.' or ':' or '/' or '*' or '[' or ']' or '+' or '@' or '$' or '?'))
                return false;
        return true;
    }

    private static readonly Dictionary<string, TypeMask> TypeNames = new(StringComparer.Ordinal)
    {
        ["script"] = TypeMask.Script, ["image"] = TypeMask.Image, ["stylesheet"] = TypeMask.Stylesheet, ["css"] = TypeMask.Stylesheet,
        ["object"] = TypeMask.Object, ["object-subrequest"] = TypeMask.Object, ["xmlhttprequest"] = TypeMask.XmlHttpRequest, ["xhr"] = TypeMask.XmlHttpRequest,
        ["subdocument"] = TypeMask.Subdocument, ["frame"] = TypeMask.Subdocument, ["ping"] = TypeMask.Ping, ["beacon"] = TypeMask.Ping,
        ["media"] = TypeMask.Media, ["font"] = TypeMask.Font, ["websocket"] = TypeMask.WebSocket, ["other"] = TypeMask.Other,
        ["popup"] = TypeMask.Popup, ["document"] = TypeMask.Document, ["doc"] = TypeMask.Document,
    };

    private static readonly HashSet<string> Unsupported = new(StringComparer.Ordinal)
    {
        "redirect", "redirect-rule", "rewrite", "csp", "removeparam", "queryprune", "replace", "header", "sitekey",
        "badfilter", "permissions", "denyallow", "to", "urltransform", "uritransform", "urlskip", "genericblock", "cookie", "jsonprune", "hls", "method", "strict1p", "strict3p", "empty", "mp4",
    };

    private static bool ApplyOptions(NetworkRule rule, string opts, out string? skipReason)
    {
        skipReason = null;
        TypeMask positive = TypeMask.None, negative = TypeMask.None;
        foreach (var rawOpt in opts.Split(','))
        {
            var opt = rawOpt.Trim().ToLowerInvariant();
            if (opt.Length == 0) continue;
            var neg = opt.StartsWith('~');
            var name = neg ? opt[1..] : opt;
            string? value = null;
            var eq = name.IndexOf('=');
            if (eq >= 0) { value = name[(eq + 1)..]; name = name[..eq]; }

            if (TypeNames.TryGetValue(name, out var t))
            {
                if (rule.IsException && !neg && t == TypeMask.Document) { rule.DocumentAllow = true; continue; }
                if (neg) negative |= t; else positive |= t;
                continue;
            }
            switch (name)
            {
                case "third-party": case "3p": rule.ThirdParty = !neg; break;
                case "first-party": case "1p": rule.ThirdParty = neg; break;
                case "domain": case "from":
                    if (value is null) { skipReason = "opção domain vazia"; return false; }
                    var inc = new List<string>(); var exc = new List<string>();
                    foreach (var d in value.Split('|'))
                    {
                        var dd = d.Trim();
                        if (dd.Length == 0) continue;
                        if (dd.Contains('*') || dd.StartsWith('/')) { skipReason = "domain com curinga/regex"; return false; }
                        if (dd.StartsWith('~')) exc.Add(dd[1..]); else inc.Add(dd);
                    }
                    if (inc.Count > 0) rule.IncludeDomains = inc.ToArray();
                    if (exc.Count > 0) rule.ExcludeDomains = exc.ToArray();
                    break;
                case "important": rule.Important = true; break;
                case "match-case": case "all": break; // casamento sempre sem diferenciar maiúsculas; "all" = padrão
                case "elemhide": case "ehide":
                    if (!rule.IsException) { skipReason = "elemhide fora de exceção"; return false; }
                    rule.ElemHideAllow = true; break;
                case "generichide": case "ghide":
                    if (!rule.IsException) { skipReason = "generichide fora de exceção"; return false; }
                    rule.GenericHideAllow = true; break;
                default:
                    skipReason = Unsupported.Contains(name) ? $"opção ${name}" : "opção desconhecida";
                    return false;
            }
        }

        if (positive != TypeMask.None) rule.Types = positive;
        else if (rule.DocumentAllow || rule.ElemHideAllow || rule.GenericHideAllow) rule.Types = TypeMask.None;
        if (negative != TypeMask.None) rule.Types &= ~negative;
        if (rule.Types == TypeMask.None && !rule.DocumentAllow && !rule.ElemHideAllow && !rule.GenericHideAllow)
        {
            skipReason = "sem tipo aplicável";
            return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ índice por token

    private void Index(NetworkRule rule)
    {
        var token = BestToken(rule);
        if (token is null) { _untokenized.Add(rule); return; }
        if (!_byToken.TryGetValue(token, out var list)) _byToken[token] = list = new List<NetworkRule>(2);
        list.Add(rule);
    }

    private static bool IsTokenChar(char c) => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '%';

    /// <summary>Token "seguro": delimitado dos dois lados no padrão (separador, âncora ou ^), nunca encostado em '*'.</summary>
    private static string? BestToken(NetworkRule rule)
    {
        var p = rule.Pattern;
        string? best = null;
        var i = 0;
        while (i < p.Length)
        {
            if (!IsTokenChar(p[i])) { i++; continue; }
            var start = i;
            while (i < p.Length && IsTokenChar(p[i])) i++;
            var end = i; // exclusivo
            var leftOk = start == 0 ? (rule.HostAnchor || rule.StartAnchor) : p[start - 1] != '*';
            var rightOk = end == p.Length ? rule.EndAnchor : p[end] != '*';
            var len = end - start;
            if (leftOk && rightOk && len >= 2 && (best is null || len > best.Length))
            {
                var tok = p[start..end];
                if (tok is not ("http" or "https" or "www" or "com")) best = tok;
            }
        }
        return best;
    }

    // ------------------------------------------------------------------ casamento

    /// <summary>Decide se a requisição deve ser bloqueada.</summary>
    /// <param name="url">URL completa da requisição.</param>
    /// <param name="sourceHost">Host da página (aba) que fez a requisição.</param>
    public BlockDecision Match(string url, string sourceHost, ResourceType type)
    {
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("ws", StringComparison.OrdinalIgnoreCase))
            return BlockDecision.Allow;

        var u = url.ToLowerInvariant();
        var (hostStart, hostEnd) = FindHost(u);
        if (hostEnd <= hostStart) return BlockDecision.Allow;
        var host = u[hostStart..hostEnd];
        sourceHost = (sourceHost ?? "").ToLowerInvariant();
        var mask = ToMask(type);
        var thirdParty = DomainUtil.IsThirdParty(host, sourceHost);

        NetworkRule? block = null, exception = null;
        foreach (var rule in Candidates(u))
        {
            if (rule.IsException)
            {
                if (exception is not null) continue;
                if ((rule.Types & mask) == 0) continue;
                if (Applies(rule, u, hostStart, hostEnd, sourceHost, thirdParty)) exception = rule;
            }
            else
            {
                if (block is { Important: true }) continue;
                if ((rule.Types & mask) == 0) continue;
                if (Applies(rule, u, hostStart, hostEnd, sourceHost, thirdParty))
                {
                    if (block is null || rule.Important) block = rule;
                }
            }
        }

        if (block is null) return BlockDecision.Allow;
        if (block.Important) return new BlockDecision(true, block.Raw);
        if (exception is not null) return BlockDecision.Allow;
        return new BlockDecision(true, block.Raw);
    }

    /// <summary>Página inteira liberada por exceção @@...$document (bloqueio e cosmético desligados).</summary>
    public bool IsDocumentAllowed(string pageUrl) => HasSpecialException(pageUrl, r => r.DocumentAllow);

    /// <summary>Filtros cosméticos desligados para a página (@@...$elemhide ou $document).</summary>
    public bool IsElemHideDisabled(string pageUrl) => HasSpecialException(pageUrl, r => r.ElemHideAllow || r.DocumentAllow);

    public bool IsGenericHideDisabled(string pageUrl) => HasSpecialException(pageUrl, r => r.GenericHideAllow);

    private bool HasSpecialException(string pageUrl, Func<NetworkRule, bool> kind)
    {
        if (string.IsNullOrEmpty(pageUrl) || !pageUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return false;
        var u = pageUrl.ToLowerInvariant();
        var (hs, he) = FindHost(u);
        if (he <= hs) return false;
        var host = u[hs..he];
        foreach (var rule in Candidates(u))
            if (rule.IsException && kind(rule) && Applies(rule, u, hs, he, host, false)) return true;
        return false;
    }

    private IEnumerable<NetworkRule> Candidates(string u)
    {
        foreach (var r in _untokenized) yield return r;
        var i = 0;
        HashSet<string>? seen = null;
        while (i < u.Length)
        {
            if (!IsTokenChar(u[i])) { i++; continue; }
            var start = i;
            while (i < u.Length && IsTokenChar(u[i])) i++;
            if (i - start < 2) continue;
            var tok = u[start..i];
            if (!_byToken.TryGetValue(tok, out var list)) continue;
            seen ??= new HashSet<string>(StringComparer.Ordinal);
            if (!seen.Add(tok)) continue;
            foreach (var r in list) yield return r;
        }
    }

    private static bool Applies(NetworkRule r, string u, int hostStart, int hostEnd, string sourceHost, bool thirdParty)
    {
        if (r.ThirdParty is { } tp && tp != thirdParty) return false;
        if (r.IncludeDomains is not null && !r.IncludeDomains.Any(d => DomainUtil.HostMatches(sourceHost, d))) return false;
        if (r.ExcludeDomains is not null && r.ExcludeDomains.Any(d => DomainUtil.HostMatches(sourceHost, d))) return false;
        if (r.Pattern.Length == 0) return true;
        return MatchPattern(r, u, hostStart, hostEnd);
    }

    internal static bool MatchPattern(NetworkRule r, string u, int hostStart, int hostEnd)
    {
        if (r.HostAnchor)
        {
            // Começa no início do host ou logo depois de um ponto dentro do host.
            for (var pos = hostStart; pos < hostEnd; pos++)
            {
                if (pos != hostStart && u[pos - 1] != '.') continue;
                if (MatchSegmentsFrom(r, u, pos)) return true;
            }
            return false;
        }
        if (r.StartAnchor) return MatchSegmentsFrom(r, u, 0);

        // Sem âncora: o primeiro segmento pode começar em qualquer lugar.
        var first = r.Segments[0];
        for (var pos = 0; pos <= u.Length; pos++)
        {
            if (first.Length > 0 && !SegmentAt(first, u, pos, out _)) continue;
            if (MatchSegmentsFrom(r, u, pos)) return true;
            if (first.Length == 0) break;
        }
        return false;
    }

    private static bool MatchSegmentsFrom(NetworkRule r, string u, int pos)
    {
        var segs = r.Segments;
        if (!SegmentAt(segs[0], u, pos, out var cur)) return false;
        for (var s = 1; s < segs.Length; s++)
        {
            var seg = segs[s];
            if (seg.Length == 0) continue;
            var found = false;
            var isLast = s == segs.Length - 1;
            for (var p = cur; p <= u.Length; p++)
            {
                if (SegmentAt(seg, u, p, out var next))
                {
                    if (isLast && r.EndAnchor && next != u.Length) continue;
                    cur = next; found = true; break;
                }
            }
            if (!found) return false;
        }
        return !r.EndAnchor || cur == u.Length || (segs.Length > 1 && segs[^1].Length == 0);
    }

    /// <summary>Casa um segmento (sem '*') exatamente na posição pos. '^' = separador ou fim da URL.</summary>
    private static bool SegmentAt(string seg, string u, int pos, out int end)
    {
        var i = pos;
        for (var k = 0; k < seg.Length; k++)
        {
            var pc = seg[k];
            if (pc == '^')
            {
                if (i == u.Length) continue; // fim da URL conta como separador
                if (!IsSeparator(u[i])) { end = -1; return false; }
                i++;
                continue;
            }
            if (i >= u.Length || u[i] != pc) { end = -1; return false; }
            i++;
        }
        end = i;
        return true;
    }

    private static bool IsSeparator(char c) =>
        !(c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-' or '.' or '%');

    private static (int start, int end) FindHost(string u)
    {
        var scheme = u.IndexOf("://", StringComparison.Ordinal);
        if (scheme < 0) return (0, 0);
        var start = scheme + 3;
        var at = -1;
        var end = start;
        while (end < u.Length && u[end] is not ('/' or '?' or '#'))
        {
            if (u[end] == '@') at = end;
            end++;
        }
        if (at >= 0) start = at + 1;
        // remove porta
        var colon = u.LastIndexOf(':', end - 1, end - start);
        if (colon > start && u[start] != '[') end = colon;
        return (start, end);
    }

    private static TypeMask ToMask(ResourceType t) => t switch
    {
        ResourceType.Document => TypeMask.Document,
        ResourceType.Subdocument => TypeMask.Subdocument,
        ResourceType.Script => TypeMask.Script,
        ResourceType.Image => TypeMask.Image,
        ResourceType.Stylesheet => TypeMask.Stylesheet,
        ResourceType.XmlHttpRequest => TypeMask.XmlHttpRequest,
        ResourceType.Media => TypeMask.Media,
        ResourceType.Font => TypeMask.Font,
        ResourceType.Object => TypeMask.Object,
        ResourceType.Ping => TypeMask.Ping,
        ResourceType.WebSocket => TypeMask.WebSocket,
        ResourceType.Popup => TypeMask.Popup,
        _ => TypeMask.Other,
    };
}
