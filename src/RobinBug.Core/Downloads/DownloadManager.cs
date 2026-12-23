using System.Net;
using System.Net.Http.Headers;

namespace RobinBug.Core.Downloads;

/// <summary>
/// Gerenciador de downloads HTTP/HTTPS: fila persistente, prioridade, downloads simultâneos,
/// limite de velocidade global (e modo jogo), pausa/retomada com Range + If-Range e cancelamento.
/// </summary>
public sealed class DownloadManager : IDisposable
{
    private readonly string _queuePath;
    private readonly HttpClient _http;
    private readonly object _lock = new();
    private readonly List<DownloadItem> _items = new();
    private readonly Dictionary<string, (CancellationTokenSource cts, Task task)> _running = new();
    private readonly Dictionary<string, string> _stopReason = new(); // "pause" | "cancel"
    private readonly Timer _saveTimer;
    private int _maxConcurrent = 3;
    private volatile bool _disposed;

    public RateLimiter Limiter { get; } = new();

    public event Action<DownloadItem>? ItemAdded;
    public event Action<DownloadItem>? ItemRemoved;
    public event Action<DownloadItem>? ItemCompleted;
    /// <summary>O servidor recusou sem a sessão do site (401/403): a UI pode refazer pelo fluxo nativo.</summary>
    public event Action<DownloadItem>? SessionRequired;

    public DownloadManager(string queuePath, HttpClient? http = null)
    {
        _queuePath = queuePath;
        _http = http ?? CreateHttpClient();
        _saveTimer = new Timer(_ => SaveNow(), null, Timeout.Infinite, Timeout.Infinite);

        var saved = JsonFile.Load<List<DownloadItem>>(queuePath) ?? new List<DownloadItem>();
        foreach (var item in saved.Where(i => i.Kind != DownloadKind.Native || i.State == DownloadState.Completed))
        {
            if (item.State == DownloadState.Downloading) item.State = DownloadState.Queued; // retoma após reinício
            if (item.Kind == DownloadKind.Native && item.State != DownloadState.Completed) continue;
            _items.Add(item);
        }
    }

