# 🎭 Robin Bug Browser — navegador gamer com Radar de jogos grátis

> ## 🚧 EM DESENVOLVIMENTO / BASTIDORES
> Este pacote mostra o código Windows em construção. **Não há download,
> instalador nem APK públicos aqui** — os binários antigos ficaram fora.

🎭 **Robin Bug:** "Jogo pago de graça para ficar na conta, e você só descobre
depois que acabou? Meu plano maligno é o Radar te avisar antes."

## O gancho: Radar Gamer 🎮

Aba fixa que procura jogos normalmente pagos que estão **grátis para ficar**
na Steam, Epic Games Store e GOG (região Brasil), classifica com regra
honesta (preço zero sozinho não basta: a loja precisa confirmar que fica na
conta), mostra prazo quando a fonte informa e avisa quando aparece oferta
nova. O resgate é feito por você, na loja oficial.

Limites ditos em voz alta: as lojas não têm API oficial documentada de
brindes; as fontes são endpoints públicos das próprias lojas, podem mudar, e
alguns prazos não são publicados (a tela mostra "Prazo não informado").
Respeite os termos de cada loja; nenhuma chave de API é usada nem incluída.

## Também tem (em desenvolvimento)

- Bloqueador de anúncios com listas públicas baixadas em tempo de execução
  (EasyList/EasyPrivacy — não redistribuídas no código).
- Gerenciador de downloads com fila, pausa/retomada validada e modo jogo.
- Salvar vídeo **só do que você tem direito de baixar** (seus vídeos,
  conteúdo liberado ou com permissão). Sem DRM, sem conteúdo protegido
  embutido.
- Detecção de VPN ativa (conexão VPN é plano, não função pronta).

## 🤖 Bugzinho explica

1. Abra a aba Radar Gamer.
2. Veja o que está grátis para ficar, em qual loja e até quando.
3. Clique em "Abrir na loja oficial" e resgate na sua conta.
4. Ative o aviso para não perder a próxima.

## Estado atual

- Código Windows (C# + WPF + WebView2, .NET 8) + instalador em código.
- **Fora deste pacote:** versão Android (Kotlin), testes automatizados com
  respostas capturadas das lojas, páginas de teste internas e todos os
  binários (`dist/`, APKs, instalador compilado). Ver `docs/PENDENCIAS.md`.
- Guia técnico original em `docs/GUIA-ORIGINAL.md`.

---
🎭 Robin Bug cria. 🤖 Bugzinho explica. Você usa, aprende e compartilha.
@eusourobinbug · https://eusourobinbug.github.io/links/
