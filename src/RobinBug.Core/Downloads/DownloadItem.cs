using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace RobinBug.Core.Downloads;

public enum DownloadState { Queued, Downloading, Paused, Completed, Failed, Canceled }
public enum DownloadPriority { Baixa = 0, Normal = 1, Alta = 2 }

/// <summary>Http = gerenciador próprio (fila, limite, retomada). Native = fluxo nativo do WebView2 (sessão do site).</summary>
/// <summary>Site = baixado pelo yt-dlp (YouTube, Instagram, TikTok…).</summary>
public enum DownloadKind { Http, Native, Video, Site }

public sealed class DownloadItem : INotifyPropertyChanged
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Url { get; set; } = "";
    public string FileName { get => _fileName; set => Set(ref _fileName, value); }
    public string Folder { get; set; } = "";
    public bool FileNameAuto { get; set; } = true;
    public DownloadKind Kind { get; set; } = DownloadKind.Http;
    public DownloadPriority Priority { get => _priority; set => Set(ref _priority, value); }
    public DownloadState State { get => _state; set { if (Set(ref _state, value)) { Raise(nameof(StateLabel)); Raise(nameof(IsActive)); Raise(nameof(CanPause)); Raise(nameof(CanResume)); } } }
    public long? TotalBytes { get => _total; set { if (Set(ref _total, value)) { Raise(nameof(Progress)); Raise(nameof(SizeLabel)); } } }
    public long ReceivedBytes { get => _received; set { if (Set(ref _received, value)) { Raise(nameof(Progress)); Raise(nameof(SizeLabel)); } } }
    public string? ETag { get; set; }
    public string? LastModified { get; set; }
    public bool? AcceptsRanges { get => _acceptsRanges; set { if (Set(ref _acceptsRanges, value)) { Raise(nameof(Resumable)); Raise(nameof(ResumeLabel)); } } }
    public string? Error { get => _error; set => Set(ref _error, value); }
    public string? Info { get => _info; set => Set(ref _info, value); }
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedUtc { get; set; }
    public string? Referer { get; set; }
    public string? SourcePage { get; set; }

    // ---------------- downloads de sites (yt-dlp)
    public VideoQuality Quality { get; set; } = VideoQuality.Best;
    public string? SiteVideoId { get; set; }
    public string? SiteName { get => _siteName; set => Set(ref _siteName, value); }
    /// <summary>cookies.txt temporário para sites que exigem login (apagado ao terminar).</summary>
    [JsonIgnore] public string? CookieFile { get; set; }

    /// <summary>Cookies da sessão do site (nunca gravados em disco).</summary>
    [JsonIgnore] public string? Cookie { get; set; }
    [JsonIgnore] public string? UserAgent { get; set; }

    [JsonIgnore] public double SpeedBytesPerSec { get => _speed; set { if (Set(ref _speed, value)) { Raise(nameof(SpeedLabel)); Raise(nameof(EtaLabel)); } } }

    /// <summary>Controles do fluxo nativo (WebView2), quando Kind == Native.</summary>
    [JsonIgnore] public NativeDownloadControls? Native { get; set; }

    // ---------------- derivados para a UI

    [JsonIgnore] public string FullPath => Path.Combine(Folder, FileName);
    [JsonIgnore] public string PartPath => FullPath + ".rbpart";

    /// <summary>Pode retomar de onde parou: servidor aceita Range, tamanho conhecido e arquivo validável (ETag forte ou Last-Modified).</summary>
    [JsonIgnore]
    public bool Resumable => Kind == DownloadKind.Site || (Kind == DownloadKind.Native
        ? Native?.CanResume == true
        : AcceptsRanges == true && TotalBytes is > 0 && (ETag is not null || LastModified is not null));

    [JsonIgnore] public string ResumeLabel => Kind == DownloadKind.Site
        ? $"Baixado pelo yt-dlp ({SiteName ?? "site"} · {YtDlp.QualityLabel(Quality)}): pausar e retomar continuam de onde parou"
        : Kind == DownloadKind.Native
        ? "Fluxo nativo do navegador (sessão do site): pausar/retomar se o site permitir; sem fila e sem limite de velocidade"
        : AcceptsRanges is null ? "Retomada: verificando…" : Resumable ? "Pode ser retomado" : "Não pode ser retomado (servidor não aceita retomada/validação) — recomeça do zero";

    [JsonIgnore] public double Progress => TotalBytes is > 0 ? Math.Min(1.0, (double)ReceivedBytes / TotalBytes.Value) : 0;
    [JsonIgnore] public bool IsActive => State is DownloadState.Downloading or DownloadState.Queued;
    [JsonIgnore] public bool CanPause => State is DownloadState.Downloading or DownloadState.Queued;
    [JsonIgnore] public bool CanResume => State is DownloadState.Paused or DownloadState.Failed;

    [JsonIgnore] public string StateLabel => State switch
    {
        DownloadState.Queued => "Na fila",
        DownloadState.Downloading => "Baixando",
        DownloadState.Paused => "Pausado",
        DownloadState.Completed => "Concluído",
        DownloadState.Failed => "Falhou",
        DownloadState.Canceled => "Cancelado",
        _ => State.ToString(),
    };

    [JsonIgnore] public string SizeLabel => TotalBytes is > 0 ? $"{FormatBytes(ReceivedBytes)} de {FormatBytes(TotalBytes.Value)}" : FormatBytes(ReceivedBytes);
    [JsonIgnore] public string SpeedLabel => State == DownloadState.Downloading && SpeedBytesPerSec > 0 ? FormatBytes((long)SpeedBytesPerSec) + "/s" : "";
    [JsonIgnore] public string EtaLabel
    {
        get
        {
            if (State != DownloadState.Downloading || SpeedBytesPerSec < 1 || TotalBytes is not > 0) return "";
            var secs = (TotalBytes.Value - ReceivedBytes) / SpeedBytesPerSec;
            var t = TimeSpan.FromSeconds(Math.Max(0, secs));
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}min restantes" : t.TotalMinutes >= 1 ? $"{t.Minutes}min {t.Seconds}s restantes" : $"{t.Seconds}s restantes";
        }
    }

    public static string FormatBytes(long b)
    {
        var pt = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        if (b < 1024) return $"{b} B";
        if (b < 1024 * 1024) return (b / 1024.0).ToString("0.0", pt) + " KB";
        if (b < 1024L * 1024 * 1024) return (b / 1024.0 / 1024).ToString("0.0", pt) + " MB";
        return (b / 1024.0 / 1024 / 1024).ToString("0.00", pt) + " GB";
    }

    // ---------------- INotifyPropertyChanged

    private string _fileName = "";
    private DownloadPriority _priority = DownloadPriority.Normal;
    private DownloadState _state = DownloadState.Queued;
    private long? _total;
    private long _received;
    private bool? _acceptsRanges;
    private string? _error, _info, _siteName;
    private double _speed;

    public event PropertyChangedEventHandler? PropertyChanged;
    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name!);
        return true;
    }
    internal void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>Ponte para controlar um download do fluxo nativo do WebView2 a partir do painel.</summary>
public sealed class NativeDownloadControls
{
    public Action? Pause { get; init; }
    public Action? Resume { get; init; }
    public Action? Cancel { get; init; }
    public Func<bool>? CanResumeFunc { get; init; }
    public bool CanResume => CanResumeFunc?.Invoke() ?? false;
}
