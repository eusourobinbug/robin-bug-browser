namespace RobinBug.Core.Radar;

/// <summary>
/// Regras de classificação do Radar Gamer. Tudo aqui é puro (sem rede) para ser testável.
/// Preço zero sozinho NÃO confirma "grátis para ficar": a fonte precisa confirmar que o item fica
/// na conta (KeepAfterClaimConfirmed == true) e que antes era pago (OriginalPrice &gt; 0).
/// </summary>
public static class OfferClassifier
{
    public readonly record struct Result(OfferKind? Kind, ExclusionReason Reason)
    {
        public bool Included => Kind is not null;
    }

    public static Result Classify(OfferCandidate c, DateTimeOffset now)
    {
        if (!c.AvailableInRegion) return new(null, ExclusionReason.NotAvailableInRegion);

        switch (c.ProductType)
        {
            case ProductType.Dlc: return new(null, ExclusionReason.Dlc);
            case ProductType.Demo: return new(null, ExclusionReason.Demo);
            case ProductType.Soundtrack:
            case ProductType.Other: return new(null, ExclusionReason.NotAGame);
        }

        if (c.RequiresSubscription) return new(null, ExclusionReason.RequiresSubscription);

        if (c.PromoEnd is { } end && end <= now) return new(null, ExclusionReason.Expired);

        if (c.FreeToPlayPermanent) return new(OfferKind.FreeForever, ExclusionReason.None);

        if (c.LimitedTimeAccess) return new(OfferKind.FreeToPlayLimited, ExclusionReason.None);

        var wasPaid = c.OriginalPrice is > 0m;
        var isFreeNow = c.FinalPrice is 0m;

        // Promoção anunciada para o futuro (ex.: próximo jogo grátis da Epic).
        if (c.PromoStart is { } start && start > now)
        {
            if (wasPaid && c.KeepAfterClaimConfirmed == true) return new(OfferKind.Upcoming, ExclusionReason.None);
            return new(null, ExclusionReason.NotFree);
        }

        if (!isFreeNow) return new(null, ExclusionReason.NotFree);
        if (!wasPaid) return new(null, ExclusionReason.KeepNotConfirmed);
        if (c.KeepAfterClaimConfirmed != true) return new(null, ExclusionReason.KeepNotConfirmed);

        return new(OfferKind.FreeToKeep, ExclusionReason.None);
    }

    public static GameOffer ToOffer(OfferCandidate c, OfferKind kind, string storeDisplayName, DateTimeOffset now) => new()
    {
        Id = $"{c.Store}:{c.StoreProductId}",
        Store = c.Store,
        StoreDisplayName = storeDisplayName,
        Title = c.Title.Trim(),
        CoverUrl = c.CoverUrl,
        StoreUrl = c.StoreUrl,
        Kind = kind,
        OriginalPrice = c.OriginalPrice is > 0m ? c.OriginalPrice : null,
        Currency = c.Currency,
        StartsAt = c.PromoStart,
        EndsAt = c.PromoEnd,
        Note = c.Note,
        FirstSeenUtc = now,
    };

    public static string KindLabel(OfferKind kind) => kind switch
    {
        OfferKind.FreeToKeep => "Grátis para ficar",
        OfferKind.FreeToPlayLimited => "Grátis para jogar por tempo limitado",
        OfferKind.FreeForever => "Grátis permanente",
        OfferKind.Upcoming => "Em breve: grátis para ficar",
        _ => kind.ToString(),
    };
}
