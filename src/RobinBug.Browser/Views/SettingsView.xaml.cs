using System.Globalization;
using System.Windows;
using RobinBug.Browser.Services;
using RobinBug.Core;
using RobinBug.Core.Downloads;
using RobinBug.Core.Vpn;

namespace RobinBug.Browser.Views;

public partial class SettingsView : System.Windows.Controls.UserControl
{
    private AppServices? _svc;
    private bool _loading;

    /// <summary>Disparado quando um ajuste que afeta as abas abertas muda (bloqueador).</summary>
    public event Action? AdBlockSettingsChanged;
    public event Action? IntervalChanged;

    public SettingsView()
    {
        InitializeComponent();
        AboutName.Text = BrandInfo.AppName;
        AboutText.Text = $"Versão {BrandInfo.Version} · C# + WPF + WebView2 · Tema Estilo Bug";
    }

    public void Init(AppServices svc)
    {
        _svc = svc;
        svc.AdBlock.EngineChanged += () => Dispatcher.BeginInvoke(RenderAdBlock);
        Load();
    }

    public void Load()
    {
        if (_svc is null) return;
        _loading = true;
        var s = _svc.Settings.Current;
        Interval.Text = s.RadarIntervalMinutes.ToString(CultureInfo.InvariantCulture);
        Notify.IsChecked = s.NotificationsEnabled;
        Upcoming.IsChecked = s.ShowUpcoming;
        Demo.IsChecked = s.ShowDemoData;
        Tray.IsChecked = s.CloseToTray;
        Folder.Text = s.DownloadFolder;
        Concurrent.Text = s.MaxConcurrentDownloads.ToString(CultureInfo.InvariantCulture);
        Limit.Text = s.SpeedLimitKBps.ToString(CultureInfo.InvariantCulture);
        GameMode.IsChecked = s.GameMode;
        GameLimit.Text = s.GameModeLimitKBps.ToString(CultureInfo.InvariantCulture);
        SiteToManager.IsChecked = s.SendSiteDownloadsToManager;
        AdBlock.IsChecked = s.AdBlockEnabled;
        _loading = false;
        RenderAdBlock();
        RenderVpn();
    }

    private void Save_Any(object sender, RoutedEventArgs e)
    {
        if (_loading || _svc is null) return;
        var s = _svc.Settings.Current;
        var oldInterval = s.RadarIntervalMinutes;
        var oldAdBlock = s.AdBlockEnabled;

        s.RadarIntervalMinutes = ParseInt(Interval.Text, s.RadarIntervalMinutes);
        s.NotificationsEnabled = Notify.IsChecked == true;
        s.ShowUpcoming = Upcoming.IsChecked == true;
        s.ShowDemoData = Demo.IsChecked == true;
        s.CloseToTray = Tray.IsChecked == true;
        s.MaxConcurrentDownloads = ParseInt(Concurrent.Text, s.MaxConcurrentDownloads);
        s.SpeedLimitKBps = ParseInt(Limit.Text, s.SpeedLimitKBps);
        s.GameMode = GameMode.IsChecked == true;
        s.GameModeLimitKBps = ParseInt(GameLimit.Text, s.GameModeLimitKBps);
        s.SendSiteDownloadsToManager = SiteToManager.IsChecked == true;
        s.AdBlockEnabled = AdBlock.IsChecked == true;
        _svc.Settings.Save();
        Load(); // mostra valores normalizados

        SavedText.Text = "Salvo às " + DateTime.Now.ToString("HH:mm:ss");
        if (oldInterval != s.RadarIntervalMinutes) IntervalChanged?.Invoke();
        if (oldAdBlock != s.AdBlockEnabled) AdBlockSettingsChanged?.Invoke();
    }

    private static int ParseInt(string text, int fallback) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private void PickFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_svc is null) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Pasta de destino dos downloads", InitialDirectory = _svc.Settings.Current.DownloadFolder };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true)
        {
            _svc.Settings.Current.DownloadFolder = dlg.FolderName;
            _svc.Settings.Save();
            Load();
        }
    }

    private void RenderAdBlock()
    {
        if (_svc is null) return;
        var host = _svc.AdBlock;
        var engine = host.Engine;
        EngineStats.Text = engine is null
            ? "Motor ainda não iniciado (inicia com a primeira aba de navegação)."
            : $"{engine.Stats.NetworkRules:N0} regras de rede · {engine.Stats.ExceptionRules:N0} exceções · {engine.Stats.CosmeticRules:N0} cosméticas · {engine.Stats.Unsupported:N0} ignoradas (não suportadas) · montado em {engine.Stats.BuildTime.TotalMilliseconds:0} ms";

        ListStatus.ItemsSource = host.Lists.GetStatus().Select(s => new
        {
            Title = s.Info.Name,
            Detail = (s.CachedAtUtc is { } at
                ? $"Em cache: {DownloadItem.FormatBytes(s.CachedBytes)} · baixada em {at.ToLocalTime():dd/MM/yyyy HH:mm}"
                : "Ainda não baixada (usando regras embutidas)")
                + (s.LastError is null ? "" : $" · última atualização falhou: {s.LastError} (mantida a versão anterior)")
                + $"\nLicença: {s.Info.License}",
        }).ToList();

        var paused = _svc.Settings.Current.AdBlockPausedSites;
        PausedList.ItemsSource = paused.ToList();
        NoPaused.Visibility = paused.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void UpdateLists_Click(object sender, RoutedEventArgs e)
    {
        if (_svc is null) return;
        UpdateListsBtn.IsEnabled = false;
        UpdateListsText.Text = "Baixando…";
        _svc.AdBlock.EnsureStarted();
        var changed = await _svc.AdBlock.UpdateListsAsync(force: true);
        UpdateListsText.Text = _svc.AdBlock.LastUpdateError is { } err ? "Falhou (mantida a última versão válida): " + err : changed ? "Listas atualizadas." : "Nada mudou.";
        UpdateListsBtn.IsEnabled = true;
        RenderAdBlock();
    }

    private void Unpause_Click(object sender, RoutedEventArgs e)
    {
        if (_svc is null || sender is not FrameworkElement { Tag: string host }) return;
        _svc.Settings.SetSitePaused(host, false);
        RenderAdBlock();
        AdBlockSettingsChanged?.Invoke();
    }

    private void RenderVpn()
    {
        var r = VpnStatus.Detect();
        VpnText.Text = r.Active ? $"VPN ativa no Windows: {r.AdapterName}" : "Nenhuma VPN ativa detectada no Windows.";
    }

    private void Vpn_Click(object sender, RoutedEventArgs e) => RenderVpn();
}
