namespace RobinBug.Core.AdBlock;

public static class DomainUtil
{
    // Sufixos públicos de dois níveis mais comuns (aproximação leve da Public Suffix List).
    private static readonly HashSet<string> TwoLevelSuffixes = new(StringComparer.Ordinal)
    {
        "com.br","net.br","org.br","gov.br","edu.br","art.br","blog.br","eco.br","emp.br","ind.br","inf.br","jus.br","leg.br","mil.br","rec.br","srv.br","tmp.br","tur.br","tv.br","app.br","dev.br","log.br",
        "co.uk","org.uk","ac.uk","gov.uk","me.uk","ltd.uk","plc.uk",
        "com.au","net.au","org.au","edu.au","gov.au",
        "co.jp","ne.jp","or.jp","ac.jp","go.jp",
        "com.ar","com.mx","com.co","com.pe","com.ve","com.uy","com.py","com.bo","com.ec","com.tr","com.cn","com.hk","com.tw","com.sg","com.my","com.ph","com.vn","com.pk","com.sa","com.eg","com.ng",
        "co.in","net.in","org.in","co.kr","or.kr","co.za","co.nz","co.id","co.il","co.th",
        "pt.pt","com.pt","org.pt","gov.pt","edu.pt",
        "github.io","gitlab.io","blogspot.com","herokuapp.com","vercel.app","netlify.app","pages.dev","workers.dev","web.app","firebaseapp.com","azurewebsites.net","cloudfront.net","appspot.com",
    };

    /// <summary>Host em minúsculas, sem ponto final e sem "www." inicial (para preferências por site).</summary>
    public static string NormalizeHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return "";
        host = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (host.Contains("://") && Uri.TryCreate(host, UriKind.Absolute, out var u)) host = u.Host;
        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }

    public static string HostOf(string? url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        return Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host.ToLowerInvariant() : "";
    }

    /// <summary>Domínio registrável (eTLD+1), ex.: img.ads.exemplo.com.br → exemplo.com.br.</summary>
    public static string RegistrableDomain(string host)
    {
        host = host.TrimEnd('.').ToLowerInvariant();
        if (host.Length == 0 || IsIpAddress(host)) return host;
        var parts = host.Split('.');
        if (parts.Length <= 2) return host;
        var lastTwo = parts[^2] + "." + parts[^1];
        if (TwoLevelSuffixes.Contains(lastTwo)) return parts.Length >= 3 ? parts[^3] + "." + lastTwo : host;
        return lastTwo;
    }

    public static bool IsThirdParty(string requestHost, string sourceHost)
    {
        if (string.IsNullOrEmpty(sourceHost) || string.IsNullOrEmpty(requestHost)) return false;
        return RegistrableDomain(requestHost) != RegistrableDomain(sourceHost);
    }

    /// <summary>true se host é igual a domain ou subdomínio dele.</summary>
    public static bool HostMatches(string host, string domain) =>
        host.Length == domain.Length ? host == domain
        : host.Length > domain.Length && host.EndsWith(domain, StringComparison.Ordinal) && host[host.Length - domain.Length - 1] == '.';

    private static bool IsIpAddress(string host) => System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _);
}
