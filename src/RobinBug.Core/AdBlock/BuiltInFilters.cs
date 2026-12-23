namespace RobinBug.Core.AdBlock;

/// <summary>
/// Regras mínimas embutidas, escritas para o Robin Bug Browser. Garantem proteção básica na
/// primeira execução, antes de as listas públicas serem baixadas, e sem internet.
/// </summary>
public static class BuiltInFilters
{
    public const string Text = """
! Title: Robin Bug — regras embutidas
! Redes de anúncio e rastreadores muito comuns
||doubleclick.net^
||googlesyndication.com^
||googleadservices.com^
||google-analytics.com^
||googletagservices.com^
||adservice.google.com^
||pagead2.googlesyndication.com^
||adnxs.com^
||taboola.com^$third-party
||outbrain.com^$third-party
||criteo.com^$third-party
||criteo.net^$third-party
||amazon-adsystem.com^
||scorecardresearch.com^
||quantserve.com^
||adsrvr.org^
||rubiconproject.com^
||pubmatic.com^
||openx.net^
||moatads.com^
||hotjar.com^$third-party
||popads.net^
||popcash.net^
||propellerads.com^
||exoclick.com^
||adsterra.com^
||mgid.com^$third-party
! Caminhos genéricos de anúncio
/adserver/*$third-party
/pagead/js/*
! Cosméticos genéricos seguros
##.adsbygoogle
##ins.adsbygoogle
##[id^="google_ads_iframe"]
##[id^="div-gpt-ad"]
##.ad-banner
##.banner-ad
##.ad-slot
##.ad-container
##.advertisement
##[data-ad-slot]
##.taboola
##[id^="taboola-"]
##.OUTBRAIN
""";
}
