using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace RobinBug.Core.Downloads;

/// <summary>Qualidade escolhida no "Salvar vídeo" para sites como YouTube, Instagram, TikTok…</summary>
public enum VideoQuality { Best, P1080, P720, P480, AudioMp3 }

public sealed record CookieRecord(string Domain, string Path, bool Secure, bool HttpOnly, DateTimeOffset? Expires, string Name, string Value);

/// <summary>
/// Integração com o yt-dlp (open source, suporta YouTube, Instagram, TikTok, Facebook, X, Twitch,
/// Reddit, Vimeo, Kwai e +1.000 sites) e com o FFmpeg (junta vídeo + áudio). Os programas ficam fora
/// do navegador: ao lado do .exe, em %LOCALAPPDATA%\RobinBugBrowser\tools, no PATH ou instalados pelo winget.
/// O yt-dlp não baixa conteúdo protegido por DRM — o erro dele é mostrado no painel.
/// </summary>
public static class YtDlp
{
    private static readonly (string host, string name)[] KnownSites =
    {
        ("youtube.com", "YouTube"), ("youtu.be", "YouTube"), ("youtube-nocookie.com", "YouTube"),
        ("instagram.com", "Instagram"), ("tiktok.com", "TikTok"), ("facebook.com", "Facebook"), ("fb.watch", "Facebook"),
        ("x.com", "X"), ("twitter.com", "X"), ("twitch.tv", "Twitch"), ("reddit.com", "Reddit"), ("redd.it", "Reddit"),
        ("vimeo.com", "Vimeo"), ("kwai.com", "Kwai"), ("dailymotion.com", "Dailymotion"), ("soundcloud.com", "SoundCloud"),
        ("pinterest.com", "Pinterest"), ("threads.net", "Threads"), ("threads.com", "Threads"), ("bilibili.com", "Bilibili"),
        ("kick.com", "Kick"), ("rumble.com", "Rumble"), ("linkedin.com", "LinkedIn"), ("tumblr.com", "Tumblr"), ("bsky.app", "Bluesky"),
    };

    /// <summary>Nome do site conhecido (ou null) para um endereço.</summary>
    public static string? SiteName(string? url)
    {
        if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        var host = u.Host.ToLowerInvariant();
        foreach (var (h, n) in KnownSites)
            if (host == h || host.EndsWith("." + h, StringComparison.Ordinal)) return n;
        return null;
    }

    // ------------------------------------------------------------------ localizar programas

    public static string? FindYtDlp() => Find("yt-dlp.exe", "yt-dlp.yt-dlp_");
    public static string? FindFfmpeg() => Find("ffmpeg.exe", "Gyan.FFmpeg");

