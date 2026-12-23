# Robin Bug Browser

Navegador gamer para **Windows** e **Android**, em português do Brasil, com tema escuro **Estilo Bug**.
Windows: **C# + WPF + WebView2 (.NET 8)**, com instalador. Android: **Kotlin + Jetpack Compose + WebView** (pasta [`android/`](android/)).

**Baixar pronto** (pasta `dist/`, gerada pelos scripts abaixo):
- `RobinBugBrowser-Setup.exe` — instalador para Windows (cria atalho na Área de Trabalho e no menu Iniciar).
- `RobinBugBrowser-Android.apk` — Android 10 ou mais novo (universal). `RobinBugBrowser-Android-arm64.apk` é a versão menor para celulares de 64 bits (quase todos de 2017 para cá).

- **Radar Gamer** (função principal): acha jogos normalmente pagos que estão **grátis para ficar** na Steam, Epic Games Store e GOG (região Brasil).
- **Gerenciador de downloads**: fila persistente, prioridade, downloads simultâneos, limite de velocidade, **modo jogo**, pausa/retomada validada.
- **Salvar vídeo**: baixa vídeos do **YouTube, Instagram, TikTok, Facebook, X, Twitch, Reddit, Kwai, Dailymotion, SoundCloud…** (via yt-dlp, escolhendo a qualidade ou só o áudio em MP3) e arquivos com link direto. Não baixa conteúdo com DRM.
- **Bloqueador de anúncios** integrado (EasyList, EasyPrivacy, EasyList Portuguese), ativo em todas as abas e pop-ups, **incluindo os anúncios de vídeo do YouTube**.
- **VPN**: detecção real de VPN ativa; integração planejada em [docs/VPN.md](docs/VPN.md).

App por **Robin Bug — @eusourobinbug** (bloco "Robin Bug — Canais" no Radar e nos Ajustes).

---

## Compilar e rodar no Windows

Requisitos:
- Windows 10 (20H1+) ou 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) — `winget install Microsoft.DotNet.SDK.8`
- Microsoft Edge **WebView2 Runtime** (já vem no Windows 11; no 10, instale pelo site da Microsoft)
- Para baixar vídeos de redes sociais: **yt-dlp** e **FFmpeg** (o FFmpeg junta vídeo + áudio e converte para MP3)

```powershell
winget install yt-dlp.yt-dlp
```

```powershell
winget install Gyan.FFmpeg
```

O navegador procura `yt-dlp.exe` e `ffmpeg.exe` nesta ordem: ao lado do `RobinBugBrowser.exe`, na subpasta `tools`
ao lado dele, em `%LOCALAPPDATA%\RobinBugBrowser\tools`, no PATH e nas pastas do winget. Para distribuir o app
pronto para uso, copie os dois `.exe` para a pasta do navegador. Atualizar o yt-dlp (os sites mudam com frequência):
`yt-dlp -U` ou `winget upgrade yt-dlp.yt-dlp`.

Na pasta do projeto:

```powershell
dotnet build RobinBugBrowser.sln -c Release
```

```powershell
dotnet run --project src/RobinBug.Browser -c Release
```

Começar só na bandeja (Radar ativo, sem abrir janela nem o motor de páginas):

```powershell
dotnet run --project src/RobinBug.Browser -c Release -- --tray
```

Gerar um .exe para distribuir (pasta `publish`, sem precisar instalar o .NET):

```powershell
dotnet publish src/RobinBug.Browser -c Release -r win-x64 --self-contained true -o publish
```

O executável fica em `src/RobinBug.Browser/bin/Release/net8.0-windows/RobinBugBrowser.exe` (ou em `publish/`).
Dados do usuário: `%LOCALAPPDATA%\RobinBugBrowser` (ajustes, estado do Radar, fila de downloads, listas de filtros, perfil do WebView2).

### Instalador para Windows

```powershell
powershell -ExecutionPolicy Bypass -File installeruild-installer.ps1
```

