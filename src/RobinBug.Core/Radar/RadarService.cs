namespace RobinBug.Core.Radar;

public sealed class StoreState
{
    public List<GameOffer> Offers { get; set; } = new();
    public DateTimeOffset? LastSuccessUtc { get; set; }
    public DateTimeOffset? LastAttemptUtc { get; set; }
    public string? LastError { get; set; }
    public List<string> Warnings { get; set; } = new();
    /// <summary>A última consulta falhou: as ofertas mostradas são da última consulta bem-sucedida.</summary>
    public bool Stale { get; set; }
    /// <summary>Quantos itens a última consulta descartou e por quê (transparência).</summary>
    public Dictionary<string, int> Excluded { get; set; } = new();
}

public sealed class RadarState
{
    public Dictionary<string, StoreState> Stores { get; set; } = new();
    /// <summary>Chaves de ofertas já notificadas ("loja:id|fim"). Sobrevive a reinícios.</summary>
    public Dictionary<string, DateTimeOffset> Notified { get; set; } = new();
}

public sealed class StoreStatus
{
    public required IStoreProvider Provider { get; init; }
    public required StoreState State { get; init; }
}

/// <summary>Consulta as lojas, classifica, guarda estado, retira expiradas e detecta novidades.</summary>
public sealed class RadarService : IDisposable
{
    private readonly IReadOnlyList<IStoreProvider> _providers;
    private readonly HttpClient _http;
    private readonly string _statePath;
    private readonly Func<DateTimeOffset> _clock;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly object _stateLock = new();
    private RadarState _state;
    private CancellationTokenSource? _loopCts;
    private TimeSpan _interval = TimeSpan.FromMinutes(60);

    /// <summary>Disparado depois de cada atualização (sucesso ou falha).</summary>
    public event Action? Updated;
    /// <summary>Novas ofertas "grátis para ficar" ainda não notificadas (nunca dados de demonstração).</summary>
    public event Action<IReadOnlyList<GameOffer>>? NewFreeToKeepOffers;

    public bool IsRefreshing { get; private set; }

    public RadarService(IEnumerable<IStoreProvider> providers, HttpClient http, string statePath, Func<DateTimeOffset>? clock = null)
    {
        _providers = providers.ToList();
        _http = http;
        _statePath = statePath;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _state = JsonFile.Load<RadarState>(statePath) ?? new RadarState();
        foreach (var p in _providers) _state.Stores.TryAdd(p.StoreId, new StoreState());
    }

    public IReadOnlyList<IStoreProvider> Providers => _providers;

    public IReadOnlyList<StoreStatus> GetStatuses()
    {
        lock (_stateLock)
            return _providers.Select(p => new StoreStatus { Provider = p, State = _state.Stores[p.StoreId] }).ToList();
    }

