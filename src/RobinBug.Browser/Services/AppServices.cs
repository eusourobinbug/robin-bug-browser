using RobinBug.Core;
using RobinBug.Core.Downloads;
using RobinBug.Core.Radar;
using RobinBug.Core.Settings;

namespace RobinBug.Browser.Services;

/// <summary>Serviços compartilhados pelo app inteiro (um por processo).</summary>
public sealed class AppServices : IDisposable
{
    public AppPaths Paths { get; }
    public SettingsStore Settings { get; }
    public RadarService Radar { get; }
    public DownloadManager Downloads { get; }
    public AdBlockHost AdBlock { get; }
    public HttpClient Http { get; }

    public AppServices(AppPaths paths)
    {
        Paths = paths;
        Settings = new SettingsStore(paths);
        Http = StoreProviders.CreateHttpClient();
        Radar = new RadarService(StoreProviders.CreateDefault(), Http, paths.RadarStateFile);
        Downloads = new DownloadManager(paths.DownloadsQueueFile);
        AdBlock = new AdBlockHost(paths, Settings, Http);
        ApplyDownloadSettings();
        Settings.Changed += ApplyDownloadSettings;
    }

    public void ApplyDownloadSettings()
    {
        Downloads.MaxConcurrent = Settings.Current.MaxConcurrentDownloads;
        Downloads.Limiter.BytesPerSecond = Settings.Current.EffectiveSpeedLimitBytes();
    }

    public static void Log(string message)
    {
        try
        {
            var p = new AppPaths().LogFile;
            File.AppendAllText(p, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch { }
    }

    public void Dispose()
    {
        Radar.Dispose();
        Downloads.Dispose();
    }
}