    private static string? Find(string exe, string wingetPrefix)
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, exe),
            Path.Combine(AppContext.BaseDirectory, "tools", exe),
            Path.Combine(new AppPaths().Root, "tools", exe),
        };
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try { candidates.Add(Path.Combine(dir.Trim('"'), exe)); } catch { }
        }
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        candidates.Add(Path.Combine(local, "Microsoft", "WinGet", "Links", exe));
        foreach (var c in candidates)
            if (File.Exists(c)) return c;

        try
        {
            var pkgs = Path.Combine(local, "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(pkgs))
                foreach (var d in Directory.GetDirectories(pkgs, wingetPrefix + "*"))
                {
                    var hit = Directory.GetFiles(d, exe, SearchOption.AllDirectories).FirstOrDefault();
                    if (hit is not null) return hit;
                }
        }
        catch { }
        return null;
    }

    // ------------------------------------------------------------------ cookies

    /// <summary>Grava cookies no formato Netscape (cookies.txt) que o yt-dlp lê. Usado para sites que exigem login.</summary>
    public static void WriteCookieFile(string path, IEnumerable<CookieRecord> cookies)
    {
        var sb = new StringBuilder("# Netscape HTTP Cookie File\n# Gerado pelo Robin Bug Browser — apagado depois do download\n");
        foreach (var c in cookies)
        {
            var domain = c.Domain;
            var includeSub = domain.StartsWith('.') ? "TRUE" : "FALSE";
            var exp = c.Expires is { } e && e > DateTimeOffset.UnixEpoch ? e.ToUnixTimeSeconds() : 0;
            var prefix = c.HttpOnly ? "#HttpOnly_" : "";
            var value = c.Value.Replace("\t", " ").Replace("\n", "");
            sb.Append(CultureInfo.InvariantCulture, $"{prefix}{domain}\t{includeSub}\t{(string.IsNullOrEmpty(c.Path) ? "/" : c.Path)}\t{(c.Secure ? "TRUE" : "FALSE")}\t{exp}\t{c.Name}\t{value}\n");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    // ------------------------------------------------------------------ argumentos

    public static string FormatSelector(VideoQuality q, bool hasFfmpeg) => (q, hasFfmpeg) switch
    {
        (VideoQuality.AudioMp3, _) => "ba/b",
        (_, false) => q switch
        {
            VideoQuality.P1080 => "b[height<=1080]/b",
            VideoQuality.P720 => "b[height<=720]/b",
            VideoQuality.P480 => "b[height<=480]/b",
            _ => "b",
        },
        (VideoQuality.P1080, true) => "bv*[height<=1080]+ba/b[height<=1080]/b",
        (VideoQuality.P720, true) => "bv*[height<=720]+ba/b[height<=720]/b",
        (VideoQuality.P480, true) => "bv*[height<=480]+ba/b[height<=480]/b",
        _ => "bv*+ba/b",
    };

    public static string QualityLabel(VideoQuality q) => q switch
    {
        VideoQuality.Best => "Melhor qualidade (vídeo + áudio)",
        VideoQuality.P1080 => "Até 1080p",
        VideoQuality.P720 => "Até 720p",
        VideoQuality.P480 => "Até 480p",
        VideoQuality.AudioMp3 => "Só o áudio (MP3)",
        _ => q.ToString(),
    };

    public static List<string> BuildArgs(string url, string folder, VideoQuality q, string? ffmpeg, long rateBytesPerSec, string? cookieFile)
    {
        var args = new List<string>
        {
            "--newline", "--progress", "--no-colors", "--encoding", "utf-8", "--no-playlist", "--no-mtime", "--continue",
            "--windows-filenames", "--trim-filenames", "180",
            "--no-simulate",
            "--print", "before_dl:RBINFO|%(id)s|%(extractor_key)s|%(title)s",
            "--print", "after_move:RBPATH|%(filepath)s",
            "--progress-template", "download:RBPROG|%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s",
            "-P", folder,
            "-o", "%(title).150B [%(id)s].%(ext)s",
            "-f", FormatSelector(q, ffmpeg is not null),
        };
        if (ffmpeg is not null)
        {
            args.Add("--ffmpeg-location"); args.Add(ffmpeg);
            if (q == VideoQuality.AudioMp3) { args.Add("-x"); args.Add("--audio-format"); args.Add("mp3"); }
            else { args.Add("--merge-output-format"); args.Add("mp4"); }
        }
        if (rateBytesPerSec > 0) { args.Add("-r"); args.Add(rateBytesPerSec.ToString(CultureInfo.InvariantCulture)); }
        if (cookieFile is not null) { args.Add("--cookies"); args.Add(cookieFile); }
        args.Add("--");
        args.Add(url);
        return args;
    }

    // ------------------------------------------------------------------ execução

    /// <summary>Executa o download de um item Kind=Site. Cancelar o token mata o processo (o yt-dlp retoma o .part depois).</summary>
    public static async Task RunAsync(DownloadItem item, long rateBytesPerSec, CancellationToken ct)
    {
        var exe = FindYtDlp() ?? throw new InvalidOperationException("yt-dlp não encontrado. Instale com: winget install yt-dlp.yt-dlp");
        var ffmpeg = FindFfmpeg();
        Directory.CreateDirectory(item.Folder);

        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        foreach (var a in BuildArgs(item.Url, item.Folder, item.Quality, ffmpeg, rateBytesPerSec, item.CookieFile)) psi.ArgumentList.Add(a);

        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var errors = new StringBuilder();
        var part = 0;
        proc.OutputDataReceived += (_, e) => { if (e.Data is not null) HandleLine(item, e.Data, ref part); };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            if (e.Data.Contains("ERROR", StringComparison.OrdinalIgnoreCase)) lock (errors) errors.AppendLine(e.Data);
            else if (e.Data.StartsWith("WARNING", StringComparison.Ordinal) && item.Info is null) item.Info = e.Data.Length > 160 ? e.Data[..160] : e.Data;
        };
        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        using (ct.Register(() => { try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { } }))
        {
            await proc.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        ct.ThrowIfCancellationRequested();

        if (proc.ExitCode != 0)
        {
            var err = errors.ToString().Trim();
            throw new InvalidOperationException(FriendlyError(err));
        }
        if (File.Exists(item.FullPath))
        {
            var len = new FileInfo(item.FullPath).Length; // arquivo final (vídeo + áudio juntos)
            item.TotalBytes = len;
            item.ReceivedBytes = len;
        }
        item.SpeedBytesPerSec = 0;
    }

    internal static void HandleLine(DownloadItem item, string line, ref int part)
    {
        if (line.StartsWith("RBINFO|", StringComparison.Ordinal))
        {
            var p = line.Split('|', 4);
            if (p.Length == 4)
            {
                item.SiteVideoId = p[1];
                item.SiteName = p[2];
                item.FileName = FileNameUtil.Sanitize(p[3]);
            }
        }
        else if (line.StartsWith("RBPATH|", StringComparison.Ordinal))
        {
            var path = line[7..].Trim();
            item.Folder = Path.GetDirectoryName(path) ?? item.Folder;
            item.FileName = Path.GetFileName(path);
        }
        else if (line.StartsWith("RBPROG|", StringComparison.Ordinal))
        {
            var p = line.Split('|');
            if (p.Length < 6) return;
            var done = ParseLong(p[1]);
            var total = ParseLong(p[2]) ?? ParseLong(p[3]);
            if (done is { } d && d < item.ReceivedBytes / 2 && item.ReceivedBytes > 0) { part++; item.Info = $"Baixando parte {part + 1} (vídeo e áudio separados, depois juntados)"; }
            if (done is { } dd) item.ReceivedBytes = dd;
            if (total is { } t && t > 0) item.TotalBytes = t;
            if (double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var speed)) item.SpeedBytesPerSec = speed;
        }
        else if (line.StartsWith("[Merger]", StringComparison.Ordinal) || line.StartsWith("[ExtractAudio]", StringComparison.Ordinal))
        {
            item.Info = line.StartsWith("[Merger]") ? "Juntando vídeo e áudio (FFmpeg)…" : "Convertendo para MP3 (FFmpeg)…";
        }
    }

    private static long? ParseLong(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? (long)v : null;

    public static string FriendlyError(string err)
    {
        var e = err.ToLowerInvariant();
        if (e.Contains("drm")) return "Vídeo protegido por DRM — não pode ser baixado.";
        if (e.Contains("sign in") || e.Contains("login") || e.Contains("log in") || e.Contains("cookies") || e.Contains("private"))
            return "O site exige login para este vídeo. Entre na sua conta nesse site pelo Robin Bug e tente de novo.";
        if (e.Contains("unsupported url")) return "Este site/endereço não é suportado pelo yt-dlp.";
        if (e.Contains("http error 429") || e.Contains("too many requests")) return "O site limitou as requisições (429). Tente mais tarde.";
        if (e.Contains("unavailable")) return "Vídeo indisponível (removido, privado ou bloqueado na região).";
        var first = err.Split('\n').FirstOrDefault(l => l.Contains("ERROR")) ?? err;
        return first.Length > 220 ? first[..220] : (first.Length == 0 ? "O yt-dlp terminou com erro." : first);
    }

    /// <summary>Apaga os arquivos parciais de um download cancelado (".part", ".ytdl", fragmentos).</summary>
    public static void DeletePartials(DownloadItem item)
    {
        if (string.IsNullOrEmpty(item.SiteVideoId) || !Directory.Exists(item.Folder)) return;
        try
        {
            foreach (var f in Directory.GetFiles(item.Folder, $"*[[]{item.SiteVideoId}[]]*"))
            {
                var name = Path.GetFileName(f);
                if (name.EndsWith(".part") || name.EndsWith(".ytdl") || name.Contains(".part-Frag") || name.Contains(".temp.") || System.Text.RegularExpressions.Regex.IsMatch(name, @"\.f\d+\.\w+(\.part)?$"))
                    File.Delete(f);
            }
        }
        catch { }
    }

    public static void DeleteCookieFile(DownloadItem item)
    {
        try { if (item.CookieFile is not null && File.Exists(item.CookieFile)) File.Delete(item.CookieFile); } catch { }
        item.CookieFile = null;
    }
}
