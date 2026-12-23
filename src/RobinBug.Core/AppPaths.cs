namespace RobinBug.Core;

/// <summary>Pastas de dados do app. Tudo fica em %LOCALAPPDATA%\RobinBugBrowser (ou numa raiz de teste).</summary>
public sealed class AppPaths
{
    public string Root { get; }

    public AppPaths(string? root = null)
    {
        Root = root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            BrandInfo.DataFolderName);
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(FiltersFolder);
    }

    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string RadarStateFile => Path.Combine(Root, "radar-state.json");
    public string DownloadsQueueFile => Path.Combine(Root, "downloads.json");
    public string FiltersFolder => Path.Combine(Root, "filters");
    public string WebViewDataFolder => Path.Combine(Root, "WebView2");
    public string SessionFile => Path.Combine(Root, "session.json");
    public string LogFile => Path.Combine(Root, "log.txt");

    public static string DefaultDownloadFolder()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var downloads = Path.Combine(profile, "Downloads");
        return Directory.Exists(downloads) ? downloads : profile;
    }
}