Gera `dist\RobinBugBrowser-Setup.exe` (um arquivo só, ~160 MB, com o navegador, o .NET e o yt-dlp dentro). O instalador:
- instala só para o usuário em `%LOCALAPPDATA%\Programs\Robin Bug Browser` (sem senha de administrador; dá para escolher outra pasta);
- cria os atalhos na **Área de Trabalho** e no **menu Iniciar** (opcionais);
- oferece instalar o FFmpeg pelo winget (necessário para 1080p e MP3);
- registra em *Configurações → Aplicativos* para desinstalar (desinstalar pergunta se apaga também os dados).

Modo silencioso: `RobinBugBrowser-Setup.exe --silent [--dir "C:\pasta"] [--no-shortcuts]`. Tela: [docs/installer/instalador.png](docs/installer/instalador.png).

### Ícone

O ícone (antenas, olhos em anel, sorriso em "D") fica em [`branding/icon.xaml`](branding/icon.xaml).
`powershell -File branding
ender-icons.ps1` gera o `.ico` do Windows, os PNGs e os ícones do Android.

### Trocar o nome do navegador

Mude as constantes em [`src/RobinBug.Core/BrandInfo.cs`](src/RobinBug.Core/BrandInfo.cs) (`AppName`, `LogoPart1`, `LogoPart2`).
Para o .exe também mudar de nome, ajuste `AssemblyName`/`Product` em [`src/RobinBug.Browser/RobinBug.Browser.csproj`](src/RobinBug.Browser/RobinBug.Browser.csproj).

### Estrutura

```
src/RobinBug.Core/       lógica sem interface (testável)
  Radar/                 lojas (Epic, Steam, GOG), classificador, serviço, dados de demonstração
  AdBlock/               motor de filtros, cosméticos, listas com cache, regras embutidas, YouTube
  Downloads/             gerenciador HTTP (Range/If-Range), limitador, nomes de arquivo, yt-dlp (YtDlp.cs)
  Settings/, Vpn/, Net/  ajustes, detecção de VPN, servidor HTTP mínimo de teste
src/RobinBug.Browser/    app WPF (abas, WebView2, Radar, Ajustes, Downloads, bandeja)
  Bench/                 medição do bloqueador (--bench), autoteste (--selftest), YouTube real (--yttest)
  TestPages/             páginas locais com anúncios, iframes, rastreadores e conteúdo dinâmico
tests/RobinBug.Core.Tests/  testes automatizados (xUnit) + fixtures com respostas reais das lojas
docs/                    resultados medidos, telas do autoteste, plano da VPN
```

---

## Versão Android

Mesmas funções do Windows, adaptadas ao celular: navegador com abas, **bloqueador de anúncios** (mesmas listas e regras, incluindo anúncios do YouTube), **Radar Gamer** com aviso em segundo plano (WorkManager), **salvar vídeo** de YouTube/Instagram/TikTok/etc. com yt-dlp + FFmpeg embutidos (youtubedl-android) e downloads comuns pelo gerenciador do Android. Os arquivos vão para **Downloads/Robin Bug**. Compartilhar um link de vídeo de outro app para o Robin Bug Browser abre o menu de download.

O módulo `android/core` é a mesma lógica do `RobinBug.Core` (filtros, Radar, regras do yt-dlp) em Kotlin puro, com testes (`gradlew :core:test`; `-Plive` consulta as lojas de verdade).

Compilar (requer Android SDK com a plataforma 37.1 e o JDK do Android Studio):

```powershell
cd android
$env:JAVA_HOME = "C:\Program Files\Android\Android Studio\jbr"
.\gradlew :app:assembleRelease
```

Saída em `android/app/build/outputs/apk/release/` (universal, arm64-v8a, armeabi-v7a). Sem `android/keystore.properties` o APK é assinado com a chave de debug (instala normalmente, mas para publicar na Play Store crie uma chave própria: `storeFile`, `storePassword`, `keyAlias`, `keyPassword`).

Instalar no celular: copie o APK, abra-o e permita "instalar apps desconhecidos" para o app de arquivos/navegador usado.

