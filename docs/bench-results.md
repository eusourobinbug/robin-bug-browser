# Medição do bloqueador — Robin Bug Browser

Data: 06/12/2026 08:28 · WebView2 Runtime 158.0.4370.61 · 8 núcleos lógicos · Windows 10.0.26300.0

Motor: 111.719 regras de rede, 1.638 exceções, 25.888 cosméticas (14.030 genéricas), 491 ignoradas; montagem em 302 ms.
Listas: EasyList (2.080 KB), EasyPrivacy (1.491 KB), EasyList Portuguese (73 KB) + regras embutidas + regras de teste (bench-rules.txt).

## Verificações com o bloqueador LIGADO

| Verificação | Resultado |
|---|---|
| Imagem legítima do site carrega | OK |
| Script legítimo do site executa | OK |
| Iframe legítimo (player) do mesmo domínio carrega | OK |
| Conteúdo dinâmico legítimo aparece | OK |
| Banner de rede de anúncios bloqueado | OK |
| Script de anúncio bloqueado | OK |
| Script rastreador bloqueado | OK |
| Pixel rastreador bloqueado | OK |
| Anúncio servido pelo próprio domínio bloqueado (regra por caminho) | OK |
| Espaço do banner escondido (filtro cosmético) | OK |
| Anúncio inserido dinamicamente escondido | OK |
| Iframe de anúncio bloqueado e recolhido (sem espaço vazio) | OK |

## Controle: bloqueador DESLIGADO (os anúncios de teste devem carregar)

| Verificação | Resultado |
|---|---|
| Banner de anúncio carrega sem bloqueador | OK |
| Script de anúncio executa sem bloqueador | OK |
| Conteúdo legítimo carrega sem bloqueador | OK |

## Pausa por site

- Preferência salva e relida do disco após reinício: OK
- Com o site pausado, nada é bloqueado (bloqueados = 0) e o anúncio de teste carrega: OK
- Reativado: volta a bloquear (bloqueados = 7): OK

Pop-up de domínio com regra $popup bloqueado: OK · pop-up sem regra $popup liberado: OK

## Salvar vídeo

- Oferecido: `http://site.localhost:63900/media/clip.mp4` 
- Não oferecido: `blob:http://site.localhost:63900/6ef11f01-09ef-4a49-8e16-73fc28d3eeb6` — Stream segmentado da página — sem arquivo direto para salvar
- Oferecido: `http://site.localhost:63900/media/aula.mp4` 
- Resultado: OK (link direto e download autorizado oferecidos; stream blob recusado)

## Desempenho (mesma página, 6 cargas por modo, ordem alternada)

| Modo | Carregamento (ms) | Memória WebView2 — working set (MB) | Memória privada (MB) | CPU dos processos WebView2 por carga (ms) | Requisições bloqueadas | Recursos carregados |
|---|---|---|---|---|---|---|
| Bloqueador ligado | 151 (mediana) · 152 (média) | 342,3 | 206,2 | 578 (mediana) | 7 | 12 |
| Bloqueador desligado | 928 (mediana) · 928 (média) | 353,3 | 267,5 | 906 (mediana) | 0 | 17 |

Carregamento = evento load da página (Navigation Timing). Memória = soma de todos os processos do WebView2 após cada carga (navegador, GPU, rede, renderizador). CPU = tempo de processador somado desses processos durante a carga + 1,5 s de espera para conteúdo dinâmico. Os anúncios de teste simulam latência de 300 ms e scripts que gastam CPU, como redes reais.

Cargas individuais:

- ligado    load=143 ms, ws=344.0 MB, cpu=500 ms, bloqueados=7
- desligado load=925 ms, ws=349.2 MB, cpu=781 ms, bloqueados=0
- desligado load=931 ms, ws=349.4 MB, cpu=1141 ms, bloqueados=0
- ligado    load=151 ms, ws=341.0 MB, cpu=547 ms, bloqueados=7
- ligado    load=158 ms, ws=341.3 MB, cpu=563 ms, bloqueados=7
- desligado load=930 ms, ws=353.0 MB, cpu=703 ms, bloqueados=0
- desligado load=926 ms, ws=354.4 MB, cpu=656 ms, bloqueados=0
- ligado    load=169 ms, ws=343.2 MB, cpu=609 ms, bloqueados=7
- ligado    load=150 ms, ws=343.8 MB, cpu=594 ms, bloqueados=7
- desligado load=923 ms, ws=358.6 MB, cpu=1172 ms, bloqueados=0
- desligado load=932 ms, ws=355.1 MB, cpu=1031 ms, bloqueados=0
- ligado    load=138 ms, ws=340.4 MB, cpu=625 ms, bloqueados=7

**Todas as verificações passaram.**
