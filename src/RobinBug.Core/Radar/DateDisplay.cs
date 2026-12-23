using System.Globalization;

namespace RobinBug.Core.Radar;

public static class DateDisplay
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Converte um instante UTC para o fuso do Windows e formata em pt-BR.</summary>
    public static string FormatEnd(DateTimeOffset? endsAt, TimeZoneInfo? zone = null)
    {
        if (endsAt is null) return "Prazo não informado";
        var local = TimeZoneInfo.ConvertTime(endsAt.Value, zone ?? TimeZoneInfo.Local);
        return "Termina em " + local.ToString("dd/MM/yyyy 'às' HH:mm", PtBr);
    }

    public static string FormatStart(DateTimeOffset? startsAt, TimeZoneInfo? zone = null)
    {
        if (startsAt is null) return "Início não informado";
        var local = TimeZoneInfo.ConvertTime(startsAt.Value, zone ?? TimeZoneInfo.Local);
        return "Começa em " + local.ToString("dd/MM/yyyy 'às' HH:mm", PtBr);
    }

    public static string FormatPrice(decimal? price, string? currency)
    {
        if (price is null) return "";
        if (string.Equals(currency, "BRL", StringComparison.OrdinalIgnoreCase))
            return price.Value.ToString("C", PtBr);
        return $"{price.Value.ToString("N2", PtBr)} {currency}".Trim();
    }

    public static string FormatAgo(DateTimeOffset? when, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        if (when is null) return "nunca";
        var local = TimeZoneInfo.ConvertTime(when.Value, zone ?? TimeZoneInfo.Local);
        return local.ToString("dd/MM 'às' HH:mm", PtBr);
    }
}
