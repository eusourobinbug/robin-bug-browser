using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using RobinBug.Browser.Services;
using RobinBug.Core.AdBlock;
using RobinBug.Core.Downloads;

namespace RobinBug.Browser;

public enum TabKind { Web, Radar, Settings }

/// <summary>Uma aba. Abas Web têm um WebView2 próprio, com bloqueador ligado desde a 1ª navegação.</summary>
public sealed class BrowserTab : INotifyPropertyChanged
{
    private readonly AppServices _svc;
    private string _title = "Nova aba";
    private string _url = "";
    private int _blocked;
    private bool _isActive;
    private string? _cosmeticScriptId;
    private string _pageUrl = "";
    private string _pageHost = "";
    private bool _filterRegistered;
    private bool _protectedPage;

    public TabKind Kind { get; }
    public WebView2? WebView { get; private set; }
    public CoreWebView2? Core => WebView?.CoreWebView2;

    /// <summary>URLs de mídia vistas nas respostas da página (candidatas a "Salvar vídeo").</summary>
    public List<(string url, string type)> MediaResponses { get; } = new();
    /// <summary>URLs que devem seguir o fluxo nativo do WebView2 (fallback de sessão).</summary>
    public HashSet<string> NativeBypass { get; } = new(StringComparer.Ordinal);

    public event Action<BrowserTab, string>? OpenInNewTabRequested;
    public event Func<BrowserTab, BrowserTab>? NewWindowTabFactory;
    public event Action<string>? Toast;

    public BrowserTab(AppServices svc, TabKind kind)
    {
        _svc = svc;
        Kind = kind;
        if (kind == TabKind.Radar) _title = "Radar Gamer";
        if (kind == TabKind.Settings) _title = "Ajustes";
    }