Limitações: não baixa vídeos com DRM. O bloqueio é feito pelo WebView (sem o tipo exato de cada requisição, então o tipo é deduzido). 

### Teste no emulador (06/12/2026, Android 16, Pixel 7 virtual)

Para testar no PC: `gradlew :app:assembleDebug -Px86` (inclui x86_64 só nesse build) e instale `app-x86_64-debug.apk` no emulador.

| Teste | Resultado |
|---|---|
| Abrir o app, navegar, abas | OK, sem travamentos |
| Bloqueador em site com anúncios (uol.com.br), ligado × desligado | requisições de anúncio **30 → 3**; espaços de anúncio visíveis **4 → 0**; página normal |
| YouTube (3 vídeos) | vídeos tocam do início; nenhum anúncio. *Com o bloqueador desligado o YouTube também não mostrou anúncios nesse emulador novo, então este teste não prova o bloqueio no YouTube do Android* |
| Salvar vídeo do YouTube (480p) pelo botão vermelho | MP4 de 12,7 MB em Downloads/Robin Bug, notificação "Download concluído" |
| Compartilhar link do Dailymotion de outro app → Só o áudio | MP3 de 1,4 MB (FFmpeg) em Downloads/Robin Bug |
| Download interrompido (emulador fechou) → Tentar de novo | marcado "Interrompido" e concluído ao tentar de novo |
| Radar Gamer | Epic/Steam/GOG ok; Strange Antiquities até 10/12/2026 13:00 (igual ao PC); notificação enviada |
| Ajustes | listas EasyList/EasyPrivacy/Portuguese baixadas; troca de ajustes funciona |

Não testado: celular físico, Android 10–12, login em sites (Instagram etc.).

---

## 1. Radar Gamer

Aba fixa **Radar Gamer**. Consulta ao abrir o navegador e a cada **60 min** (configurável em Ajustes, mínimo 5),
com botão **Atualizar agora**. Cada loja mostra a **última consulta bem-sucedida**; se uma fonte falha, os
resultados anteriores continuam na tela com aviso **desatualizado**. Ofertas cujo prazo conhecido já passou
saem da lista ativa (mesmo se a loja estiver fora do ar).

**Classificação** (`OfferClassifier`, pura e testada):

| Tipo | Regra |
|---|---|
| **Grátis para ficar** | jogo com preço normal > 0, preço atual 0 na região BR **e** a loja confirma que fica na conta. Preço zero sozinho não basta. |
| **Grátis para jogar por tempo limitado** | a fonte diz que o acesso expira (ex.: fim de semana grátis). |
| **Grátis permanente** (free-to-play) | filtro separado, **oculto nos Destaques** por padrão. |
| Em breve | brinde já anunciado que ainda não começou (Epic). |
| Fora da lista | demos, DLCs, trilhas, itens que exigem assinatura, itens indisponíveis no Brasil, promoções expiradas. |

Cada cartão: nome, capa, loja, **preço anterior** (quando verificado), tipo, término (convertido para o
**fuso do Windows**) ou **"Prazo não informado"**, e botão **Abrir na loja oficial**. O resgate é feito
pelo usuário na loja.

**Notificação do Windows** quando aparece uma nova oferta grátis para ficar (pode desligar). As ofertas
notificadas ficam gravadas (`loja:id|prazo`), então reiniciar o app **não repete** o aviso; o mesmo jogo
numa promoção futura (outro prazo) avisa de novo. Opção **"Ao fechar, continuar na bandeja"**: as abas
são fechadas (o motor de páginas WebView2 para) e o Radar continua; ao voltar, as abas são reabertas.

**Dados de demonstração**: ficam em `DemoOffers`, só aparecem com o ajuste ligado, com etiqueta
"DEMONSTRAÇÃO", nunca são gravados no estado nem geram notificação.

### Fontes e limitações (verificadas em 06/12/2026)

Nenhuma das três lojas tem API oficial *documentada* para brindes; as fontes abaixo são endpoints públicos
que as próprias lojas usam nas páginas, sem login, consultados com país/moeda do Brasil.

