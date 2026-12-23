using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RobinBug.Core.Radar;

/// <summary>
/// Steam — três fontes públicas da própria loja, sempre com cc=br:
///  1) busca da loja (search/results, json infinito) com "maxprice=free&amp;specials=1" para achar itens com 100% de desconto;
///  2) API pública appdetails (tipo do item: jogo/DLC/demo, preço normal em BRL, disponibilidade na região);
///  3) página do app, que traz os campos estruturados "is_free_to_keep" e "free_to_keep_ends" (prazo oficial).
/// F2P permanente vem da busca com a tag Free to Play (113) só de jogos (category1=998).
/// </summary>
public sealed class SteamProvider : IStoreProvider
{
    public const string DiscountSearchUrl =
        "https://store.steampowered.com/search/results/?query&start=0&count=50&maxprice=free&specials=1&infinite=1&cc=br&l=brazilian";
    public const string FreeToPlaySearchUrl =
        "https://store.steampowered.com/search/results/?query&start=0&count=24&maxprice=free&category1=998&tags=113&infinite=1&cc=br&l=brazilian";

    public string StoreId => "steam";
    public string DisplayName => "Steam";
    public string SourceDescription => "Busca pública da loja Steam + API appdetails (cc=br) + campo is_free_to_keep/free_to_keep_ends da página do jogo.";

    public IReadOnlyList<SourceCapability> Capabilities { get; } = new[]
    {
        new SourceCapability(OfferKind.FreeToKeep, true, "Itens com 100% de desconto confirmados pelo campo is_free_to_keep da página, com prazo oficial."),
        new SourceCapability(OfferKind.FreeToPlayLimited, false, "A Steam não marca \"fim de semana grátis\" em nenhuma fonte pública automatizável; confira a página Ofertas da loja."),
        new SourceCapability(OfferKind.FreeForever, true, "Top jogos com a tag Free to Play (somente jogos, sem DLC)."),
        new SourceCapability(OfferKind.Upcoming, false, "A Steam não anuncia brindes futuros em fonte pública."),
    };

    private const int MaxDetailLookups = 20;

    public async Task<ProviderResult> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var result = new ProviderResult();

        var searchJson = await http.GetStringAsync(DiscountSearchUrl, ct).ConfigureAwait(false);
        var rows = ParseSearch(searchJson).Where(r => r.DiscountPercent == 100).Take(MaxDetailLookups).ToList();

        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var detailsJson = await http.GetStringAsync(
                    $"https://store.steampowered.com/api/appdetails?appids={row.AppId}&cc=br&l=brazilian", ct).ConfigureAwait(false);
                var details = ParseAppDetails(detailsJson, row.AppId);

