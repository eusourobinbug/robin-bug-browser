namespace RobinBug.Core.Radar;

/// <summary>Tipo de promoção exibido no Radar.</summary>
public enum OfferKind
{
    /// <summary>Jogo pago oferecido por tempo limitado que fica na conta depois do resgate.</summary>
    FreeToKeep,
    /// <summary>Acesso grátis que expira (ex.: fim de semana gratuito).</summary>
    FreeToPlayLimited,
    /// <summary>Free-to-play permanente (filtro separado, oculto por padrão).</summary>
    FreeForever,
    /// <summary>Oferta grátis para ficar anunciada, mas que ainda não começou.</summary>
    Upcoming,
}

public enum ProductType { Game, Dlc, Demo, Bundle, Soundtrack, Other }

/// <summary>Motivo de uma oferta não entrar na lista (para depuração e testes).</summary>
public enum ExclusionReason
{
    None,
    NotAvailableInRegion,
    Dlc,
    Demo,
    NotAGame,
    RequiresSubscription,
    NotFree,
    KeepNotConfirmed,
    Expired,
}

/// <summary>
/// Fatos brutos que um provedor de loja conseguiu verificar na fonte. O classificador decide o tipo
/// final a partir daqui — o provedor nunca decide sozinho só pelo preço zero.
/// </summary>
public sealed class OfferCandidate
{
    public required string Store { get; init; }          // "steam", "epic", "gog"
    public required string StoreProductId { get; init; }
    public required string Title { get; init; }
    public string? CoverUrl { get; init; }
    public required string StoreUrl { get; init; }
    public ProductType ProductType { get; init; } = ProductType.Game;

    /// <summary>Preço normal verificado na fonte (null = não verificado).</summary>
    public decimal? OriginalPrice { get; init; }
    public string? Currency { get; init; }
    /// <summary>Preço atual na fonte para a região consultada.</summary>
    public decimal? FinalPrice { get; init; }

    /// <summary>true = a fonte confirma que o item fica na conta após o resgate; null = a fonte não diz.</summary>
    public bool? KeepAfterClaimConfirmed { get; init; }
    /// <summary>true = a fonte diz que o acesso grátis expira (ex.: free weekend).</summary>
    public bool LimitedTimeAccess { get; init; }
    /// <summary>true = jogo é free-to-play permanente.</summary>
    public bool FreeToPlayPermanent { get; init; }
    public bool RequiresSubscription { get; init; }
    /// <summary>A oferta foi consultada para a região Brasil e está disponível lá.</summary>
    public bool AvailableInRegion { get; init; } = true;

    public DateTimeOffset? PromoStart { get; init; }
    public DateTimeOffset? PromoEnd { get; init; }

    public string? Note { get; init; }
}

/// <summary>Oferta já classificada, pronta para exibir e persistir.</summary>
public sealed class GameOffer
{
    public required string Id { get; init; }               // "{loja}:{id}" estável entre consultas
    public required string Store { get; init; }
    public required string StoreDisplayName { get; init; }
    public required string Title { get; init; }
    public string? CoverUrl { get; init; }
    public required string StoreUrl { get; init; }
    public OfferKind Kind { get; init; }
    public decimal? OriginalPrice { get; init; }
    public string? Currency { get; init; }
    public DateTimeOffset? StartsAt { get; init; }
    public DateTimeOffset? EndsAt { get; init; }
    public string? Note { get; init; }
    public bool IsDemoData { get; init; }
    public DateTimeOffset FirstSeenUtc { get; set; }

    public bool IsExpired(DateTimeOffset now) => EndsAt is { } end && end <= now;
}

/// <summary>O que uma loja consegue (ou não) informar com fonte confiável.</summary>
public sealed record SourceCapability(OfferKind Kind, bool Supported, string Detail);

public sealed class ProviderResult
{
    public List<OfferCandidate> Candidates { get; } = new();
    /// <summary>Avisos não fatais (ex.: um item não pôde ser verificado).</summary>
    public List<string> Warnings { get; } = new();
}