| Loja | Fonte | Funciona para | Limitações |
|---|---|---|---|
| **Epic Games Store** | feed `freeGamesPromotions` (`country=BR`, `locale=pt-BR`) | Grátis para ficar (programa Jogos Grátis), com datas oficiais de início/fim e preço em BRL; Em breve | Não lista acesso temporário nem free-to-play. Endpoint não documentado: se mudar, o Radar mostra "a loja mudou o formato" e mantém o último resultado. |
| **Steam** | busca da loja (`maxprice=free&specials=1`, `cc=br`) → API `appdetails` (tipo jogo/DLC/demo, preço normal, disponibilidade BR) → página do jogo (campos `is_free_to_keep` e `free_to_keep_ends`) | Grátis para ficar **com prazo oficial**; free-to-play (top 24 da tag Free to Play, só jogos) | **Fim de semana grátis não tem fonte pública automatizável** — o app mostra essa limitação. Consulta até 20 itens com 100% de desconto por vez. |
| **GOG** | API do catálogo `catalog.gog.com/v1/catalog` (`countryCode=BR`, `currencyCode=BRL`) | Grátis para ficar (jogo com desconto que zera o preço; na GOG o jogo fica na biblioteca, sem DRM); free-to-play/grátis permanentes (demos excluídas) | O catálogo **não publica o prazo** ("Prazo não informado"). O brinde do banner da página inicial só aparece se também estiver no catálogo. Sem acesso temporário. |

Para adicionar outra loja: implemente `IStoreProvider` (`src/RobinBug.Core/Radar/IStoreProvider.cs`) e registre em `StoreProviders.CreateDefault()`.

---

## 2. Gerenciador de downloads

Painel lateral (botão de download na barra): fila persistente (`downloads.json`, volta depois de reiniciar),
**prioridade** (Baixa/Normal/Alta), progresso, **velocidade**, **tempo restante**, pausar/retomar/cancelar,
**limite de velocidade**, **downloads simultâneos** (1–10), **pasta de destino** e **Modo jogo** (aplica um
limite configurável a todos os downloads do gerenciador). Também dá para colar um link no painel ou usar
o menu do botão direito "Baixar link com o Robin Bug".

**Retomada**: o painel mostra em cada item se ele **pode ser retomado**. Só retoma quando o servidor aceita
`Range` **e** o arquivo remoto pode ser validado (ETag forte ou Last-Modified, enviados em `If-Range`). Se o
arquivo mudou no servidor, ele devolve o arquivo inteiro e o download recomeça do zero com aviso — nunca
emenda pedaços de versões diferentes. Servidor sem retomada → avisa que recomeça do zero.

**Downloads de sites**: por padrão vão para o gerenciador levando os cookies da sessão do site (os cookies
não são gravados em disco). Se o servidor recusar (401/403), o download é refeito pelo **fluxo nativo do
WebView2**, que aparece no mesmo painel indicando os controles disponíveis: pausar/retomar quando o site
permitir, sem fila e sem limite de velocidade. Dá para desligar o envio ao gerenciador em Ajustes.
Limitação: downloads disparados por formulário POST não são reenviados como POST.

## 3. Salvar vídeo

Botão de câmera na barra:

- **Redes e sites de vídeo** (YouTube, Shorts, Instagram, TikTok, Facebook/fb.watch, X/Twitter, Twitch, Reddit,
  Vimeo, Kwai, Dailymotion, SoundCloud, Pinterest, Threads, Bilibili, Kick, Rumble, LinkedIn, Tumblr, Bluesky):
  aparece **"Baixar este vídeo do …"** com as opções *Melhor qualidade*, *Até 1080p*, *Até 720p*, *Até 480p* e
  *Só o áudio (MP3)*. Em qualquer outro site aparece **"Tentar baixar o vídeo desta página com o yt-dlp"**
  (o yt-dlp suporta mais de 1.000 sites). Clique direito num link de vídeo dessas redes →
  **"Baixar vídeo deste link"**.
