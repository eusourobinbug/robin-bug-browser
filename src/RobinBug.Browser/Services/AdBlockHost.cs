using RobinBug.Core;
using RobinBug.Core.AdBlock;
using RobinBug.Core.Settings;

namespace RobinBug.Browser.Services;

/// <summary>
/// Motor de filtros ÚNICO compartilhado por todas as abas. Só é iniciado quando a primeira aba de
/// navegação é criada (com o app só na bandeja, nada disso roda). Começa com as regras embutidas
/// (proteção imediata), carrega as listas em cache em segundo plano e depois atualiza as listas.
/// </summary>
public sealed class AdBlockHost
{
    private readonly AppPaths _paths;
    private readonly SettingsStore _settings;
    private readonly HttpClient _http;
    private readonly object _lock = new();
    private Task? _loading;
    private FilterEngine? _engine;
    private string? _script;

    public FilterListManager Lists { get; }
    public event Action? EngineChanged;
    /// <summary>Regras extras (usadas pelo modo de medição com páginas locais).</summary>
    public List<string> ExtraRules { get; } = new();

    public AdBlockHost(AppPaths paths, SettingsStore settings, HttpClient http)
    {
        _paths = paths;
        _settings = settings;
        _http = http;
        Lists = new FilterListManager(paths.FiltersFolder);
    }

    public bool IsStarted => _engine is not null;
    public FilterEngine? Engine => _engine;
    public string? LastUpdateError { get; private set; }
    public DateTimeOffset? LastUpdateUtc { get; private set; }

    /// <summary>Script cosmético do motor atual (gerado uma vez por versão do motor).</summary>
    public string? CosmeticScript
    {
        get
        {
            lock (_lock)
            {
                if (_engine is null) return null;
                return _script ??= _engine.Cosmetics.BuildInjectionScript() + Environment.NewLine + YouTubeAdBlock.Script;
            }
        }
    }

    /// <summary>Garante o motor (síncrono com regras embutidas; listas completas chegam depois).</summary>
    public FilterEngine EnsureStarted()
    {
        lock (_lock)
        {
            if (_engine is null)
            {
                _engine = FilterEngine.Build(new[] { BuiltInFilters.Text, YouTubeAdBlock.NetworkRules }.Concat(ExtraRules));
                _script = null;
                _loading = Task.Run(LoadFullAsync);
            }
            return _engine;
        }
    }

    public Task WaitFullyLoadedAsync() => _loading ?? Task.CompletedTask;

    private async Task LoadFullAsync()
    {
        try
        {
            Swap(FilterEngine.Build(Lists.LoadCachedTexts().Append(YouTubeAdBlock.NetworkRules).Concat(ExtraRules)));
            if (Lists.NeedsUpdate()) await UpdateListsAsync(force: false).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppServices.Log("AdBlock load: " + ex);
        }
    }

    public async Task<bool> UpdateListsAsync(bool force)
    {
        try
        {
            var changed = await Lists.UpdateAsync(_http, force, CancellationToken.None).ConfigureAwait(false);
            LastUpdateUtc = DateTimeOffset.UtcNow;
            var errors = Lists.GetStatus().Where(s => s.LastError is not null).Select(s => $"{s.Info.Name}: {s.LastError}").ToList();
            LastUpdateError = errors.Count == 0 ? null : string.Join("; ", errors);
            if (changed) Swap(FilterEngine.Build(Lists.LoadCachedTexts().Append(YouTubeAdBlock.NetworkRules).Concat(ExtraRules)));
            return changed;
        }
        catch (Exception ex)
        {
            LastUpdateError = ex.Message;
            return false;
        }
    }

    /// <summary>Reconstrói o motor (ex.: depois de mudar as regras extras).</summary>
    public void Rebuild()
    {
        Swap(FilterEngine.Build(Lists.LoadCachedTexts().Append(YouTubeAdBlock.NetworkRules).Concat(ExtraRules)));
    }

    private void Swap(FilterEngine engine)
    {
        lock (_lock)
        {
            _engine = engine;
            _script = null;
        }
        EngineChanged?.Invoke();
    }

    public bool IsActiveFor(string pageUrl)
    {
        if (!_settings.Current.AdBlockEnabled) return false;
        var host = DomainUtil.HostOf(pageUrl);
        if (host.Length > 0 && _settings.IsSitePaused(host)) return false;
        var engine = _engine;
        return engine is null || !engine.IsDocumentAllowed(pageUrl);
    }
}