    /// <summary>Ofertas reais ativas (sem as que já passaram do prazo conhecido).</summary>
    public IReadOnlyList<GameOffer> GetActiveOffers()
    {
        var now = _clock();
        lock (_stateLock)
        {
            return _state.Stores.Values
                .SelectMany(s => s.Offers)
                .Where(o => !o.IsExpired(now))
                .ToList();
        }
    }

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (!await _refreshGate.WaitAsync(0, ct).ConfigureAwait(false)) return; // já atualizando
        IsRefreshing = true;
        try
        {
            Updated?.Invoke();
            var tasks = _providers.Select(p => RefreshProviderAsync(p, ct)).ToList();
            await Task.WhenAll(tasks).ConfigureAwait(false);

            List<GameOffer> fresh;
            lock (_stateLock)
            {
                PruneExpired_NoLock();
                fresh = CollectUnnotified_NoLock();
                SaveState_NoLock();
            }
            if (fresh.Count > 0) NewFreeToKeepOffers?.Invoke(fresh);
        }
        finally
        {
            IsRefreshing = false;
            _refreshGate.Release();
            Updated?.Invoke();
        }
    }

    private async Task RefreshProviderAsync(IStoreProvider provider, CancellationToken ct)
    {
        var now = _clock();
        ProviderResult? result = null;
        Exception? error = null;
        try
        {
            result = await provider.FetchAsync(_http, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            error = ex;
        }

        lock (_stateLock)
        {
            var st = _state.Stores[provider.StoreId];
            st.LastAttemptUtc = now;
            if (result is null)
            {
                // Falha: mantém as ofertas anteriores e marca como desatualizado.
                st.Stale = true;
                st.LastError = Friendly(error);
                return;
            }

            var previous = st.Offers.ToDictionary(o => o.Id);
            var offers = new Dictionary<string, GameOffer>();
            var excluded = new Dictionary<string, int>();
            foreach (var c in result.Candidates)
            {
                var r = OfferClassifier.Classify(c, now);
                if (!r.Included)
                {
                    excluded[r.Reason.ToString()] = excluded.GetValueOrDefault(r.Reason.ToString()) + 1;
                    continue;
                }
                var offer = OfferClassifier.ToOffer(c, r.Kind!.Value, provider.DisplayName, now);
                if (previous.TryGetValue(offer.Id, out var old)) offer.FirstSeenUtc = old.FirstSeenUtc;
                // Se o mesmo item vier duas vezes, vale a classificação mais valiosa (grátis para ficar).
                if (!offers.TryGetValue(offer.Id, out var existing) || offer.Kind < existing.Kind) offers[offer.Id] = offer;
            }
            st.Offers = offers.Values.ToList();
            st.Excluded = excluded;
            st.Warnings = result.Warnings.ToList();
            st.LastSuccessUtc = now;
            st.LastError = null;
            st.Stale = false;
        }
    }

    private void PruneExpired_NoLock()
    {
        var now = _clock();
        foreach (var st in _state.Stores.Values) st.Offers.RemoveAll(o => o.IsExpired(now));
        // Limpa chaves de notificação muito antigas para o arquivo não crescer para sempre.
        foreach (var key in _state.Notified.Where(kv => kv.Value < now.AddDays(-120)).Select(kv => kv.Key).ToList())
            _state.Notified.Remove(key);
    }

    public static string NotificationKey(GameOffer o) =>
        $"{o.Id}|{(o.EndsAt?.ToUnixTimeSeconds().ToString() ?? "sem-prazo")}";

    private List<GameOffer> CollectUnnotified_NoLock()
    {
        var now = _clock();
        var list = new List<GameOffer>();
        foreach (var o in _state.Stores.Values.SelectMany(s => s.Offers))
        {
            if (o.Kind != OfferKind.FreeToKeep || o.IsDemoData || o.IsExpired(now)) continue;
            var key = NotificationKey(o);
            if (_state.Notified.ContainsKey(key)) continue;
            _state.Notified[key] = now;
            list.Add(o);
        }
        return list;
    }

    private void SaveState_NoLock()
    {
        try { JsonFile.Save(_statePath, _state); } catch { /* disco cheio/sem permissão: segue em memória */ }
    }

    private static string Friendly(Exception? ex) => ex switch
    {
        null => "Falha desconhecida",
        TaskCanceledException => "Tempo esgotado ao consultar a loja",
        HttpRequestException h when h.StatusCode is { } code => $"A loja respondeu HTTP {(int)code}",
        HttpRequestException => "Sem conexão com a loja",
        System.Text.Json.JsonException => "A loja mudou o formato da resposta",
        _ => ex.Message,
    };

    // ------------------------------------------------------------------ agendamento

    public TimeSpan Interval => _interval;

    /// <summary>Atualiza agora e depois a cada intervalo, até Stop/Dispose.</summary>
    public void Start(TimeSpan interval)
    {
        Stop();
        _interval = interval < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : interval;
        var cts = _loopCts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await RefreshAsync(cts.Token).ConfigureAwait(false);
                using var timer = new PeriodicTimer(_interval);
                while (await timer.WaitForNextTickAsync(cts.Token).ConfigureAwait(false))
                    await RefreshAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
        });
    }

    /// <summary>Muda o intervalo sem forçar uma consulta imediata.</summary>
    public void ChangeInterval(TimeSpan interval)
    {
        Stop();
        _interval = interval < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : interval;
        var cts = _loopCts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                using var timer = new PeriodicTimer(_interval);
                while (await timer.WaitForNextTickAsync(cts.Token).ConfigureAwait(false))
                    await RefreshAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
        });
    }

    public void Stop()
    {
        _loopCts?.Cancel();
        _loopCts?.Dispose();
        _loopCts = null;
    }

    public void Dispose() => Stop();
}
