using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using RobinBug.Browser.Services;
using RobinBug.Browser.Views;
using RobinBug.Core;
using RobinBug.Core.Downloads;

namespace RobinBug.Browser;

public partial class MainWindow : Window
{
    private readonly AppServices _svc;
    private readonly ObservableCollection<BrowserTab> _tabs = new();
    private readonly BrowserTab _radarTab;
    private BrowserTab? _active;
    private CoreWebView2Environment? _env;
    private Task<CoreWebView2Environment>? _envTask;
    private readonly DispatcherTimer _uiTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.6) };
    private List<string> _parkedUrls = new();

    /// <summary>true quando o usuário pediu para sair de verdade (não só ir para a bandeja).</summary>
    public bool ExitRequested { get; set; }
    public event Action? HiddenToTray;

    public MainWindow(AppServices svc)
    {
        _svc = svc;
        InitializeComponent();
        Title = BrandInfo.AppName;
        BrandText.Inlines.Add(new Run(BrandInfo.LogoPart1.TrimEnd() + " "));
        BrandText.Inlines.Add(new Run(BrandInfo.LogoPart2) { Foreground = (Brush)FindResource("Red") });

        TabStrip.ItemsSource = _tabs;
        _radarTab = new BrowserTab(svc, TabKind.Radar);
        _tabs.Add(_radarTab);

        Radar.Init(svc);
        Radar.OpenUrlRequested += url => _ = OpenWebTabAsync(url);
        SettingsPage.Init(svc);
        SettingsPage.AdBlockSettingsChanged += () => { foreach (var t in WebTabs) t.ApplyAdBlock(); ReloadActive(); UpdateChrome(); };
        SettingsPage.IntervalChanged += () => svc.Radar.ChangeInterval(TimeSpan.FromMinutes(svc.Settings.Current.RadarIntervalMinutes));
        DownloadsPane.Init(svc);
        DownloadsPane.CloseRequested += () => DownloadsPane.Visibility = Visibility.Collapsed;
        DownloadsPane.Toast += ShowToast;
        CanaisBlock.LinkRequested += url => _ = OpenWebTabAsync(url);

        svc.Downloads.SessionRequired += item => Dispatcher.BeginInvoke(() => RetryWithBrowserSession(item));
        svc.Downloads.ItemCompleted += item => Dispatcher.BeginInvoke(() => ShowToast("Download concluído: " + item.FileName));

        _uiTimer.Tick += (_, _) => UpdateChrome();
        _uiTimer.Start();
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); ToastPopup.IsOpen = false; };

        SourceInitialized += (_, _) => WindowTheme.ApplyDark(this);
        PreviewKeyDown += OnPreviewKeyDown;
        Activate(_radarTab);
    }

    private IEnumerable<BrowserTab> WebTabs => _tabs.Where(t => t.Kind == TabKind.Web);

    // ------------------------------------------------------------------ WebView2

    private Task<CoreWebView2Environment> GetEnvironmentAsync()
    {
        if (_env is not null) return Task.FromResult(_env);
        return _envTask ??= CreateEnvAsync();
    }

    private async Task<CoreWebView2Environment> CreateEnvAsync()
    {
        var options = new CoreWebView2EnvironmentOptions { Language = "pt-BR" };
        _env = await CoreWebView2Environment.CreateAsync(null, _svc.Paths.WebViewDataFolder, options);
        return _env;
    }

    public async Task<BrowserTab> OpenWebTabAsync(string? url, bool activate = true)
    {
        var tab = CreateWebTabShell();
        if (activate) Activate(tab);
        await InitTabAsync(tab);
        if (!string.IsNullOrWhiteSpace(url)) tab.Navigate(url);
        else tab.Navigate("about:blank");
        if (activate && string.IsNullOrWhiteSpace(url)) AddressBox.Focus();
        return tab;
    }

    private BrowserTab CreateWebTabShell()
    {
        var tab = new BrowserTab(_svc, TabKind.Web);
        var idx = _active is null ? _tabs.Count : _tabs.IndexOf(_active) + 1;
        _tabs.Insert(Math.Clamp(idx, 1, _tabs.Count), tab);
        tab.Toast += ShowToast;
        tab.OpenInNewTabRequested += (src, link) => _ = OpenWebTabAsync(link, activate: false);
        tab.SiteVideoRequested += (src, link) => ShowSiteQualityMenu(src, link, null);
        tab.NewWindowTabFactory += opener =>
        {
            // Pop-up/nova janela vira uma aba nova, já com o bloqueador ligado.
            var child = CreateWebTabShell();
            Activate(child);
            _ = InitTabAsync(child);
            return child;
        };
        tab.PropertyChanged += Tab_PropertyChanged;
        return tab;
    }

    private async Task InitTabAsync(BrowserTab tab)
    {
        try
        {
            var env = await GetEnvironmentAsync();
            await tab.InitializeAsync(env, ContentHost, visible: tab == _active);
            if (tab.WebView is not null) tab.WebView.Visibility = tab == _active ? Visibility.Visible : Visibility.Collapsed;
            tab.MarkReady();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this, "O Microsoft Edge WebView2 Runtime não está instalado.\nInstale em https://developer.microsoft.com/microsoft-edge/webview2/ e abra o navegador de novo.",
                BrandInfo.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
            tab.MarkReady();
        }
        catch (Exception ex)
        {
            AppServices.Log("InitTab: " + ex);
            ShowToast("Não foi possível abrir a aba");
            tab.MarkReady();
        }
    }

    private void Tab_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender != _active) return;
        if (e.PropertyName == nameof(BrowserTab.Url) && !AddressBox.IsKeyboardFocused) AddressBox.Text = _active!.Url == "about:blank" ? "" : _active.Url;
        if (e.PropertyName is nameof(BrowserTab.BlockedCount) or nameof(BrowserTab.ProtectionActiveHere) or nameof(BrowserTab.Core)) UpdateChrome();
    }

    // ------------------------------------------------------------------ abas

    private void Activate(BrowserTab tab)
    {
        _active = tab;
        foreach (var t in _tabs) t.IsActive = t == tab;
        Radar.Visibility = tab.Kind == TabKind.Radar ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = tab.Kind == TabKind.Settings ? Visibility.Visible : Visibility.Collapsed;
        foreach (var t in WebTabs)
            if (t.WebView is not null) t.WebView.Visibility = t == tab ? Visibility.Visible : Visibility.Collapsed;
        AddressBox.Text = tab.Kind switch
        {
            TabKind.Radar => "",
            TabKind.Settings => "",
            _ => tab.Url == "about:blank" ? "" : tab.Url,
        };
        if (tab.Kind == TabKind.Settings) SettingsPage.Load();
        if (tab.Kind == TabKind.Radar) Radar.Render();
        UpdateChrome();
    }

    private void CloseTab(BrowserTab tab)
    {
        if (!tab.IsClosable) return;
        var idx = _tabs.IndexOf(tab);
        _tabs.Remove(tab);
        if (tab.WebView is not null) ContentHost.Children.Remove(tab.WebView);
        tab.PropertyChanged -= Tab_PropertyChanged;
        tab.Dispose();
        if (_active == tab) Activate(_tabs[Math.Clamp(idx - 1, 0, _tabs.Count - 1)]);
    }

    private void Tab_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: BrowserTab t }) Activate(t);
    }

    private void Tab_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && sender is FrameworkElement { Tag: BrowserTab t }) CloseTab(t);
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: BrowserTab t }) CloseTab(t);
    }

    private void NewTab_Click(object sender, RoutedEventArgs e) => _ = OpenWebTabAsync(null);

    public void ShowRadar() => Activate(_radarTab);

    private void Radar_Click(object sender, RoutedEventArgs e) => Activate(_radarTab);

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var existing = _tabs.FirstOrDefault(t => t.Kind == TabKind.Settings);
        if (existing is null)
        {
            existing = new BrowserTab(_svc, TabKind.Settings);
            _tabs.Add(existing);
        }
        Activate(existing);
    }

    // ------------------------------------------------------------------ navegação

    private void Back_Click(object sender, RoutedEventArgs e) { if (_active?.Core is { CanGoBack: true } c) c.GoBack(); }
    private void Forward_Click(object sender, RoutedEventArgs e) { if (_active?.Core is { CanGoForward: true } c) c.GoForward(); }
    private void Reload_Click(object sender, RoutedEventArgs e) => ReloadActive();

    private void ReloadActive()
    {
        if (_active?.Kind == TabKind.Radar) { _ = _svc.Radar.RefreshAsync(); return; }
        _active?.Core?.Reload();
    }

    private void AddressBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e) => AddressBox.Dispatcher.BeginInvoke(AddressBox.SelectAll);

    private void AddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { AddressBox.Text = _active?.Url ?? ""; Keyboard.ClearFocus(); return; }
        if (e.Key != Key.Enter) return;
        var url = ToUrl(AddressBox.Text);
        if (url is null) return;
        if (_active is { Kind: TabKind.Web } t) t.Navigate(url);
        else _ = OpenWebTabAsync(url);
        _active?.WebView?.Focus();
    }

    private string? ToUrl(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return null;
        if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("about:", StringComparison.OrdinalIgnoreCase) || text.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            return text;
        var looksLikeHost = !text.Contains(' ') && (text.Contains('.') || text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase));
        if (looksLikeHost) return (text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) || text.Contains(".localhost") ? "http://" : "https://") + text;
        return string.Format(_svc.Settings.Current.SearchUrl, Uri.EscapeDataString(text));
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        if (ctrl && e.Key == Key.T) { _ = OpenWebTabAsync(null); e.Handled = true; }
        else if (ctrl && e.Key == Key.W && _active is not null) { CloseTab(_active); e.Handled = true; }
        else if (ctrl && e.Key == Key.L) { AddressBox.Focus(); e.Handled = true; }
        else if (e.Key == Key.F5) { ReloadActive(); e.Handled = true; }
        else if (alt && e.SystemKey == Key.Left) { Back_Click(this, new RoutedEventArgs()); e.Handled = true; }
        else if (alt && e.SystemKey == Key.Right) { Forward_Click(this, new RoutedEventArgs()); e.Handled = true; }
    }

    // ------------------------------------------------------------------ escudo, vídeo, downloads

    private void UpdateChrome()
    {
        var t = _active;
        var web = t is { Kind: TabKind.Web };
        BackBtn.IsEnabled = web && t!.Core?.CanGoBack == true;
        ForwardBtn.IsEnabled = web && t!.Core?.CanGoForward == true;
        VideoBtn.IsEnabled = web;

        var enabled = _svc.Settings.Current.AdBlockEnabled;
        var active = web && t!.ProtectionActiveHere;
        ShieldCount.Text = web ? t!.BlockedCount.ToString() : "–";
        ShieldIcon.Data = (Geometry)FindResource(active || (!web && enabled) ? "IcShield" : "IcShieldOff");
        ShieldIcon.Stroke = (Brush)FindResource(!enabled ? "Muted" : web && !active ? "Warn" : "Ok");
        ShieldBtn.IsEnabled = web;

        var activeDownloads = _svc.Downloads.Items.Count(i => i.IsActive);
        DlBadge.Visibility = activeDownloads > 0 ? Visibility.Visible : Visibility.Collapsed;
        DlBadgeText.Text = activeDownloads.ToString();

        if (ShieldPopup.IsOpen && web) ShieldCountBig.Text = t!.BlockedCount.ToString();
    }

    private void Shield_Click(object sender, RoutedEventArgs e)
    {
        if (_active is not { Kind: TabKind.Web } t) { ShieldBtn.IsChecked = false; return; }
        var host = DomainNormalize(t.PageHost);
        ShieldHost.Text = host.Length == 0 ? "(página sem endereço web)" : host;
        ShieldCountBig.Text = t.BlockedCount.ToString();
        SiteProtection.IsEnabled = host.Length > 0 && _svc.Settings.Current.AdBlockEnabled;
        SiteProtection.IsChecked = host.Length > 0 && !_svc.Settings.IsSitePaused(host) && _svc.Settings.Current.AdBlockEnabled;
        ShieldNote.Text = !_svc.Settings.Current.AdBlockEnabled
            ? "O bloqueador está desligado em Ajustes."
            : (_svc.AdBlock.Engine is { } eng && eng.IsDocumentAllowed(t.Url) ? "As listas liberam este site (exceção $document)." : "");
        ShieldPopup.IsOpen = true;
    }

    private void ShieldPopup_Closed(object? sender, EventArgs e) => ShieldBtn.IsChecked = false;

    private static string DomainNormalize(string host) => Core.AdBlock.DomainUtil.NormalizeHost(host);

    private void SiteProtection_Click(object sender, RoutedEventArgs e)
    {
        if (_active is not { Kind: TabKind.Web } t) return;
        var host = DomainNormalize(t.PageHost);
        if (host.Length == 0) return;
        var protect = SiteProtection.IsChecked == true;
        _svc.Settings.SetSitePaused(host, !protect);
        ShowToast(protect ? $"Proteção ativada em {host}" : $"Proteção pausada em {host} (salvo)");
        ShieldPopup.IsOpen = false;
        t.Core?.Reload();
    }

    private async void Video_Click(object sender, RoutedEventArgs e)
    {
        if (_active is not { Kind: TabKind.Web, Core: not null } t) return;
        string raw;
        try { raw = await t.Core.ExecuteScriptAsync(VideoScanner.ScanScript); }
        catch { raw = "\"[]\""; }
        var candidates = VideoScanner.Parse(raw, t.MediaResponses);

        var menu = new ContextMenu { PlacementTarget = VideoBtn, Placement = PlacementMode.Bottom };
        var site = YtDlp.SiteName(t.Url);
        var pageUrl = t.Url;
        if (site is not null)
        {
            menu.Items.Add(new MenuItem { Header = MenuHeader($"Baixar este vídeo do {site}", "Escolha a qualidade:"), IsHitTestVisible = false, Focusable = false });
            AddQualityItems(menu, t, pageUrl, site);
            menu.Items.Add(new Separator { Background = (Brush)FindResource("Line") });
        }
        if (candidates.Count == 0 && site is null)
        {
            menu.Items.Add(new MenuItem { Header = "Nenhum vídeo com arquivo acessível nesta página", IsEnabled = false });
        }
        foreach (var c in candidates.Take(15))
        {
            if (site is not null && !c.Downloadable) continue; // no YouTube etc. o yt-dlp já cuida do vídeo
            var header = new StackPanel { MaxWidth = 420 };
            header.Children.Add(new TextBlock { Text = (c.Downloadable ? "Salvar vídeo: " : "") + c.Label, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold });
            if (c.Reason is not null) header.Children.Add(new TextBlock { Text = c.Reason, FontSize = 11.5, Foreground = (Brush)FindResource("Warn"), TextWrapping = TextWrapping.Wrap });
            var item = new MenuItem { Header = header, IsEnabled = c.Downloadable, ToolTip = c.Url };
            var url = c.Url;
            item.Click += async (_, _) =>
            {
                var cookie = await t.GetCookieHeaderAsync(url);
                var dl = _svc.Downloads.Add(url, _svc.Settings.Current.DownloadFolder, referer: t.Url, cookie: cookie,
                    userAgent: t.Core?.Settings.UserAgent, kind: DownloadKind.Video, sourcePage: t.Url);
                ShowToast("Vídeo adicionado aos downloads: " + dl.FileName);
                DownloadsPane.Visibility = Visibility.Visible;
            };
            menu.Items.Add(item);
        }
        if (site is null && pageUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            menu.Items.Add(new Separator { Background = (Brush)FindResource("Line") });
            menu.Items.Add(new MenuItem { Header = MenuHeader("Tentar baixar o vídeo desta página com o yt-dlp", "Funciona em +1.000 sites; se não for suportado, o erro aparece nos downloads. Qualidade:"), IsHitTestVisible = false, Focusable = false });
            AddQualityItems(menu, t, pageUrl, null);
        }
        menu.Items.Add(new Separator { Background = (Brush)FindResource("Line") });
        menu.Items.Add(new MenuItem
        {
            Header = new TextBlock { Text = "Baixe só o que você tem direito de baixar (seus vídeos, conteúdo liberado ou com permissão do autor). Vídeos com DRM (Netflix, Prime, Disney+…) não são baixados.", TextWrapping = TextWrapping.Wrap, MaxWidth = 420, FontSize = 11.5 },
            IsEnabled = false,
        });
        LastVideoMenuForTest = menu;
        menu.IsOpen = true;
    }

    internal ContextMenu? LastVideoMenuForTest { get; private set; }
    internal void OpenVideoMenuForTest() { LastVideoMenuForTest = null; Video_Click(VideoBtn, new RoutedEventArgs()); }

    private static StackPanel MenuHeader(string title, string? sub)
    {
        var p = new StackPanel { MaxWidth = 420 };
        p.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (sub is not null) p.Children.Add(new TextBlock { Text = sub, FontSize = 11.5, Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
        return p;
    }

    private void AddQualityItems(ItemsControl parent, BrowserTab tab, string pageUrl, string? site)
    {
        if (YtDlp.FindYtDlp() is null)
        {
            parent.Items.Add(new MenuItem { Header = "yt-dlp não encontrado — instale com: winget install yt-dlp.yt-dlp (ou coloque yt-dlp.exe ao lado do navegador)", IsEnabled = false });
            return;
        }
        var hasFfmpeg = YtDlp.FindFfmpeg() is not null;
        foreach (var q in Enum.GetValues<VideoQuality>())
        {
            var label = YtDlp.QualityLabel(q);
            if (!hasFfmpeg && q == VideoQuality.AudioMp3) label = "Só o áudio (formato original — instale o FFmpeg para MP3)";
            var mi = new MenuItem { Header = "      ⬇  " + label };
            var quality = q;
            mi.Click += async (_, _) => await StartSiteDownloadAsync(tab, pageUrl, quality, site);
            parent.Items.Add(mi);
        }
        if (!hasFfmpeg)
            parent.Items.Add(new MenuItem { Header = "Sem FFmpeg: qualidade limitada a arquivos com vídeo e áudio juntos (winget install Gyan.FFmpeg)", IsEnabled = false });
    }

    private void ShowSiteQualityMenu(BrowserTab tab, string url, UIElement? target)
    {
        var site = YtDlp.SiteName(url);
        var menu = new ContextMenu { PlacementTarget = target ?? VideoBtn, Placement = PlacementMode.Bottom };
        menu.Items.Add(new MenuItem { Header = MenuHeader($"Baixar vídeo do {site ?? "site"}", url), IsHitTestVisible = false, Focusable = false });
        AddQualityItems(menu, tab, url, site);
        menu.IsOpen = true;
    }

    /// <summary>Coloca um vídeo de site na fila (baixado pelo yt-dlp). Cookies vão só para sites que costumam exigir login.</summary>
    public async Task<DownloadItem> StartSiteDownloadAsync(BrowserTab tab, string pageUrl, VideoQuality quality, string? site)
    {
        string? cookieFile = null;
        if (site is not null && site != "YouTube") cookieFile = await tab.ExportCookieFileAsync(pageUrl);
        var dl = _svc.Downloads.AddSite(pageUrl, _svc.Settings.Current.DownloadFolder, quality, site, cookieFile);
        ShowToast($"Baixando vídeo {(site is null ? "" : "do " + site + " ")}({YtDlp.QualityLabel(quality)})");
        DownloadsPane.Visibility = Visibility.Visible;
        return dl;
    }

    private void Downloads_Click(object sender, RoutedEventArgs e) =>
        DownloadsPane.Visibility = DownloadsPane.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private void RetryWithBrowserSession(DownloadItem item)
    {
        var tab = WebTabs.FirstOrDefault(t => t.Url == item.SourcePage) ?? WebTabs.FirstOrDefault(t => t == _active) ?? WebTabs.FirstOrDefault();
        if (tab?.Core is null) return;
        _svc.Downloads.Remove(item);
        tab.RetryNative(item.Url);
        ShowToast("O site exige a sessão do navegador: baixando pelo fluxo nativo");
    }

    // ------------------------------------------------------------------ toast

    public void ShowToast(string text)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!IsVisible) return;
            ToastText.Text = text;
            ToastBox.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = ToastBox.DesiredSize;
            ToastPopup.HorizontalOffset = Math.Max(0, (ContentHost.ActualWidth - size.Width) / 2);
            ToastPopup.VerticalOffset = Math.Max(0, ContentHost.ActualHeight - size.Height - 26);
            ToastPopup.IsOpen = false;
            ToastPopup.IsOpen = true;
            _toastTimer.Stop();
            _toastTimer.Start();
        });
    }

    // ------------------------------------------------------------------ bandeja

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!ExitRequested && _svc.Settings.Current.CloseToTray)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        base.OnClosing(e);
    }

    /// <summary>Vai para a bandeja: fecha os WebView2 (o motor de páginas para) e guarda os endereços.</summary>
    public void HideToTray()
    {
        _parkedUrls = WebTabs.Select(t => t.Url).Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
        foreach (var t in WebTabs.ToList()) CloseTab(t);
        ToastPopup.IsOpen = false;
        ShieldPopup.IsOpen = false;
        Activate(_radarTab);
        Hide();
        HiddenToTray?.Invoke();
    }

    public void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        var urls = _parkedUrls;
        _parkedUrls = new();
        foreach (var u in urls) _ = OpenWebTabAsync(u, activate: false);
    }

    public void ParkUrls(IEnumerable<string> urls) => _parkedUrls = urls.ToList();

    // ------------------------------------------------------------------ ganchos do autoteste
    internal int TabCountForTest => _tabs.Count;
    internal BrowserTab? ActiveTabForTest => _active;
    internal void Radar_RenderForTest() => Radar.Render();
    internal void OpenSettingsForTest() => Settings_Click(this, new RoutedEventArgs());
    internal void ScrollActiveToEnd()
    {
        FrameworkElement view = _active?.Kind == TabKind.Settings ? SettingsPage : Radar;
        if (view is UserControl { Content: ScrollViewer sv }) { sv.ScrollToEnd(); sv.UpdateLayout(); }
    }
}