- O download entra na **mesma fila** do gerenciador (prioridade, simultâneos, pausar/retomar continuando o
  `.part`, cancelar apaga os parciais, limite de velocidade e modo jogo — o limite vale a partir do próximo
  início/retomada). O nome do arquivo é o título do vídeo + id: `Título [id].mp4`.
- **Login**: Instagram, Reddit e às vezes Facebook/X exigem conta. Entre na sua conta pelo próprio Robin Bug:
  o navegador passa os cookies **daquele site** ao yt-dlp num arquivo temporário (dentro de
  `%LOCALAPPDATA%\RobinBugBrowser\tmp`) que é apagado quando o download termina ou é cancelado. No YouTube os
  cookies não são enviados.
- Erros aparecem traduzidos no painel (exige login, vídeo indisponível, DRM, site não suportado, limite 429).
- Também lista arquivos com link direto (`<video src>`, `<source>`, respostas `video/*`, `<a download>`).
- **Não baixa conteúdo com DRM** (Netflix, Prime Video, Disney+, Spotify…). Baixe só o que você tem direito
  de baixar: seus vídeos, conteúdo liberado pelo autor ou com permissão.

## 4. VPN

Ver [docs/VPN.md](docs/VPN.md). Hoje: detecção real de VPN ativa (Ajustes → VPN). Conexão: planejada.

## 6. Bloqueador de anúncios

- Ativo por padrão em **todas as abas**, inclusive **pop-ups e novas janelas** (`window.open` vira aba com o
  bloqueador já conectado antes da primeira navegação). Sem extensão.
- **Rede**: `WebResourceRequested` do WebView2 com filtro `*` para todos os contextos e origens (inclusive
  iframes); requisição bloqueada recebe 403 antes de baixar. A página principal nunca é bloqueada.
- **Motor próprio** (`FilterEngine`), compartilhado entre as abas, com índice por token
  (~41 µs por requisição com ~112 mil regras). Suporta: `||dominio^`, `|inicio`, `fim|`, `*`, `^`, exceções
  `@@`, tipos (`script`, `image`, `stylesheet`, `xmlhttprequest`, `subdocument`, `media`, `font`, `object`,
  `ping`, `websocket`, `other`, `popup`), `third-party`/`first-party`, `domain=` (com `~`), `important`,
  exceções `$document`, `$elemhide`. Anúncios servidos pelo próprio site são pegos por regras de caminho.
- **Não suportado** (ignorado e contado em Ajustes): regras regex `/.../`, `$redirect`/`$rewrite` (pulados de
  propósito para não quebrar players que dependem do recurso substituto), `$csp`, `$removeparam`, scriptlets
  `##+js`, filtros procedurais `#?#`/`:has-text()`, domínios curinga `google.*`, `$generichide`.
  Na medição: 491 de ~140 mil linhas.
- **Cosmético**: CSS injetado em toda página (`AddScriptToExecuteOnDocumentCreated`) com seletores genéricos e
  por domínio, inserido em blocos (um seletor inválido não derruba os outros); vale para conteúdo dinâmico.
  Elementos cujas requisições foram bloqueadas (imagens, iframes, mídia) são recolhidos para não sobrar espaço vazio.
- **Escudo** ao lado da barra de endereços: número de bloqueios da aba atual e chave "Proteção neste site"
  (pausa só aquele site; salvo em `settings.json` e respeitado depois de reiniciar).
- **Listas**: baixadas em segundo plano a cada 4 dias, gravadas em cache; download inválido ou com falha
  mantém a última versão válida; funciona offline com o cache (e com as regras embutidas na 1ª execução).
- Com o navegador só na bandeja, **o motor de filtros não é iniciado** (só começa com a primeira aba web).
- **YouTube** (`src/RobinBug.Core/AdBlock/YouTubeAdBlock.cs`): os anúncios de vídeo vêm do próprio youtube.com
  dentro da resposta do player, então só bloquear domínios não basta. Um script roda antes da página e
  **tira os anúncios da resposta do player** (`adPlacements`, `playerAds`, `adSlots`) — no carregamento da
  página e na navegação interna (fetch `youtubei/v1/player`); se mesmo assim um anúncio começar, ele é
  silenciado, pulado e o botão "Pular" é clicado. Também esconde banners, "Patrocinado" do feed/busca/lateral
  e o aviso anti-bloqueador. Regras de rede extras bloqueiam as estatísticas de anúncio. Respeita a pausa por
  site do escudo. O YouTube muda isso com frequência: se voltar a aparecer anúncio, é aqui que se atualiza.
