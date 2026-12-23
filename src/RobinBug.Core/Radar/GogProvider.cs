using System.Globalization;
using System.Text.Json;

namespace RobinBug.Core.Radar;

/// <summary>
/// GOG — API pública do catálogo (catalog.gog.com/v1/catalog), a mesma usada pela loja, com
/// countryCode=BR e currencyCode=BRL. Itens com desconto que zera o preço = grátis para ficar
/// (na GOG tudo que entra na biblioteca é permanente e sem DRM). Itens de preço base zero e sem
/// desconto = grátis permanente. Demos e DLCs são separados pelo tipo/tag do próprio catálogo.
/// </summary>
public sealed class GogProvider : IStoreProvider
{
    private const string Base = "https://catalog.gog.com/v1/catalog?countryCode=BR&currencyCode=BRL&locale=en-US&productType=in:game,pack";
    public const string DiscountedFreeUrl = Base + "&limit=48&price=between:0,0&discounted=eq:true&order=desc:trending";
    public const string FreeUrl = Base + "&limit=48&price=between:0,0&order=desc:trending";

    public string StoreId => "gog";
    public string DisplayName => "GOG";
    public string SourceDescription => "API pública do catálogo GOG (catalog.gog.com) com país BR e preços em BRL.";

    public IReadOnlyList<SourceCapability> Capabilities { get; } = new[]
    {
        new SourceCapability(OfferKind.FreeToKeep, true, "Jogos com desconto de 100% no catálogo (ficam na biblioteca). O catálogo não publica o prazo; o brinde da página inicial (banner \"giveaway\") só aparece se também estiver no catálogo."),
        new SourceCapability(OfferKind.FreeToPlayLimited, false, "A GOG não oferece acesso grátis temporário."),
        new SourceCapability(OfferKind.FreeForever, true, "Jogos de preço zero no catálogo (demos excluídas)."),
        new SourceCapability(OfferKind.Upcoming, false, "A GOG não anuncia brindes futuros em fonte pública."),
    };

    public async Task<ProviderResult> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var result = new ProviderResult();
        var discounted = await http.GetStringAsync(DiscountedFreeUrl, ct).ConfigureAwait(false);
        result.Candidates.AddRange(Parse(discounted, discountedFeed: true));

        try
        {
            var free = await http.GetStringAsync(FreeUrl, ct).ConfigureAwait(false);
            var known = result.Candidates.Select(c => c.StoreProductId).ToHashSet();
            result.Candidates.AddRange(Parse(free, discountedFeed: false).Where(c => !known.Contains(c.StoreProductId)));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            result.Warnings.Add($"GOG: lista de jogos grátis permanentes indisponível ({ex.Message})");
        }
        return result;
    }

    public static List<OfferCandidate> Parse(string json, bool discountedFeed)
    {
        var list = new List<OfferCandidate>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("products", out var products)) return list;

        foreach (var p in products.EnumerateArray())
        {
            var id = p.TryGetProperty("id", out var idEl) ? idEl.ToString() : null;
            var title = p.GetStringOrNull("title");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title)) continue;

            var productType = (p.GetStringOrNull("productType") ?? "game").ToLowerInvariant();
            var isDemo = title.Contains(" demo", StringComparison.OrdinalIgnoreCase) || title.EndsWith("Demo", StringComparison.OrdinalIgnoreCase);
            if (p.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array)
                foreach (var t in tags.EnumerateArray())
                    if (string.Equals(t.GetStringOrNull("slug"), "demo", StringComparison.OrdinalIgnoreCase)) isDemo = true;

            var type = isDemo ? ProductType.Demo : productType switch
            {
                "game" => ProductType.Game,
                "pack" => ProductType.Bundle,
                "dlc" => ProductType.Dlc,
                _ => ProductType.Other,
            };

            decimal? baseAmount = null, finalAmount = null;
            string? currency = null;
            var hasPrice = p.TryGetProperty("price", out var price) && price.ValueKind == JsonValueKind.Object;
            if (hasPrice)
            {
                if (price.TryGetProperty("baseMoney", out var bm)) { baseAmount = Money(bm); currency = bm.GetStringOrNull("currency"); }
                if (price.TryGetProperty("finalMoney", out var fm)) finalAmount = Money(fm);
            }

            var isGiveaway = discountedFeed && baseAmount is > 0m && finalAmount is 0m;

            list.Add(new OfferCandidate
            {
                Store = "gog",
                StoreProductId = id!,
                Title = title!,
                CoverUrl = p.GetStringOrNull("coverHorizontal"),
                StoreUrl = (p.GetStringOrNull("storeLink") ?? $"https://www.gog.com/game/{p.GetStringOrNull("slug")}").Replace("/en/", "/pt/"),
                ProductType = type,
                OriginalPrice = baseAmount,
                FinalPrice = finalAmount,
                Currency = currency ?? "BRL",
                AvailableInRegion = hasPrice, // sem preço para BR = não vendido aqui
                KeepAfterClaimConfirmed = isGiveaway ? true : null,
                FreeToPlayPermanent = !discountedFeed && baseAmount is 0m && finalAmount is 0m,
                Note = isGiveaway ? "GOG: o jogo entra na sua biblioteca e fica (sem DRM). A GOG não publica o prazo no catálogo." : null,
            });
        }
        return list;
    }

    private static decimal? Money(JsonElement m) =>
        decimal.TryParse(m.GetStringOrNull("amount"), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;
}
