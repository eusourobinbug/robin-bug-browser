using System.Globalization;
using System.Text.Json;

namespace RobinBug.Core.Radar;

/// <summary>
/// Epic Games Store — usa o feed público que a própria página "Jogos grátis" da loja consome
/// (freeGamesPromotions), consultado com country=BR/locale=pt-BR. Não é uma API documentada
/// oficialmente, mas é pública, sem autenticação e retorna preço em BRL e datas da promoção.
/// </summary>
public sealed class EpicProvider : IStoreProvider
{
    public const string FeedUrl =
        "https://store-site-backend-static-ipv4.ak.epicgames.com/freeGamesPromotions?locale=pt-BR&country=BR&allowCountries=BR";

    public string StoreId => "epic";
    public string DisplayName => "Epic Games Store";
    public string SourceDescription => "Feed público freeGamesPromotions da Epic (região BR, preços em BRL, datas de início e fim).";

    public IReadOnlyList<SourceCapability> Capabilities { get; } = new[]
    {
        new SourceCapability(OfferKind.FreeToKeep, true, "Jogos do programa Jogos Grátis (ficam na conta), com prazo oficial."),
        new SourceCapability(OfferKind.Upcoming, true, "Próximo jogo grátis anunciado no mesmo feed."),
        new SourceCapability(OfferKind.FreeToPlayLimited, false, "A Epic não publica fonte automatizável para acesso grátis temporário."),
        new SourceCapability(OfferKind.FreeForever, false, "O feed não lista free-to-play permanentes."),
    };

