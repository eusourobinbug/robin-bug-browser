using System.Net.NetworkInformation;

namespace RobinBug.Core.Vpn;

/// <summary>
/// Detecção REAL (somente leitura) de uma VPN ativa no Windows, olhando os adaptadores de rede.
/// Conectar/desconectar ainda não está integrado — ver docs/VPN.md para o plano de integração.
/// </summary>
public static class VpnStatus
{
    private static readonly string[] Markers =
    {
        "vpn", "wireguard", "wintun", "tap-windows", "tap adapter", "openvpn", "nordlynx", "proton", "mullvad", "tailscale", "zerotier", "cloudflare warp", "fortinet", "cisco anyconnect", "globalprotect", "softether", "expressvpn", "surfshark",
    };

    public sealed record Result(bool Active, string? AdapterName);

    public static Result Detect()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                var text = (ni.Name + " " + ni.Description).ToLowerInvariant();
                var isPpp = ni.NetworkInterfaceType == NetworkInterfaceType.Ppp;
                if (isPpp || Markers.Any(m => text.Contains(m)))
                    return new Result(true, string.IsNullOrWhiteSpace(ni.Description) ? ni.Name : ni.Description);
            }
        }
        catch { }
        return new Result(false, null);
    }
}