                PageFacts page = default;
                if (details.Available && details.Type == ProductType.Game)
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, $"https://store.steampowered.com/app/{row.AppId}/?cc=br&l=brazilian");
                    // Cookies de verificação de idade para a página não parar no "age gate".
                    req.Headers.Add("Cookie", "birthtime=0; lastagecheckage=1-0-1990; wants_mature_content=1; Steam_Language=brazilian");
                    using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
                    var html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    page = ParseAppPage(html);
                }

                result.Candidates.Add(BuildCandidate(row, details, page));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                result.Warnings.Add($"Steam: não foi possível verificar o app {row.AppId} ({ex.Message})");
            }
        }

        try
        {
            var f2pJson = await http.GetStringAsync(FreeToPlaySearchUrl, ct).ConfigureAwait(false);
            foreach (var row in ParseSearch(f2pJson).Where(r => r.FinalPriceCents == 0))
            {
                result.Candidates.Add(new OfferCandidate
                {
                    Store = "steam",
                    StoreProductId = row.AppId,
                    Title = row.Title,
                    CoverUrl = HeaderImage(row.AppId),
                    StoreUrl = row.Url,
                    ProductType = ProductType.Game,
                    FreeToPlayPermanent = true,
                    FinalPrice = 0m,
                    Currency = "BRL",
                });
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            result.Warnings.Add($"Steam: lista de free-to-play indisponível ({ex.Message})");
        }

        return result;
    }

    public static OfferCandidate BuildCandidate(SearchRow row, AppDetails details, PageFacts page)
    {
        DateTimeOffset? end = page.FreeToKeepEndsUnix is { } unix ? DateTimeOffset.FromUnixTimeSeconds(unix) : null;
        return new OfferCandidate
        {
            Store = "steam",
            StoreProductId = row.AppId,
            Title = details.Name ?? row.Title,
            CoverUrl = details.HeaderImage ?? HeaderImage(row.AppId),
            StoreUrl = $"https://store.steampowered.com/app/{row.AppId}/",
            ProductType = details.Type,
            OriginalPrice = details.InitialPriceCents is { } i ? i / 100m : null,
            FinalPrice = details.FinalPriceCents is { } f ? f / 100m : (row.FinalPriceCents is { } rf ? rf / 100m : null),
            Currency = details.Currency ?? "BRL",
            AvailableInRegion = details.Available,
            KeepAfterClaimConfirmed = page.IsFreeToKeep,
            PromoEnd = end,
            Note = page.IsFreeToKeep == true ? "A Steam confirma: adicione à conta antes do prazo e fica seu para sempre." : null,
        };
    }

    // ------------------------------------------------------------------ parsing

    public readonly record struct SearchRow(string AppId, string Title, string Url, int? DiscountPercent, long? FinalPriceCents);

    private static readonly Regex RowRegex = new(
        "<a href=\"(?<url>https://store\\.steampowered\\.com/app/(?<id>\\d+)/[^\"?]*)[^\"]*\"[^>]*class=\"search_result_row[\\s\\S]*?</a>",
        RegexOptions.Compiled);
    private static readonly Regex TitleRegex = new("<span class=\"title\">(?<t>[^<]*)</span>", RegexOptions.Compiled);
    private static readonly Regex DiscountRegex = new("data-discount=\"(?<d>\\d+)\"", RegexOptions.Compiled);
    private static readonly Regex FinalPriceRegex = new("data-price-final=\"(?<p>\\d+)\"", RegexOptions.Compiled);

    public static List<SearchRow> ParseSearch(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var html = doc.RootElement.GetStringOrNull("results_html") ?? "";
        var rows = new List<SearchRow>();
        var seen = new HashSet<string>();
        foreach (Match m in RowRegex.Matches(html))
        {
            var id = m.Groups["id"].Value;
            if (!seen.Add(id)) continue;
            var block = m.Value;
            var title = WebUtility.HtmlDecode(TitleRegex.Match(block).Groups["t"].Value).Trim();
            int? disc = int.TryParse(DiscountRegex.Match(block).Groups["d"].Value, out var d) ? d : null;
            long? final = long.TryParse(FinalPriceRegex.Match(block).Groups["p"].Value, out var p) ? p : null;
            rows.Add(new SearchRow(id, title, m.Groups["url"].Value, disc, final));
        }
        return rows;
    }

    public readonly record struct AppDetails(
        bool Available, ProductType Type, string? Name, string? HeaderImage,
        long? InitialPriceCents, long? FinalPriceCents, string? Currency, bool IsFree);

    public static AppDetails ParseAppDetails(string json, string appId)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty(appId, out var node) ||
            !node.TryGetProperty("success", out var ok) || ok.ValueKind != JsonValueKind.True ||
            !node.TryGetProperty("data", out var data))
        {
            // success=false com cc=br: item não vendido/indisponível na região.
            return new AppDetails(false, ProductType.Other, null, null, null, null, null, false);
        }

        var type = (data.GetStringOrNull("type") ?? "").ToLowerInvariant() switch
        {
            "game" => ProductType.Game,
            "dlc" => ProductType.Dlc,
            "demo" => ProductType.Demo,
            "music" => ProductType.Soundtrack,
            _ => ProductType.Other,
        };
        long? initial = null, final = null;
        string? currency = null;
        if (data.TryGetProperty("price_overview", out var po) && po.ValueKind == JsonValueKind.Object)
        {
            if (po.TryGetProperty("initial", out var i) && i.TryGetInt64(out var iv)) initial = iv;
            if (po.TryGetProperty("final", out var f) && f.TryGetInt64(out var fv)) final = fv;
            if (po.TryGetProperty("discount_percent", out var dp) && dp.TryGetInt32(out var dpv) && dpv == 100) final = 0;
            currency = po.GetStringOrNull("currency");
        }
        var isFree = data.TryGetProperty("is_free", out var fr) && fr.ValueKind == JsonValueKind.True;
        return new AppDetails(true, type, data.GetStringOrNull("name"), data.GetStringOrNull("header_image"),
            initial, final, currency, isFree);
    }

    public readonly record struct PageFacts(bool? IsFreeToKeep, long? FreeToKeepEndsUnix);

    private static readonly Regex KeepRegex = new("\"is_free_to_keep\"\\s*:\\s*(?<v>1|true|0|false|null)", RegexOptions.Compiled);
    private static readonly Regex KeepEndsRegex = new("\"free_to_keep_ends\"\\s*:\\s*(?<v>\\d+)", RegexOptions.Compiled);

    public static PageFacts ParseAppPage(string html)
    {
        var text = WebUtility.HtmlDecode(html);
        bool? keep = null;
        long? ends = null;
        foreach (Match m in KeepRegex.Matches(text))
        {
            var v = m.Groups["v"].Value;
            if (v is "1" or "true") { keep = true; break; }
            if (v is "0" or "false") keep ??= false;
        }
        var em = KeepEndsRegex.Match(text);
        if (em.Success && long.TryParse(em.Groups["v"].Value, out var e) && e > 0) ends = e;
        return new PageFacts(keep, ends);
    }

    private static string HeaderImage(string appId) =>
        $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{appId}/header.jpg";
}