- Anúncios costurados no próprio arquivo de vídeo (SSAI) em outros sites não são removidos.

Licenças das listas: EasyList, EasyPrivacy e EasyList Portuguese — GPLv3 / CC BY-SA 3.0 (The EasyList authors).
As listas são baixadas dos sites oficiais em tempo de execução, não são redistribuídas no código.

---

## Testes executados (06/12/2026)

### Automatizados — `dotnet test` → **79 aprovados, 0 falhas**

```powershell
dotnet test tests/RobinBug.Core.Tests
```

- **Classificação** (13): grátis para ficar; preço zero sem confirmação ≠ grátis para ficar; nunca foi pago;
  DLC, demo, assinatura, fora da região, desconto parcial e expirado excluídos; fim de semana grátis; F2P;
  "em breve"; conversão de horário UTC → fuso do Windows e "Prazo não informado".
- **Parsers com respostas reais capturadas** (fixtures): Epic (Strange Antiquities = grátis para ficar até
  10/12/2026 13:00 de Brasília; ADD_ON excluído; desconto de 30% excluído), Steam (busca, appdetails e
  `free_to_keep_ends` reais; a DLC grátis para ficar é excluída), GOG (lista real só com demos → todas
  excluídas; brinde sintético no formato real → grátis para ficar sem prazo).
- **Serviço do Radar**: notificação **uma vez só mesmo após reinício**; nova promoção do mesmo jogo avisa
  de novo; **expiração** remove da lista ativa (mesmo com a loja offline); **falha de consulta** mantém os
  resultados e marca desatualizado; uma loja falhando não afeta as outras.
- **Bloqueador** (16): âncoras, exceções, `$important`, tipos, terceiros, `domain=`, `^`/`*`, `|`, `$popup`,
  `$document`/`$elemhide`, regras não suportadas contadas, cosméticos genéricos/específicos/exceções,
  escape de seletor malicioso, sufixos `.com.br`, validação de lista, **falha de atualização mantém a última
  lista válida e funciona offline**, **pausa por site sobrevive ao reinício**.
- **Downloads** (11, com servidor HTTP local): download íntegro; **pausar/retomar do ponto certo**; servidor
  sem Range recomeça; **arquivo remoto alterado (If-Range) recomeça com segurança**; cancelar apaga o
  parcial; **limite de velocidade respeitado**; simultâneos + **prioridade**; **fila persistida e retomada
  após reinício**; 403 aciona o fluxo de sessão; nomes de arquivo; modo jogo.
- **Vídeos de sites / YouTube** (24): reconhecimento das redes, seletor de qualidade com e sem FFmpeg,
  argumentos do yt-dlp (limite, cookies, URL por último), leitura do progresso/título/caminho final,
  cookies.txt no formato Netscape, tradução de erros, regras do YouTube bloqueiam estatísticas de anúncio
  mas **não** o player nem o vídeo.

### Com dados reais (internet) — `RB_LIVE=1`

```powershell
$env:RB_LIVE=1; dotnet test tests/RobinBug.Core.Tests --filter Category=Live --logger "console;verbosity=detailed"
```

Resultado em 06/12/2026: **Epic** 12 itens → 1 grátis para ficar (*Strange Antiquities*, antes R$ 46,99,
termina 10/12/2026 13:00); **Steam** 2 itens com 100% de desconto, ambos DLC (excluídos) + 25 F2P;
**GOG** nenhum brinde ativo, 9 grátis permanentes (39 demos excluídas). Listas reais: EasyList (2,0 MB),
EasyPrivacy (1,5 MB), EasyList Portuguese (73 KB) → 111.714 regras de rede, 25.888 cosméticas, montagem
~0,4 s, ~41 µs por requisição. **Fim de semana grátis** não pôde ser verificado com dados reais (sem fonte).

