namespace RobinBug.Core.Radar;

/// <summary>
/// Dados de DEMONSTRAÇÃO — nunca misturados com as ofertas reais: não são gravados no estado,
/// não geram notificação e aparecem com a etiqueta "DEMONSTRAÇÃO" só quando o filtro está ligado.
/// </summary>
public static class DemoOffers
{
    public static IReadOnlyList<GameOffer> Create(DateTimeOffset now) => new[]
    {
        Demo("demo:1", "Exemplo — Aventura Neon", "Epic Games Store", OfferKind.FreeToKeep, 59.99m, now.AddDays(3)),
        Demo("demo:2", "Exemplo — Corrida Pixel", "Steam", OfferKind.FreeToPlayLimited, 39.99m, now.AddDays(2)),
        Demo("demo:3", "Exemplo — Arena Online", "Steam", OfferKind.FreeForever, null, null),
        Demo("demo:4", "Exemplo — RPG Clássico", "GOG", OfferKind.FreeToKeep, 24.99m, null),
    };

    private static GameOffer Demo(string id, string title, string store, OfferKind kind, decimal? price, DateTimeOffset? end) => new()
    {
        Id = id,
        Store = "demo",
        StoreDisplayName = store,
        Title = title,
        StoreUrl = "about:blank",
        Kind = kind,
        OriginalPrice = price,
        Currency = "BRL",
        EndsAt = end,
        IsDemoData = true,
        Note = "Dado fictício de demonstração — não é uma oferta real.",
    };
}
