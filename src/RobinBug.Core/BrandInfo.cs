namespace RobinBug.Core;

/// <summary>
/// Nome e identidade do app. Para trocar o nome do navegador, mude só estas constantes
/// (e o AssemblyName/Product no .csproj do RobinBug.Browser, se quiser o .exe com outro nome).
/// </summary>
public static class BrandInfo
{
    /// <summary>Nome exibido em todo o app (título, bandeja, notificações, assinatura).</summary>
    public const string AppName = "Robin Bug Browser";

    /// <summary>Primeira parte do nome no logo (branca).</summary>
    public const string LogoPart1 = "Robin ";

    /// <summary>Segunda parte do nome no logo (vermelha, padrão Estilo Bug).</summary>
    public const string LogoPart2 = "Bug";

    /// <summary>Nome da pasta de dados em %LOCALAPPDATA%. Sem espaços para evitar problemas.</summary>
    public const string DataFolderName = "RobinBugBrowser";

    public const string Version = "1.0.0";

    public static string UserAgentProduct => $"RobinBugBrowser/{Version}";

    /// <summary>Assinatura obrigatória do bloco "Robin Bug — Canais".</summary>
    public static string Signature => $"{AppName} · por Robin Bug — @eusourobinbug";
}
