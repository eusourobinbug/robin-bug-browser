namespace RobinBug.Core.AdBlock;

public sealed record FilterListInfo(string Id, string Name, string Url, string License);

public sealed class FilterListStatus
{
    public required FilterListInfo Info { get; init; }
    public DateTimeOffset? CachedAtUtc { get; set; }
    public long CachedBytes { get; set; }
    public string? LastError { get; set; }
}

/// <summary>
/// Baixa e guarda em cache as listas públicas. Atualiza em segundo plano; se o download falhar
/// ou vier inválido, mantém a última versão válida. Sem rede, usa o cache (ou as regras embutidas).
/// </summary>
public sealed class FilterListManager
{
    public static readonly IReadOnlyList<FilterListInfo> DefaultLists = new[]
    {
        new FilterListInfo("easylist", "EasyList", "https://easylist.to/easylist/easylist.txt", "GPLv3 / CC BY-SA 3.0 — The EasyList authors"),
        new FilterListInfo("easyprivacy", "EasyPrivacy", "https://easylist.to/easylist/easyprivacy.txt", "GPLv3 / CC BY-SA 3.0 — The EasyList authors"),
        new FilterListInfo("easylist-pt", "EasyList Portuguese", "https://easylist-downloads.adblockplus.org/easylistportuguese.txt", "GPLv3 / CC BY-SA 3.0 — EasyList Portuguese authors"),
    };

    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(4);

    private readonly string _folder;
    private readonly IReadOnlyList<FilterListInfo> _lists;
    private readonly Func<DateTimeOffset> _clock;

    public FilterListManager(string folder, IReadOnlyList<FilterListInfo>? lists = null, Func<DateTimeOffset>? clock = null)
    {
        _folder = folder;
        _lists = lists ?? DefaultLists;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        Directory.CreateDirectory(folder);
    }

    public IReadOnlyList<FilterListInfo> Lists => _lists;

    private string PathFor(FilterListInfo l) => Path.Combine(_folder, l.Id + ".txt");

    public IReadOnlyList<FilterListStatus> GetStatus() => _lists.Select(l =>
    {
        var p = PathFor(l);
        var fi = new FileInfo(p);
        return new FilterListStatus
        {
            Info = l,
            CachedAtUtc = fi.Exists ? new DateTimeOffset(fi.LastWriteTimeUtc, TimeSpan.Zero) : null,
            CachedBytes = fi.Exists ? fi.Length : 0,
            LastError = _errors.GetValueOrDefault(l.Id),
        };
    }).ToList();

    private readonly Dictionary<string, string> _errors = new();

    /// <summary>Textos das listas em cache + regras embutidas (sempre presentes, funcionam offline).</summary>
    public List<string> LoadCachedTexts()
    {
        var texts = new List<string> { BuiltInFilters.Text };
        foreach (var l in _lists)
        {
            var p = PathFor(l);
            try { if (File.Exists(p)) texts.Add(File.ReadAllText(p)); } catch { }
        }
        return texts;
    }

    public bool NeedsUpdate() => _lists.Any(l =>
    {
        var fi = new FileInfo(PathFor(l));
        return !fi.Exists || _clock() - new DateTimeOffset(fi.LastWriteTimeUtc, TimeSpan.Zero) > MaxAge;
    });

    /// <summary>Atualiza as listas. Retorna true se alguma mudou.</summary>
    public async Task<bool> UpdateAsync(HttpClient http, bool force, CancellationToken ct)
    {
        var changed = false;
        foreach (var l in _lists)
        {
            var p = PathFor(l);
            var fi = new FileInfo(p);
            if (!force && fi.Exists && _clock() - new DateTimeOffset(fi.LastWriteTimeUtc, TimeSpan.Zero) <= MaxAge) continue;
            try
            {
                var text = await http.GetStringAsync(l.Url, ct).ConfigureAwait(false);
                if (!IsValidList(text)) throw new InvalidDataException("conteúdo não parece uma lista de filtros");
                var tmp = p + ".tmp";
                await File.WriteAllTextAsync(tmp, text, ct).ConfigureAwait(false);
                File.Move(tmp, p, overwrite: true); // troca atômica: nunca fica uma lista pela metade
                _errors.Remove(l.Id);
                changed = true;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _errors[l.Id] = ex.Message; // mantém a versão anterior
            }
        }
        return changed;
    }

    public static bool IsValidList(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length < 1000) return false;
        var head = text.Length > 4000 ? text[..4000] : text;
        if (head.Contains("<html", StringComparison.OrdinalIgnoreCase)) return false;
        if (!head.Contains("[Adblock", StringComparison.OrdinalIgnoreCase) && !head.Contains("! Title", StringComparison.OrdinalIgnoreCase)) return false;
        var rules = 0;
        using var r = new StringReader(text);
        string? line;
        while ((line = r.ReadLine()) is not null && rules < 100)
            if (line.Length > 0 && line[0] != '!' && line[0] != '[') rules++;
        return rules >= 100;
    }
}
