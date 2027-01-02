# Prompt: análise do teste real da instalação de driver e da página de teste (2026-12-23)

Copie tudo abaixo da linha para o chat.

---

Você vai analisar um teste real do Automaxion e me ajudar a decidir o que corrigir primeiro. Quero crítica, não
resumo: aponte o que eu não estou vendo, o que está mal medido e onde as conclusões estão fracas.

## Contexto do projeto
Automaxion (repositório Automaxio, C#/.NET 10, branch `impl-look`): diagnóstico e correção assistida de impressoras
no Windows, com uma janela WPF para o cliente e um painel web para o suporte. Regras do projeto: não inventar dado,
"ausência de evidência não é evidência de ausência", a janela nunca afirma o que o Windows desmente, e toda ação
segue pré-condição → confirmação → execução → verificação relendo o estado.

O que foi implementado antes do teste (commits já no GitHub: `a76cf87`, `b619e29`, `6eb1924`, `8a4fb57`):
1. Catálogo de drivers embutido (`drivers.json`), só com a Argox OS-214 plus e dados reais (argox.inf, Argox.cat,
   signatário "Seagull Software, LLC", 2024.3.0.0). Também em `GET /api/catalogo/drivers/{modeloId}`.
2. Causa "ImpressoraNaoInstalada": impressora USB reconhecida pelo driver genérico, sem fila.
3. `InstallDriverAction`: o usuário confirma → aviso de administrador (UAC) → executor separado (`Host.Elevated`)
   pega o pacote numa pasta protegida ao lado dele, confere pasta protegida + assinatura Authenticode do .cat com o
   signatário exato → `pnputil /add-driver argox.inf /install` → a janela relê e só diz "resolvido" se existir fila
   na mesma porta USB com o driver do pacote.
4. Toda correção executada termina oferecendo "Deseja imprimir uma página teste?" na fila certa (inclusive a fila
   que acabou de ser criada), em vez de mandar a pessoa imprimir um documento por conta própria.
5. A página de teste é impressa por `Platform.Windows/WmiPrinterControl.cs:17`, que chama o método WMI
   `Win32_Printer.PrintTestPage`.

## Como o teste foi feito
- Máquina: notebook do trabalho, Windows 11 Pro build 26300. Impressora: Argox OS-214 plus (etiquetas, USB).
- Antes: a Argox foi removida por completo (fila, driver, dispositivo USBPRINT, pacote `oem68.inf`); backup do
  pacote conferido (21 arquivos, ~99 MB, hashes iguais, assinatura válida); Automaxion copiado para
  `C:\Program Files\Automaxion` com o pacote em `drivers\argox-os-214-plus\`.
- Uma tentativa anterior de remover falhou porque o terminal não era de administrador e o Spooler segurava o driver.
  Os scripts passaram a checar administrador e a reiniciar o Spooler depois de apagar a fila. Não deu para reiniciar
  o computador; o Spooler foi reiniciado DEPOIS da remoção (PID 7392 → 20712), conferido.
- Busca automática de drivers do Windows desligada durante o teste (`SearchOrderConfig = 0`); log
  `PrintService/Operational` ligado (estava desligado). Os dois voltaram ao estado original no fim, conferido.
- Monitor só de leitura a cada 2 s (fila, driver, USBPRINT, trabalhos, Spooler, processos do Automaxion/pnputil).
- A janela real foi conduzida por automação de interface (UI Automation), com capturas de tela; eu aprovei o UAC
  e observei a impressora.

## Linha do tempo (fluxo real, protocolo 8BF92CFF)
| Horário | Fonte | Evento |
|---|---|---|
| 13:12:52 | monitor | Argox ligada: USBPRINT OK, sem fila criada (a busca em 0 funcionou) |
| 13:14:08 | janela | escolha mostra "ARGOX OS-214 plus PP (sem fila, porta USB002) — porta USB002 · sem fila instalada" |
| ~13:14:3x | janela | 7 verificações em ~6 s; causa nº 1 "Falta instalar o driver da impressora na porta USB002", confirmação clara |
| 13:14:46.8 | janela | "Sim, pode fazer"; UAC aprovado |
| 13:14:53.8 | monitor | Host.Elevated + pnputil + drvinst rodando |
| 13:14:55 | PrintService 316 | driver "Argox OS-214 plus series PPLA" (Version-3, arquivos Seagull_V3_*) adicionado |
| 13:14:55.8 | monitor | fila criada na USB002 com o driver certo |
| 13:14:57.4 | monitor | dispositivo aparece por instantes como "Dispositivo de impressora genérico" |
| 13:15:06.0 | monitor | dispositivo vira "Argox OS-214 plus series PPLA" |
| 13:15:07.2 | monitor | executor e pnputil terminam (~20 s do clique ao fim) |
| 13:15:1x | janela | "✓ conferido", 7 ok; o Windows tornou a Argox padrão sozinho; cartão do USB bate com o monitor |
| 13:15:17 | janela | "Deseja imprimir uma página teste? Vou mandar para a impressora 'Argox OS-214 plus series PPLA'... vai gastar uma folha" |
| 13:15:33.5 | janela | clique "Imprimir uma página de teste" |
| 13:15:35 | PrintService 800 / 310 | trabalho 2 entrou na fila e foi EXCLUÍDO; sem 801/842/307 |
| 13:15:3x | janela | "A ação não foi concluída: o Windows respondeu com o código 5.." e volta "Faça um teste de impressão agora (imprima um documento qualquer)" |
| — | papel | nenhuma etiqueta saiu |

## Isolando a falha da página de teste
| Horário | Caminho | Windows (PrintService) | Papel |
|---|---|---|---|
| 13:15:35 | Automaxion: WMI `Win32_Printer.PrintTestPage` | 800 → 310 (criado e excluído), código 5 | nada |
| 13:16:29 | `"Teste" \| Out-Printer` (usuário comum) | 800, 801, 842 (0x0), 307 impresso, USB002, 1.032 bytes | só avançou uma etiqueta em branco |
| 13:18:02 | `rundll32 printui.dll,PrintUIEntry /k /n "<fila>"` (usuário comum, saída 0) | 800, 801, 842 (0x0), 307 impresso, 6.279.504 bytes | nada; POWER e READY piscando alternados e rápido (erro) |

- Com a Argox em erro, o Windows mostrava: fila `Normal`, `JobCount 0`, WMI `DetectedErrorState=0`, `WorkOffline=False`,
  dispositivo `OK`. Ou seja: o Windows não enxerga o erro físico; as 7 verificações do Automaxion diriam "ok".
- `Get-PrintConfiguration` da fila: `PaperSize` vazio (a fila não sabe o tamanho da etiqueta).
- Desligar e ligar a Argox tirou o erro (único momento em que o Windows percebeu algo: USBPRINT Unknown → OK).
- O estado das etiquetas, do ribbon e da tampa não foi informado.
- Pelas Propriedades do Windows, segundo minha experiência, a página de teste costuma sair como "página de
  configuração"; isso NÃO foi refeito neste teste.

## Relatório que o Automaxion gerou (caixa de saída, `8bf92cff-...json`, isDemo false)
- `printing.driver.install.argox` → Resolved ("a fila ... foi criada na porta USB002 com o driver ...").
- `printing.testpage.print` → ExecutionFailed ("o Windows respondeu com o código 5..").
- Fechamento: NotResolved / UserAnswer ("a impressão continua sem funcionar"), porque respondi "Ainda não".
- Bate com o que aconteceu, mas não registra que o trabalho foi criado e excluído, nem o que é o código 5.
- O primeiro teste real (12:42) deu o mesmo resultado: instalação Resolved, página de teste código 5.

## Defeitos encontrados no Automaxion
Alta:
1. Página de teste pelo WMI recebe código 5 e o trabalho é descartado (`WmiPrinterControl.cs:17`).
2. O Automaxion não enxerga a impressora em erro físico: as verificações diriam "ok" com a Argox piscando em erro.

Média:
3. Quando a página falha, o fluxo volta a "imprima um documento qualquer", justamente o que eu pedi para acabar
   (`GuidedNotPrintingFlow.cs`, `OfferTestPageAsync`).
4. O relatório não explica o código 5 nem registra que o trabalho foi criado.

Baixa:
5. "código 5.." com ponto duplicado (`Engine/RemediationPipeline.cs:72`).
6. Rótulo da escolha repetido e cortado (`ListedPrinter.cs:20`).
7. "Dispositivos" em vermelho com a frase "Nenhum dos N dispositivo(s) reporta erro" (`PrinterIdentificationCheck.MergeInto`).
8. "Protocolo:" vazio no cartão final, enquanto o cabeçalho mostra 8BF92CFF (`Host.Desktop/Chat/ChatModels.cs:110-119`).
9. "Vai gastar uma folha" numa impressora de etiquetas (`PrintTestPageAction.cs:18`).
Observação: a janela voltou sozinha à tela inicial ~30 s depois do fechamento (não sei se é proposital).

## O que funcionou
- Detecção da impressora sem fila, causa e confirmação claras.
- Instalação pelo executor elevado a partir da pasta protegida: assinatura conferida, pnputil, fila criada em ~20 s,
  sem o Windows Update (que estava desligado), e a verificação relida bateu com o Windows.
- A oferta "Deseja imprimir uma página teste?" apareceu na fila recém-criada (a mudança do commit `8a4fb57` funciona
  no Windows real).

## O que não foi testado
- Aviso "driver não está instalado" nas Propriedades da impressora.
- Qualquer caminho que produza uma etiqueta legível.
- Se o `PaperSize` vazio é mesmo a causa da etiqueta em branco e do erro da impressora.
- O mesmo fluxo com a busca automática de drivers ligada (o padrão do Windows num cliente).
- Se a tela mostra andamento durante os ~20 s da instalação.
- Leitor de tela.

## O que eu quero de você
1. Critique a metodologia: o que foi mal medido, que conclusão está fraca e que evidência falta.
2. A hipótese do tamanho de etiqueta (`PaperSize` vazio) explica tanto a etiqueta em branco quanto o erro da Argox?
   Que teste barato confirmaria ou derrubaria isso antes de mexer no código?
3. Para a página de teste numa impressora de etiquetas, qual o caminho certo: `printui /k` (a página do Windows,
   grande), uma etiqueta própria pequena via `PrintDocument` com o papel padrão da fila, ou outra coisa? Considere
   que o Automaxion atende várias marcas (Argox, Zebra, Elgin, Bematech, térmicas de cupom).
4. Como o Automaxion deve lidar com a impressora em erro físico que o Windows não enxerga, sem inventar diagnóstico?
5. Ordem de correção dos 9 defeitos, com justificativa. Lembre que a regra do projeto é: só mexo no código depois
   de decidir, um commit por unidade lógica, testes rodados de verdade.