    public static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.None, // bytes exatos para Range funcionar
            UseCookies = false,
            AllowAutoRedirect = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) " + BrandInfo.UserAgentProduct);
        return http;
    }

    public IReadOnlyList<DownloadItem> Items { get { lock (_lock) return _items.ToList(); } }

    public int MaxConcurrent
    {
        get => _maxConcurrent;
        set { _maxConcurrent = Math.Clamp(value, 1, 10); Schedule(); }
    }

    /// <summary>Inicia a fila salva (chamar depois de assinar os eventos).</summary>
    public void Start() => Schedule();

    /// <summary>Vídeo de site (YouTube, Instagram, TikTok…) baixado pelo yt-dlp, na mesma fila.</summary>
    public DownloadItem AddSite(string pageUrl, string folder, VideoQuality quality, string? siteName = null, string? cookieFile = null,
        DownloadPriority priority = DownloadPriority.Normal)
    {
        Directory.CreateDirectory(folder);
        var item = new DownloadItem
        {
            Url = pageUrl, Folder = folder, FileName = (siteName ?? "Vídeo") + " — obtendo informações…", FileNameAuto = true,
            Priority = priority, Kind = DownloadKind.Site, SourcePage = pageUrl, Quality = quality, SiteName = siteName,
            CookieFile = cookieFile, State = DownloadState.Queued,
        };
        lock (_lock) _items.Add(item);
        ItemAdded?.Invoke(item);
        SaveSoon();
        Schedule();
        return item;
    }

    public DownloadItem Add(string url, string folder, string? fileName = null, DownloadPriority priority = DownloadPriority.Normal,
        string? referer = null, string? cookie = null, string? userAgent = null, DownloadKind kind = DownloadKind.Http, string? sourcePage = null)
    {
        Directory.CreateDirectory(folder);
        DownloadItem item;
        lock (_lock)
        {
            var name = FileNameUtil.Sanitize(fileName ?? FileNameUtil.FromUrl(url));
            name = FileNameUtil.Unique(folder, name, n => _items.Any(i => i.IsActive && i.Folder == folder && i.FileName == n));
            item = new DownloadItem
            {
                Url = url, Folder = folder, FileName = name, FileNameAuto = fileName is null, Priority = priority,
                Referer = referer, Cookie = cookie, UserAgent = userAgent, Kind = kind, SourcePage = sourcePage,
                State = DownloadState.Queued,
            };
            _items.Add(item);
        }
        ItemAdded?.Invoke(item);
        SaveSoon();
        Schedule();
        return item;
    }

    /// <summary>Registra no painel um download do fluxo nativo do WebView2 (não entra na fila própria).</summary>
    public void AddNative(DownloadItem item)
    {
        item.Kind = DownloadKind.Native;
        lock (_lock) _items.Add(item);
        ItemAdded?.Invoke(item);
    }

    public void NativeChanged(DownloadItem item)
    {
        item.Raise(nameof(DownloadItem.Resumable));
        if (item.State == DownloadState.Completed) { ItemCompleted?.Invoke(item); SaveSoon(); }
    }

    public void Pause(DownloadItem item)
    {
        if (item.Kind == DownloadKind.Native) { item.Native?.Pause?.Invoke(); return; }
        lock (_lock)
        {
            if (item.State == DownloadState.Queued) { item.State = DownloadState.Paused; SaveSoon(); return; }
            if (_running.TryGetValue(item.Id, out var r)) { _stopReason[item.Id] = "pause"; r.cts.Cancel(); }
        }
    }

    public void Resume(DownloadItem item)
    {
        if (item.Kind == DownloadKind.Native) { item.Native?.Resume?.Invoke(); return; }
        if (item.State is DownloadState.Paused or DownloadState.Failed)
        {
            item.Error = null;
            item.State = DownloadState.Queued;
            SaveSoon();
            Schedule();
        }
    }

    public void Cancel(DownloadItem item)
    {
        if (item.Kind == DownloadKind.Native) { item.Native?.Cancel?.Invoke(); return; }
        bool wasRunning;
        lock (_lock)
        {
            wasRunning = _running.TryGetValue(item.Id, out var r);
            if (wasRunning) { _stopReason[item.Id] = "cancel"; r.cts.Cancel(); }
        }
        if (!wasRunning && item.State != DownloadState.Completed)
        {
            item.State = DownloadState.Canceled;
            TryDelete(item.PartPath);
            if (item.Kind == DownloadKind.Site) { YtDlp.DeletePartials(item); YtDlp.DeleteCookieFile(item); }
            SaveSoon();
        }
    }

    /// <summary>Tira do painel (não apaga arquivo concluído).</summary>
    public void Remove(DownloadItem item)
    {
        if (item.State is DownloadState.Downloading or DownloadState.Queued) Cancel(item);
        lock (_lock) _items.Remove(item);
        ItemRemoved?.Invoke(item);
        SaveSoon();
    }

    public void ClearFinished()
    {
        foreach (var i in Items.Where(i => i.State is DownloadState.Completed or DownloadState.Canceled)) Remove(i);
    }

    public void SetPriority(DownloadItem item, DownloadPriority p)
    {
        item.Priority = p;
        SaveSoon();
        Schedule();
    }

    // ------------------------------------------------------------------ fila

    private void Schedule()
    {
        if (_disposed) return;
        lock (_lock)
        {
            while (_running.Count < _maxConcurrent)
            {
                var next = _items
                    .Where(i => i.State == DownloadState.Queued && i.Kind != DownloadKind.Native && !_running.ContainsKey(i.Id))
                    .OrderByDescending(i => i.Priority).ThenBy(i => i.CreatedUtc)
                    .FirstOrDefault();
                if (next is null) break;
                var cts = new CancellationTokenSource();
                next.State = DownloadState.Downloading;
                var task = Task.Run(() => RunAsync(next, cts.Token));
                _running[next.Id] = (cts, task);
            }
        }
    }

    private async Task RunAsync(DownloadItem item, CancellationToken ct)
    {
        try
        {
            if (item.Kind == DownloadKind.Site)
            {
                item.Error = null;
                await YtDlp.RunAsync(item, Limiter.BytesPerSecond, ct).ConfigureAwait(false);
                YtDlp.DeleteCookieFile(item);
                item.Info = null;
            }
            else await DownloadAsync(item, ct).ConfigureAwait(false);
            item.State = DownloadState.Completed;
            item.CompletedUtc = DateTimeOffset.UtcNow;
            item.SpeedBytesPerSec = 0;
            ItemCompleted?.Invoke(item);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            string? reason;
            lock (_lock) { _stopReason.Remove(item.Id, out reason); }
            item.SpeedBytesPerSec = 0;
            if (reason == "cancel")
            {
                item.State = DownloadState.Canceled;
                TryDelete(item.PartPath);
                if (item.Kind == DownloadKind.Site) { YtDlp.DeletePartials(item); YtDlp.DeleteCookieFile(item); }
                item.ReceivedBytes = 0;
            }
            else
            {
                item.State = DownloadState.Paused;
                if (!item.Resumable) item.Info = "Este servidor não permite retomar: ao continuar, o download recomeça do zero.";
            }
        }
        catch (SessionRequiredException)
        {
            item.State = DownloadState.Failed;
            item.Error = "O site exige a sessão do navegador para este arquivo.";
            SessionRequired?.Invoke(item);
        }
        catch (Exception ex)
        {
            item.State = DownloadState.Failed;
            item.SpeedBytesPerSec = 0;
            item.Error = ex switch
            {
                HttpRequestException h when h.StatusCode is { } c => $"Servidor respondeu HTTP {(int)c}",
                HttpRequestException => "Falha de conexão",
                IOException io => "Erro ao gravar: " + io.Message,
                UnauthorizedAccessException => "Sem permissão para gravar na pasta de destino",
                _ => ex.Message,
            };
        }
        finally
        {
            lock (_lock) _running.Remove(item.Id);
            SaveSoon();
            Schedule();
        }
    }

    private sealed class SessionRequiredException : Exception { }

    private async Task DownloadAsync(DownloadItem item, CancellationToken ct)
    {
        Directory.CreateDirectory(item.Folder);
        long existing = File.Exists(item.PartPath) ? new FileInfo(item.PartPath).Length : 0;
        var tryResume = existing > 0 && item.Resumable;
        if (!tryResume && existing > 0) { TryDelete(item.PartPath); existing = 0; }

        using var req = new HttpRequestMessage(HttpMethod.Get, item.Url);
        if (!string.IsNullOrEmpty(item.UserAgent)) { req.Headers.UserAgent.Clear(); req.Headers.TryAddWithoutValidation("User-Agent", item.UserAgent); }
        if (!string.IsNullOrEmpty(item.Referer)) req.Headers.TryAddWithoutValidation("Referer", item.Referer);
        if (!string.IsNullOrEmpty(item.Cookie)) req.Headers.TryAddWithoutValidation("Cookie", item.Cookie);
        req.Headers.AcceptEncoding.Clear();
        req.Headers.TryAddWithoutValidation("Accept-Encoding", "identity");
        if (tryResume)
        {
            req.Headers.Range = new RangeHeaderValue(existing, null);
            // If-Range: se o arquivo remoto mudou, o servidor manda o arquivo inteiro (200) e recomeçamos.
            if (item.ETag is not null) req.Headers.TryAddWithoutValidation("If-Range", item.ETag);
            else if (item.LastModified is not null) req.Headers.TryAddWithoutValidation("If-Range", item.LastModified);
        }

        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && tryResume && item.TotalBytes == existing)
        {
            FinishFile(item);
            return;
        }
        if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden && existing == 0)
            throw new SessionRequiredException();
        resp.EnsureSuccessStatusCode();

        var append = false;
        if (resp.StatusCode == HttpStatusCode.PartialContent && tryResume)
        {
            var cr = resp.Content.Headers.ContentRange;
            if (cr?.From == existing && (cr.Length is null || cr.Length == item.TotalBytes))
            {
                append = true;
                item.Info = "Retomado de onde parou";
            }
            else throw new IOException("O servidor devolveu um trecho inesperado; tente novamente.");
        }
        else if (tryResume)
        {
            item.Info = "O arquivo no servidor mudou ou não aceita retomada: recomeçando do zero";
        }

        if (!append)
        {
            existing = 0;
            item.ReceivedBytes = 0;
            var etag = resp.Headers.ETag;
            item.ETag = etag is { IsWeak: false } ? etag.Tag : null;
            item.LastModified = resp.Content.Headers.LastModified?.ToString("R");
            item.AcceptsRanges = resp.Headers.AcceptRanges.Contains("bytes") || resp.StatusCode == HttpStatusCode.PartialContent;
            item.TotalBytes = resp.Content.Headers.ContentLength;

            if (item.FileNameAuto)
            {
                var cdName = FileNameUtil.FromContentDisposition(resp.Content.Headers.ContentDisposition);
                if (cdName is not null && cdName != item.FileName)
                {
                    lock (_lock)
                        item.FileName = FileNameUtil.Unique(item.Folder, cdName,
                            n => _items.Any(i => i != item && i.IsActive && i.Folder == item.Folder && i.FileName == n));
                }
                item.FileNameAuto = false;
            }
        }
        item.Raise(nameof(DownloadItem.Resumable));
        item.Raise(nameof(DownloadItem.ResumeLabel));

        await using (var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var output = new FileStream(item.PartPath, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 81920, useAsync: true))
        {
            var buffer = new byte[81920];
            var received = existing;
            var sampleStart = Environment.TickCount64;
            long sampleBytes = 0;
            while (true)
            {
                var chunk = Math.Min(buffer.Length, Limiter.SuggestedChunk);
                var n = await input.ReadAsync(buffer.AsMemory(0, chunk), ct).ConfigureAwait(false);
                if (n == 0) break;
                await Limiter.WaitAsync(n, ct).ConfigureAwait(false);
                await output.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                received += n;
                sampleBytes += n;
                var now = Environment.TickCount64;
                var elapsed = now - sampleStart;
                if (elapsed >= 500)
                {
                    var inst = sampleBytes * 1000.0 / elapsed;
                    item.SpeedBytesPerSec = item.SpeedBytesPerSec <= 0 ? inst : item.SpeedBytesPerSec * 0.6 + inst * 0.4;
                    item.ReceivedBytes = received;
                    sampleStart = now; sampleBytes = 0;
                }
            }
            item.ReceivedBytes = received;
            await output.FlushAsync(ct).ConfigureAwait(false);
        }

        if (item.TotalBytes is > 0 && item.ReceivedBytes != item.TotalBytes)
            throw new IOException($"Download incompleto ({item.ReceivedBytes} de {item.TotalBytes} bytes)");
        item.TotalBytes ??= item.ReceivedBytes;
        FinishFile(item);
    }

    private void FinishFile(DownloadItem item)
    {
        var final = item.FullPath;
        if (File.Exists(final))
        {
            lock (_lock) item.FileName = FileNameUtil.Unique(item.Folder, item.FileName);
            var newPart = item.PartPath;
            // PartPath agora aponta para o novo nome; o .rbpart antigo ainda tem o nome anterior.
            var oldPart = final + ".rbpart";
            if (File.Exists(oldPart)) File.Move(oldPart, newPart, overwrite: true);
            final = item.FullPath;
        }
        File.Move(item.PartPath, final);
        item.ReceivedBytes = new FileInfo(final).Length;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    // ------------------------------------------------------------------ persistência

    private void SaveSoon()
    {
        if (!_disposed) _saveTimer.Change(800, Timeout.Infinite);
    }

    public void SaveNow()
    {
        try
        {
            List<DownloadItem> snapshot;
            lock (_lock) snapshot = _items.Where(i => i.Kind != DownloadKind.Native || i.State == DownloadState.Completed).ToList();
            JsonFile.Save(_queuePath, snapshot);
        }
        catch { }
    }

    /// <summary>Espera os downloads em andamento pararem (usado em testes e ao sair).</summary>
    public async Task WaitIdleAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            Task[] tasks;
            bool pending;
            lock (_lock)
            {
                tasks = _running.Values.Select(r => r.task).ToArray();
                pending = _items.Any(i => i.State == DownloadState.Queued && i.Kind != DownloadKind.Native);
            }
            if (tasks.Length == 0 && !pending) return;
            if (tasks.Length > 0) await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(100)).ConfigureAwait(false);
            else await Task.Delay(20).ConfigureAwait(false);
        }
    }

    /// <summary>Pausa tudo que está baixando (mantém os arquivos parciais) e salva a fila.</summary>
    public async Task ShutdownAsync()
    {
        List<DownloadItem> running;
        lock (_lock) running = _items.Where(i => _running.ContainsKey(i.Id)).ToList();
        foreach (var i in running) Pause(i);
        Task[] tasks;
        lock (_lock) tasks = _running.Values.Select(r => r.task).ToArray();
        await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(3000)).ConfigureAwait(false);
        // Pausados por desligamento voltam para a fila no próximo início.
        foreach (var i in running) if (i.State == DownloadState.Paused) i.State = DownloadState.Queued;
        SaveNow();
    }

    public void Dispose()
    {
        _disposed = true;
        _saveTimer.Dispose();
        lock (_lock) foreach (var r in _running.Values) r.cts.Cancel();
    }
}
