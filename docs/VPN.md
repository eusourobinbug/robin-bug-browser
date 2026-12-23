# VPN opcional — plano de integração

**Estado atual (v1.0):** o navegador **detecta de verdade** se há uma VPN ativa no Windows
(`src/RobinBug.Core/Vpn/VpnStatus.cs`, lendo os adaptadores de rede: WireGuard/Wintun, TAP/OpenVPN,
PPP, NordLynx, Tailscale etc.) e mostra isso em **Ajustes → VPN**. Conectar e desconectar pelo
navegador **ainda não está implementado**: nada na interface finge uma conexão.

A ideia é **não criar uma VPN própria**: integrar com um cliente que o usuário já usa.

## Arquitetura proposta

```csharp
public interface IVpnProvider
{
    string Id { get; }                 // "wireguard", "windows-ras", "mullvad"...
    string DisplayName { get; }
    bool IsInstalled();                // cliente/CLI presente na máquina
    Task<VpnState> GetStateAsync();    // Desconectado / Conectando / Conectado(servidor, IP) / Erro
    Task<IReadOnlyList<string>> ListProfilesAsync();
    Task ConnectAsync(string profile, CancellationToken ct);
    Task DisconnectAsync(CancellationToken ct);
}
```

- Um `VpnService` escolhe o provedor configurado, consulta o estado a cada ~5 s (ou por evento
  quando o cliente oferecer) e expõe para a UI: indicador na barra (escudo/cadeado), botão
  Conectar/Desconectar e lista de perfis.
- O estado exibido vem **sempre** do cliente/sistema (nunca de um "achismo" do app).
- Erros do cliente aparecem como texto; nenhuma credencial é guardada pelo navegador — perfis e
  logins ficam no próprio cliente VPN.

## Provedores candidatos (ordem de prioridade)

| Provedor | Como integrar | Estado real | Observações |
|---|---|---|---|
| **VPN nativa do Windows** (IKEv2/SSTP/L2TP) | `rasdial "Perfil"` / `rasdial "Perfil" /disconnect`; perfis via PowerShell `Get-VpnConnection` | `Get-VpnConnection` → `ConnectionStatus` | Já vem no Windows; ótimo primeiro alvo |
| **WireGuard for Windows** | `wireguard.exe /installtunnelservice <arquivo.conf>` e `/uninstalltunnelservice <nome>` | `wg.exe show` (handshake recente = conectado) | Exige permissão de administrador para instalar o túnel |
| **Mullvad** | CLI `mullvad connect` / `mullvad disconnect` | `mullvad status` | CLI oficial e estável |
| **OpenVPN (GUI 2.6+)** | `openvpn-gui.exe --command connect <perfil>` / `disconnect` | `--command status` ou interface de gerência | |
| Outros (Proton, Nord, Surfshark…) | Só se o fornecedor tiver CLI/API documentada | — | Sem integração “por clique simulado” |

## Alternativa só para o navegador (sem VPN do sistema)

O WebView2 aceita proxy por ambiente: `CoreWebView2EnvironmentOptions.AdditionalBrowserArguments =
"--proxy-server=socks5://127.0.0.1:1080"`. Serve para um proxy SOCKS de um cliente já instalado.
Limitação: o ambiente WebView2 precisa ser recriado (fechar e reabrir as abas) para trocar.

## Passos de implementação

1. `IVpnProvider` + `WindowsRasProvider` (rasdial/Get-VpnConnection) + testes com saída simulada dos comandos.
2. UI: indicador na barra e seção de Ajustes com perfil, Conectar/Desconectar e estado vindo do provedor.
3. `WireGuardProvider` e `MullvadProvider` (detectar instalação pelo caminho/registro).
4. Opção "proxy só do navegador" (recria o ambiente WebView2).
5. Testes manuais com cada cliente instalado; documentar o que foi verificado.
