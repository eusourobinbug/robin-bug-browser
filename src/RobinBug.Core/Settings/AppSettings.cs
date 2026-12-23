namespace RobinBug.Core.Settings;

public sealed class AppSettings
{
    // ---- Radar Gamer ----
    public int RadarIntervalMinutes { get; set; } = 60;
    public bool NotificationsEnabled { get; set; } = true;
    public bool ShowFreeForever { get; set; } = false;      // F2P fica oculto por padrão
    public bool ShowDemoData { get; set; } = false;         // dados de demonstração separados
    public bool ShowUpcoming { get; set; } = true;

    // ---- Bandeja ----
    public bool CloseToTray { get; set; } = false;          // opção: continuar em segundo plano

    // ---- Downloads ----
    public string DownloadFolder { get; set; } = AppPaths.DefaultDownloadFolder();
    public int MaxConcurrentDownloads { get; set; } = 3;
    public int SpeedLimitKBps { get; set; } = 0;            // 0 = sem limite
    public bool GameMode { get; set; } = false;
    public int GameModeLimitKBps { get; set; } = 512;
    public bool SendSiteDownloadsToManager { get; set; } = true;

    // ---- Bloqueador ----
    public bool AdBlockEnabled { get; set; } = true;
    public List<string> AdBlockPausedSites { get; set; } = new();

    // ---- Navegação ----
    public string SearchUrl { get; set; } = "https://duckduckgo.com/?q={0}";

    public int EffectiveSpeedLimitBytes()
    {
        var limits = new List<int>();
        if (SpeedLimitKBps > 0) limits.Add(SpeedLimitKBps);
        if (GameMode && GameModeLimitKBps > 0) limits.Add(GameModeLimitKBps);
        return limits.Count == 0 ? 0 : limits.Min() * 1024;
    }
}

public sealed class SettingsStore
{
    private readonly string _path;
    public AppSettings Current { get; private set; }
    public event Action? Changed;

    public SettingsStore(AppPaths paths)
    {
        _path = paths.SettingsFile;
        Current = JsonFile.Load<AppSettings>(_path) ?? new AppSettings();
        Normalize();
    }

    private void Normalize()
    {
        var s = Current;
        s.RadarIntervalMinutes = Math.Clamp(s.RadarIntervalMinutes, 5, 24 * 60);
        s.MaxConcurrentDownloads = Math.Clamp(s.MaxConcurrentDownloads, 1, 10);
        s.SpeedLimitKBps = Math.Max(0, s.SpeedLimitKBps);
        s.GameModeLimitKBps = Math.Max(0, s.GameModeLimitKBps);
        if (string.IsNullOrWhiteSpace(s.DownloadFolder)) s.DownloadFolder = AppPaths.DefaultDownloadFolder();
        s.AdBlockPausedSites = s.AdBlockPausedSites
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim().ToLowerInvariant())
            .Distinct().ToList();
    }

    public void Save()
    {
        Normalize();
        JsonFile.Save(_path, Current);
        Changed?.Invoke();
    }

    public bool IsSitePaused(string host)
    {
        host = AdBlock.DomainUtil.NormalizeHost(host);
        return Current.AdBlockPausedSites.Any(p => host == p || host.EndsWith("." + p, StringComparison.Ordinal));
    }

    public void SetSitePaused(string host, bool paused)
    {
        host = AdBlock.DomainUtil.NormalizeHost(host);
        if (host.Length == 0) return;
        Current.AdBlockPausedSites.RemoveAll(p => p == host);
        if (paused) Current.AdBlockPausedSites.Add(host);
        Save();
    }
}