Downloads reais pelo yt-dlp (2026.12.06) + FFmpeg: **YouTube** até 480p (*Me at the zoo*, 465 KB, ~4 s) e
**MP3** (118 KB), **TikTok** melhor qualidade (1,5 MB, título com emoji), **Dailymotion** 480p (8,4 MB) — todos
concluídos sem sobrar `.part`. Sondados sem login: SoundCloud OK; **Instagram e Reddit exigem login**
(o app mostra "O site exige login…" e usa os cookies da sua sessão no Robin Bug); **Vimeo** passou a exigir
login para vídeos públicos.

### YouTube real no navegador — `--yttest`

```powershell
src\RobinBug.Browser\bin\Release\net8.0-windows\RobinBugBrowser.exe --yttest docs\youtube-test
```

Abre o YouTube de verdade em 4 vídeos populares (~25 s cada, amostra a cada 0,5 s) e num vídeo recomendado
clicado (navegação interna), primeiro com o bloqueador **desligado** e depois **ligado**. Resultado em 06/12/2026:

| | Anúncios na resposta do player | Anúncio visível no player | Vídeos que tocaram |
|---|---|---|---|
| Bloqueador desligado | 4 de 4 vídeos + recomendado | sim (anúncio da Canva com "Pular" no 1º vídeo) | 5 de 5 |
| **Bloqueador ligado** | **0** | **0 amostras** | **5 de 5** |

Sem aviso anti-bloqueador. Também baixou um vídeo pela aba, pelo mesmo caminho do botão "Salvar vídeo"
(até 720p, 465 KB). Relatório e telas antes/depois: [docs/youtube-test](docs/youtube-test).

### Bloqueador em WebView2 real — `--bench`

```powershell
src\RobinBug.Browser\bin\Release\net8.0-windows\RobinBugBrowser.exe --bench docs\bench-results.md
```

Páginas locais (`TestPages/`) em `site.localhost`, `ads.localhost` e `tracker.localhost`: banners, anúncio do
próprio domínio, iframe de anúncio, script de anúncio que gasta CPU, pixel e script rastreador, anúncio e
notícia inseridos dinamicamente, iframe legítimo. **Todas as verificações passaram** (anúncios bloqueados e
recolhidos, conteúdo legítimo carregado, pausa por site relida do disco, pop-up com `$popup`, Salvar vídeo).
Resultado completo: [docs/bench-results.md](docs/bench-results.md). Medido (6 cargas por modo, ordem alternada):

| Modo | Carregamento (mediana) | Memória WebView2 (working set) | Memória privada | CPU por carga (mediana) |
|---|---|---|---|---|
| Bloqueador ligado | **151 ms** | 342 MB | 206 MB | 578 ms |
| Bloqueador desligado | 928 ms | 353 MB | 268 MB | 906 ms |

(Os anúncios de teste simulam 300 ms de latência e scripts pesados; em sites reais a diferença varia.)

### Autoteste do app — `--selftest`

```powershell
src\RobinBug.Browser\bin\Release\net8.0-windows\RobinBugBrowser.exe --selftest docs\selftest
```

Abre a janela real com dados isolados: Radar consultou as 3 lojas com sucesso, aba web abre e navega,
bloqueador ativo desde a 1ª navegação, aba em segundo plano inicializa, `window.open` vira aba com o
bloqueador conectado. Telas em [docs/selftest](docs/selftest).

### Não verificado automaticamente
- O balão de notificação do Windows aparecendo na tela e o clique nele (a lógica de "notificar uma vez" é testada).
- Ida/volta da bandeja com o mouse e o menu do ícone.
- Downloads nativos do WebView2 com sites que exigem login.
- Anúncios do YouTube com conta logada/Premium, em lives e no YouTube Music (testado deslogado, região BR).
- Download pelo yt-dlp de Instagram/Facebook/X/Reddit **com login** (precisa de uma conta real).
