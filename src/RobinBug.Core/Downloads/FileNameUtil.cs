using System.Net.Http.Headers;

namespace RobinBug.Core.Downloads;

public static class FileNameUtil
{
    public static string FromUrl(string url)
    {
        try
        {
            var u = new Uri(url);
            var last = Uri.UnescapeDataString(u.Segments.LastOrDefault() ?? "").Trim('/');
            return Sanitize(string.IsNullOrWhiteSpace(last) ? u.Host : last);
        }
        catch { return "download"; }
    }

    public static string? FromContentDisposition(ContentDispositionHeaderValue? cd)
    {
        if (cd is null) return null;
        var name = cd.FileNameStar ?? cd.FileName;
        if (string.IsNullOrWhiteSpace(name)) return null;
        return Sanitize(name.Trim('"'));
    }

    public static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (clean.Length == 0) clean = "download";
        if (clean.Length > 180)
        {
            var ext = Path.GetExtension(clean);
            clean = clean[..(180 - ext.Length)] + ext;
        }
        var stem = Path.GetFileNameWithoutExtension(clean).ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "COM1" or "LPT1") clean = "_" + clean;
        return clean;
    }

    /// <summary>Nome que não colide com arquivo existente nem com download em andamento (.rbpart).</summary>
    public static string Unique(string folder, string name, Func<string, bool>? reserved = null)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        var candidate = name;
        for (var i = 1; ; i++)
        {
            var full = Path.Combine(folder, candidate);
            if (!File.Exists(full) && !File.Exists(full + ".rbpart") && !(reserved?.Invoke(candidate) ?? false)) return candidate;
            candidate = $"{stem} ({i}){ext}";
        }
    }
}