    public string Title { get => _title; set => Set(ref _title, string.IsNullOrWhiteSpace(value) ? "Nova aba" : value); }
    public string Url { get => _url; set => Set(ref _url, value); }
    public int BlockedCount { get => _blocked; private set => Set(ref _blocked, value); }
    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }
    public bool IsClosable => Kind != TabKind.Radar;
    public string PageHost => _pageHost;
    public bool ProtectionActiveHere => _protectedPage;

    // ------------------------------------------------------------------ criação

    /// <summary>Cria o WebView2, coloca no painel (precisa estar na árvore visual para inicializar) e liga tudo.</summary>
    public async Task InitializeAsync(CoreWebView2Environment env, System.Windows.Controls.Panel host, bool visible = true)
    {
        WebView = new WebView2
        {
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(7, 9, 15),
            Visibility = visible ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed,
        };
        host.Children.Add(WebView);
        await WebView.EnsureCoreWebView2Async(env);
        var core = WebView.CoreWebView2;

        core.Settings.IsStatusBarEnabled = true;
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Profile.DefaultDownloadFolderPath = _svc.Settings.Current.DownloadFolder;

        // Bloqueador registrado ANTES da primeira navegação (vale também para pop-ups/novas janelas).
        ApplyAdBlock();
        _svc.AdBlock.EngineChanged += OnEngineChanged;

        core.NavigationStarting += OnNavigationStarting;
        core.SourceChanged += (_, _) => Url = core.Source;
        core.DocumentTitleChanged += (_, _) => Title = core.DocumentTitle;
        core.NewWindowRequested += OnNewWindowRequested;
        core.WebResourceRequested += OnWebResourceRequested;
        core.WebResourceResponseReceived += OnWebResourceResponseReceived;
        core.DownloadStarting += OnDownloadStarting;
        core.ContextMenuRequested += OnContextMenuRequested;
        core.HistoryChanged += (_, _) => Raise(nameof(Core));
    }

    public void Navigate(string url)
    {
        if (Core is null) return;
        try { Core.Navigate(url); }
        catch (ArgumentException) { Toast?.Invoke("Endereço inválido"); }
    }

    // ------------------------------------------------------------------ bloqueador

    /// <summary>Liga/desliga a interceptação conforme os ajustes (sem filtro registrado = custo zero).</summary>
    public void ApplyAdBlock()
    {
        var core = Core;
        if (core is null) return;
        var enabled = _svc.Settings.Current.AdBlockEnabled;
        if (enabled)
        {
            _svc.AdBlock.EnsureStarted();
            if (!_filterRegistered)
            {
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
                _filterRegistered = true;
            }
        }
        else if (_filterRegistered)
        {
            core.RemoveWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            _filterRegistered = false;
        }
        _ = UpdateCosmeticScriptAsync(_pageUrl.Length > 0 ? _pageUrl : "about:blank");
    }

    private void OnEngineChanged()
    {
        WebView?.Dispatcher.BeginInvoke(() =>
        {
            if (Core is null) return;
            // Novo motor = novo script cosmético.
            if (_cosmeticScriptId is not null) { Core.RemoveScriptToExecuteOnDocumentCreated(_cosmeticScriptId); _cosmeticScriptId = null; }
            _ = UpdateCosmeticScriptAsync(_pageUrl.Length > 0 ? _pageUrl : "about:blank");
        });
    }

    private async Task UpdateCosmeticScriptAsync(string pageUrl)
    {
        var core = Core;
        if (core is null) return;
        var engine = _svc.AdBlock.Engine;
        var want = _svc.AdBlock.IsActiveFor(pageUrl) && engine is not null && !engine.IsElemHideDisabled(pageUrl);
        if (!want)
        {
            if (_cosmeticScriptId is not null) { core.RemoveScriptToExecuteOnDocumentCreated(_cosmeticScriptId); _cosmeticScriptId = null; }
            return;
        }
        if (_cosmeticScriptId is not null) return;
        var script = _svc.AdBlock.CosmeticScript;
        if (script is null) return;
        _cosmeticScriptId = "pending";
        try { _cosmeticScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(script); }
        catch { _cosmeticScriptId = null; }
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        _pageUrl = e.Uri;
        _pageHost = DomainUtil.HostOf(e.Uri);
        if (!e.IsRedirected)
        {
            BlockedCount = 0;
            MediaResponses.Clear();
        }
        _protectedPage = _svc.AdBlock.IsActiveFor(e.Uri);
        Raise(nameof(ProtectionActiveHere));
        _ = UpdateCosmeticScriptAsync(e.Uri);
    }

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (!_protectedPage) return;
        var engine = _svc.AdBlock.Engine;
        if (engine is null) return;
        var uri = e.Request.Uri;

        var type = e.ResourceContext switch
        {
            CoreWebView2WebResourceContext.Document => string.Equals(uri, _pageUrl, StringComparison.Ordinal) ? ResourceType.Document : ResourceType.Subdocument,
            CoreWebView2WebResourceContext.Stylesheet => ResourceType.Stylesheet,
            CoreWebView2WebResourceContext.Image => ResourceType.Image,
            CoreWebView2WebResourceContext.Media => ResourceType.Media,
            CoreWebView2WebResourceContext.Font => ResourceType.Font,
            CoreWebView2WebResourceContext.Script => ResourceType.Script,
            CoreWebView2WebResourceContext.XmlHttpRequest or CoreWebView2WebResourceContext.Fetch => ResourceType.XmlHttpRequest,
            CoreWebView2WebResourceContext.Websocket => ResourceType.WebSocket,
            CoreWebView2WebResourceContext.Ping or CoreWebView2WebResourceContext.CspViolationReport => ResourceType.Ping,
            CoreWebView2WebResourceContext.TextTrack => ResourceType.Media,
            _ => ResourceType.Other,
        };
        if (type == ResourceType.Document) return; // nunca bloqueia a página principal

        var decision = engine.Match(uri, _pageHost, type);
        if (!decision.Blocked) return;

        e.Response = Core!.Environment.CreateWebResourceResponse(null, 403, "Blocked by Robin Bug", "Content-Type: text/plain");
        BlockedCount++;
        if (type is ResourceType.Image or ResourceType.Subdocument or ResourceType.Media or ResourceType.Object)
        {
            try { Core.PostWebMessageAsJson(JsonSerializer.Serialize(new { rbBlocked = uri })); } catch { }
        }
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        var engine = _svc.AdBlock.Engine;
        if (_protectedPage && engine is not null && engine.Match(e.Uri, _pageHost, ResourceType.Popup).Blocked)
        {
            e.Handled = true; // pop-up de anúncio bloqueado
            BlockedCount++;
            return;
        }
        if (NewWindowTabFactory is null) return;
        var deferral = e.GetDeferral();
        e.Handled = true;
        var tab = NewWindowTabFactory(this);
        _ = AttachNewWindowAsync(tab, e, deferral);
    }

    private static async Task AttachNewWindowAsync(BrowserTab tab, CoreWebView2NewWindowRequestedEventArgs e, CoreWebView2Deferral deferral)
    {
        try
        {
            await tab.WaitReadyAsync();
            if (tab.Core is not null) e.NewWindow = tab.Core;
        }
        finally { deferral.Complete(); }
    }

    private readonly TaskCompletionSource _ready = new();
    public void MarkReady() => _ready.TrySetResult();
    public Task WaitReadyAsync() => _ready.Task;

    // ------------------------------------------------------------------ vídeos

    private void OnWebResourceResponseReceived(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        try
        {
            var url = e.Request.Uri;
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
            var ct = e.Response.Headers.Contains("Content-Type") ? e.Response.Headers.GetHeader("Content-Type") : "";
            var isVideo = ct.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ||
                          VideoScanner.HasVideoExtension(url);
            if (!isVideo || VideoScanner.IsStreamingManifest(url, ct)) return;
            var clean = VideoScanner.StripRange(url);
            if (MediaResponses.Count < 50 && !MediaResponses.Any(m => m.url == clean))
                MediaResponses.Add((clean, ct));
        }
        catch { }
    }

    // ------------------------------------------------------------------ downloads

    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        var op = e.DownloadOperation;
        var uri = op.Uri;
        var settings = _svc.Settings.Current;
        var folder = settings.DownloadFolder;
        var suggested = Path.GetFileName(e.ResultFilePath);

        var useManager = settings.SendSiteDownloadsToManager
                         && uri.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                         && !NativeBypass.Remove(uri);

        if (useManager)
        {
            var deferral = e.GetDeferral();
            e.Cancel = true;
            _ = HandOffToManagerAsync(uri, suggested, deferral);
            return;
        }

        // Fluxo nativo (sessão do navegador): o WebView2 baixa; o painel mostra e controla.
        e.ResultFilePath = Path.Combine(folder, FileNameUtil.Unique(folder, string.IsNullOrWhiteSpace(suggested) ? FileNameUtil.FromUrl(uri) : suggested));
        e.Handled = true; // esconde o balão padrão de downloads do Edge
        var paused = false;
        DownloadItem? item = null;
        item = new DownloadItem
        {
            Url = uri,
            Folder = folder,
            FileName = Path.GetFileName(e.ResultFilePath),
            FileNameAuto = false,
            State = DownloadState.Downloading,
            TotalBytes = op.TotalBytesToReceive is > 0 ? (long)op.TotalBytesToReceive.Value : null,
            SourcePage = _pageUrl,
            Info = "Baixado pelo navegador (usa a sessão do site)",
            Native = new NativeDownloadControls
            {
                Pause = () => { if (op.State == CoreWebView2DownloadState.InProgress) { op.Pause(); paused = true; item!.State = DownloadState.Paused; item.SpeedBytesPerSec = 0; } },
                Resume = () => { if (op.CanResume) { op.Resume(); paused = false; item!.State = DownloadState.Downloading; } },
                Cancel = () => op.Cancel(),
                CanResumeFunc = () => op.CanResume,
            },
        };
        _svc.Downloads.AddNative(item);
        var lastBytes = 0L;
        var lastTick = Environment.TickCount64;
        op.BytesReceivedChanged += (_, _) =>
        {
            item.ReceivedBytes = op.BytesReceived;
            if (op.TotalBytesToReceive is > 0) item.TotalBytes = (long)op.TotalBytesToReceive.Value;
            var now = Environment.TickCount64;
            if (now - lastTick >= 500)
            {
                var inst = (op.BytesReceived - lastBytes) * 1000.0 / (now - lastTick);
                item.SpeedBytesPerSec = item.SpeedBytesPerSec <= 0 ? inst : item.SpeedBytesPerSec * 0.6 + inst * 0.4;
                lastBytes = op.BytesReceived; lastTick = now;
            }
        };
        op.StateChanged += (_, _) =>
        {
            item.State = op.State switch
            {
                CoreWebView2DownloadState.InProgress => paused ? DownloadState.Paused : DownloadState.Downloading,
                CoreWebView2DownloadState.Completed => DownloadState.Completed,
                _ => op.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled ? DownloadState.Canceled : DownloadState.Failed,
            };
            if (item.State == DownloadState.Failed) item.Error = "Interrompido: " + op.InterruptReason;
            if (item.State != DownloadState.Downloading) item.SpeedBytesPerSec = 0;
            _svc.Downloads.NativeChanged(item);
        };
        Toast?.Invoke("Download iniciado pelo navegador: " + item.FileName);
    }

    private async Task HandOffToManagerAsync(string uri, string suggested, CoreWebView2Deferral deferral)
    {
        try
        {
            var cookie = await GetCookieHeaderAsync(uri);
            var ua = Core?.Settings.UserAgent;
            var item = _svc.Downloads.Add(uri, _svc.Settings.Current.DownloadFolder,
                string.IsNullOrWhiteSpace(suggested) ? null : suggested,
                referer: _pageUrl, cookie: cookie, userAgent: ua, sourcePage: _pageUrl);
            Toast?.Invoke("Adicionado aos downloads: " + item.FileName);
        }
        catch (Exception ex)
        {
            AppServices.Log("handoff: " + ex);
        }
        finally { deferral.Complete(); }
    }

    public async Task<string?> GetCookieHeaderAsync(string uri)
    {
        if (Core is null) return null;
        try
        {
            var cookies = await Core.CookieManager.GetCookiesAsync(uri);
            return cookies.Count == 0 ? null : string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}"));
        }
        catch { return null; }
    }

    /// <summary>
    /// Exporta os cookies do site (para o yt-dlp baixar vídeos que exigem login, ex.: Instagram) num
    /// cookies.txt temporário dentro da pasta do app; o arquivo é apagado quando o download termina.
    /// </summary>
    public async Task<string?> ExportCookieFileAsync(string pageUrl)
    {
        if (Core is null || !Uri.TryCreate(pageUrl, UriKind.Absolute, out var u)) return null;
        try
        {
            var root = $"{u.Scheme}://{string.Join('.', u.Host.Split('.').TakeLast(2))}/";
            var list = new Dictionary<string, CookieRecord>();
            foreach (var url in new[] { pageUrl, root })
                foreach (var c in await Core.CookieManager.GetCookiesAsync(url))
                {
                    DateTimeOffset? exp = c.IsSession ? null : new DateTimeOffset(c.Expires.ToUniversalTime(), TimeSpan.Zero);
                    list[$"{c.Domain}|{c.Path}|{c.Name}"] = new CookieRecord(c.Domain, c.Path, c.IsSecure, c.IsHttpOnly, exp, c.Name, c.Value);
                }
            if (list.Count == 0) return null;
            var path = Path.Combine(_svc.Paths.Root, "tmp", $"cookies-{Guid.NewGuid():N}.txt");
            YtDlp.WriteCookieFile(path, list.Values);
            return path;
        }
        catch (Exception ex)
        {
            AppServices.Log("cookies export: " + ex.Message);
            return null;
        }
    }

    /// <summary>Refaz um download pelo fluxo nativo (quando o servidor exige a sessão completa do navegador).</summary>
    public void RetryNative(string url)
    {
        NativeBypass.Add(url);
        Navigate(url);
    }

    private void OnContextMenuRequested(object? sender, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        var core = Core!;
        var target = e.ContextMenuTarget;
        if (target.HasLinkUri && target.LinkUri.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            var link = target.LinkUri;
            var item = core.Environment.CreateContextMenuItem("Baixar link com o Robin Bug", null, CoreWebView2ContextMenuItemKind.Command);
            item.CustomItemSelected += async (_, _) =>
            {
                var cookie = await GetCookieHeaderAsync(link);
                _svc.Downloads.Add(link, _svc.Settings.Current.DownloadFolder, referer: _pageUrl, cookie: cookie, userAgent: core.Settings.UserAgent, sourcePage: _pageUrl);
                Toast?.Invoke("Adicionado aos downloads");
            };
            var newTab = core.Environment.CreateContextMenuItem("Abrir link em nova aba do Robin Bug", null, CoreWebView2ContextMenuItemKind.Command);
            newTab.CustomItemSelected += (_, _) => WebView!.Dispatcher.BeginInvoke(() => OpenInNewTabRequested?.Invoke(this, link));
            e.MenuItems.Insert(0, item);
            e.MenuItems.Insert(1, newTab);
            var site = YtDlp.SiteName(link);
            if (site is not null)
            {
                var vid = core.Environment.CreateContextMenuItem($"Baixar vídeo deste link ({site})", null, CoreWebView2ContextMenuItemKind.Command);
                vid.CustomItemSelected += (_, _) => WebView!.Dispatcher.BeginInvoke(() => SiteVideoRequested?.Invoke(this, link));
                e.MenuItems.Insert(2, vid);
            }
        }
    }

    // ------------------------------------------------------------------ fim

    public void Dispose()
    {
        _svc.AdBlock.EngineChanged -= OnEngineChanged;
        try { WebView?.Dispose(); } catch { }
        WebView = null;
    }

    /// <summary>Pedido para baixar um vídeo de site (YouTube, Instagram…) pelo yt-dlp.</summary>
    public event Action<BrowserTab, string>? SiteVideoRequested;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name!);
    }
    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