    public async Task<ProviderResult> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var json = await http.GetStringAsync(FeedUrl, ct).ConfigureAwait(false);
        return Parse(json);
    }

    public static ProviderResult Parse(string json)
    {
        var result = new ProviderResult();
        using var doc = JsonDocument.Parse(json);
        var elements = doc.RootElement
            .GetProperty("data").GetProperty("Catalog").GetProperty("searchStore").GetProperty("elements");

        foreach (var el in elements.EnumerateArray())
        {
            try
            {
                var c = ParseElement(el);
                if (c is not null) result.Candidates.Add(c);
            }
            catch (Exception ex)
            {
                result.Warnings.Add($"Epic: item ignorado ({ex.Message})");
            }
        }
        return result;
    }

    private static OfferCandidate? ParseElement(JsonElement el)
    {
        var title = el.GetStringOrNull("title");
        var id = el.GetStringOrNull("id");
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(id)) return null;

        var offerType = el.GetStringOrNull("offerType") ?? "";
        var type = offerType switch
        {
            "BASE_GAME" or "EDITION" or "GAME" => ProductType.Game,
            "BUNDLE" => ProductType.Bundle,
            "ADD_ON" or "DLC" => ProductType.Dlc,
            "DEMO" => ProductType.Demo,
            _ => ProductType.Other,
        };
        if (el.TryGetProperty("categories", out var cats) && cats.ValueKind == JsonValueKind.Array)
        {
            foreach (var cat in cats.EnumerateArray())
            {
                var path = cat.GetStringOrNull("path") ?? "";
                if (path.StartsWith("addons", StringComparison.Ordinal)) type = ProductType.Dlc;
            }
        }

        decimal? original = null, final = null;
        string? currency = null;
        if (el.TryGetProperty("price", out var price) && price.ValueKind == JsonValueKind.Object &&
            price.TryGetProperty("totalPrice", out var total))
        {
            var decimals = 2;
            if (total.TryGetProperty("currencyInfo", out var ci) && ci.TryGetProperty("decimals", out var d) && d.TryGetInt32(out var dd))
                decimals = dd;
            var div = (decimal)Math.Pow(10, decimals);
            if (total.TryGetProperty("originalPrice", out var op) && op.TryGetInt64(out var opv)) original = opv / div;
            if (total.TryGetProperty("discountPrice", out var dp) && dp.TryGetInt64(out var dpv)) final = dpv / div;
            currency = total.GetStringOrNull("currencyCode");
        }

        var (activeStart, activeEnd, activePct) = FirstPromo(el, "promotionalOffers");
        var (upStart, upEnd, upPct) = FirstPromo(el, "upcomingPromotionalOffers");

        DateTimeOffset? start = null, end = null;
        bool? keep = null;

        if (activePct == 0)
        {
            // Promoção ativa com 100% de desconto (no feed, discountPercentage 0 = preço final 0%).
            start = activeStart; end = activeEnd; final = 0m;
            keep = true; // Programa "Jogos Grátis" da Epic: o jogo resgatado fica na biblioteca.
        }
        else if (upPct == 0)
        {
            start = upStart; end = upEnd;
            keep = true;
        }
        else if (activePct is not null)
        {
            start = activeStart; end = activeEnd;
        }

        return new OfferCandidate
        {
            Store = "epic",
            StoreProductId = id!,
            Title = title!,
            CoverUrl = PickImage(el),
            StoreUrl = BuildUrl(el),
            ProductType = type,
            OriginalPrice = original,
            FinalPrice = final,
            Currency = currency,
            KeepAfterClaimConfirmed = keep,
            PromoStart = start,
            PromoEnd = end,
            AvailableInRegion = true, // o feed já é filtrado por allowCountries=BR
            Note = keep == true ? "Programa Jogos Grátis da Epic: resgate na loja e o jogo fica na conta." : null,
        };
    }

    private static (DateTimeOffset? start, DateTimeOffset? end, int? pct) FirstPromo(JsonElement el, string prop)
    {
        if (!el.TryGetProperty("promotions", out var promos) || promos.ValueKind != JsonValueKind.Object) return default;
        if (!promos.TryGetProperty(prop, out var groups) || groups.ValueKind != JsonValueKind.Array) return default;
        foreach (var g in groups.EnumerateArray())
        {
            if (!g.TryGetProperty("promotionalOffers", out var offers)) continue;
            foreach (var o in offers.EnumerateArray())
            {
                int? pct = null;
                if (o.TryGetProperty("discountSetting", out var ds) && ds.TryGetProperty("discountPercentage", out var p) && p.TryGetInt32(out var pv))
                    pct = pv;
                return (ParseDate(o.GetStringOrNull("startDate")), ParseDate(o.GetStringOrNull("endDate")), pct);
            }
        }
        return default;
    }

    private static DateTimeOffset? ParseDate(string? s) =>
        DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d : null;

    private static string? PickImage(JsonElement el)
    {
        if (!el.TryGetProperty("keyImages", out var imgs) || imgs.ValueKind != JsonValueKind.Array) return null;
        string? fallback = null;
        foreach (var pref in new[] { "OfferImageWide", "DieselStoreFrontWide", "featuredMedia", "Thumbnail", "OfferImageTall" })
        {
            foreach (var img in imgs.EnumerateArray())
            {
                var url = img.GetStringOrNull("url");
                fallback ??= url;
                if (img.GetStringOrNull("type") == pref && !string.IsNullOrEmpty(url)) return url;
            }
        }
        return fallback;
    }

    private static string BuildUrl(JsonElement el)
    {
        string? slug = null;
        if (el.TryGetProperty("offerMappings", out var om) && om.ValueKind == JsonValueKind.Array)
            foreach (var m in om.EnumerateArray()) { slug ??= m.GetStringOrNull("pageSlug"); }
        if (slug is null && el.TryGetProperty("catalogNs", out var ns) && ns.TryGetProperty("mappings", out var maps) && maps.ValueKind == JsonValueKind.Array)
            foreach (var m in maps.EnumerateArray()) { slug ??= m.GetStringOrNull("pageSlug"); }
        slug ??= el.GetStringOrNull("productSlug")?.Replace("/home", "");
        slug ??= el.GetStringOrNull("urlSlug");
        return string.IsNullOrWhiteSpace(slug)
            ? "https://store.epicgames.com/pt-BR/free-games"
            : $"https://store.epicgames.com/pt-BR/p/{slug}";
    }
}

internal static class JsonExt
{
    public static string? GetStringOrNull(this JsonElement el, string prop) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;
}
