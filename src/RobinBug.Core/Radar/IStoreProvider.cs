namespace RobinBug.Core.Radar;

/// <summary>
/// Integração de uma loja. Para adicionar outra loja: implemente esta interface e registre a classe
/// em <see cref="StoreProviders.CreateDefault"/>.
/// </summary>
public interface IStoreProvider
{
    /// <summary>Identificador curto e estável ("steam", "epic", "gog").</summary>
    string StoreId { get; }
    string DisplayName { get; }
    /// <summary>Descrição das fontes usadas (aparece no app e no README).</summary>
    string SourceDescription { get; }
    /// <summary>O que esta loja consegue informar com fonte confiável, por categoria.</summary>
    IReadOnlyList<SourceCapability> Capabilities { get; }

    Task<ProviderResult> FetchAsync(HttpClient http, CancellationToken ct);
}

public static class StoreProviders
{
    public static List<IStoreProvider> CreateDefault() => new()
    {
        new EpicProvider(),
        new SteamProvider(),
        new GogProvider(),
    };

    public static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            UseCookies = false,
        };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " + BrandInfo.UserAgentProduct);
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("pt-BR,pt;q=0.9,en;q=0.6");
        return http;
    }
}
