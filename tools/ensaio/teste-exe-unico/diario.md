# Teste do exe único com o driver embutido (2026-12-30)

Exe: `Desktop\automaxion-teste\Automaxion-2026-12-30.exe` (175 MB; commit `458b3a3`; `-p:AutomaxionAdmin=true`,
`-p:AutomaxionDrivers=C:\Program Files\Automaxion\drivers`). Máquina: notebook do trabalho, Windows 11 Pro build 26300.
Sem `drivers\` ao lado do exe e sem `automaxion.config.json`: como num cliente que recebe só o arquivo.
A janela foi conduzida por automação de interface a partir de um terminal de administrador (a janela do exe é
administrador; de um terminal comum o Windows esconde todos os elementos dela). O autor aprovou o UAC e olhou a impressora.

## Preparação (`1-preparar.ps1` → `1-preparar.txt`, 09:39)
Fila, driver, dispositivo USBPRINT e pacote (`oem68.inf`) da Argox removidos; Spooler reiniciado DEPOIS da remoção
(PID 13240); `SearchOrderConfig` 1 → 0; log PrintService/Operational False → True. Conferência final vazia.

## Linha do tempo (monitor: `monitor-parte1.log` e `monitor.log`; protocolo A2C7F146)
| Horário | Fonte | Evento |
|---|---|---|
| 09:40:25 | monitor | Argox religada: `USBPRINT` OK, sem fila nem driver (o Windows não instalou sozinho) |
| 09:40:47 | monitor | exe aberto pelo autor, UAC aprovado (PID 14604) |
| 09:45:13 | janela | escolha: "ARGOX OS-214 plus PP (sem fila, porta USB002) — porta USB002 · sem fila instalada" (texto repetido, defeito conhecido) |
| 09:45:24 | janela | 6 ok, 1 problema; causa nº 1 "Falta instalar o driver da impressora na porta USB002", Seagull 2024.3.0.0 |
| 09:45:34 | janela | "Sim, pode fazer"; nenhum aviso extra de administrador |
| 09:45:39.7 | monitor | **pasta `Automaxion-driver-2547554d…` criada** e `pnputil` rodando |
| 09:45:43 / 49 | monitor | `drvinst` |
| 09:45:50.4 | monitor | **fila "Argox OS-214 plus series PPLA" na USB002 com o driver certo** |
| 09:45:58.8 | setupapi | `Driver Install - C:\ProgramData\Automaxion-driver-…\argox-os-214-plus\Argox.inf` → SUCCESS |
| 09:46:02.1 | monitor | `pnputil` termina e **a pasta temporária some** |
| 09:46:1x | janela | "Conferi de novo os 7 pontos": 7 ok; "corrigido agora" com "✓ conferido"; cartão "Sua impressora está no Windows"; a Argox virou padrão sozinha (o cartão avisa) |
| 09:47:01 | janela | "Imprimir página de teste" (PrintDocument) |
| 09:47:03→07 | PrintService | 800, 801, 842 (`0x0`), **307 impresso** pela USB002, 1.636 bytes, 1 página. **Sem o código 5 do 23/12** |
| 09:47:0x | Argox | nada saiu; POWER e READY **alternados** (manual p. 53-54: ribbon) |
| ~09:48 | janela | o autor clicou "Sim, saiu certo" (confirmado por ele): fechamento "Resolvido" |
| 09:50:30 | janela | "Concluir atendimento" sem estrelas |
| 09:50:56 | `9-encerrar.ps1` | `SearchOrderConfig` = 1, log = False, nenhuma pasta temporária sobrando |

Configuração da fila criada (PrintTicket/PrintCapabilities, só leitura): papel `USER` 101,6 × 152,4 mm; método de impressão
e sensor de etiqueta em "Utilizar configurações atuais" (o driver não força térmica direta nem transferência: vale o que está
gravado na Argox).

## Resultado
- **Passou:** instalação pelo pacote embutido no exe único, do primeiro clique à fila no Windows (~28 s), pasta temporária
  criada e apagada, conferência relida, cartão, página de teste aceita e impressa pelo Windows.
- **Não saiu etiqueta:** erro físico de ribbon na Argox (luzes alternadas), invisível para o Windows (fila Normal).
- **Relatório: nenhum.** Sem `automaxion.config.json` ao lado do exe (ou `AUTOMAXION_SERVIDOR/CLIENTE/CHAVE`), o destino é
  `InMemoryReportSink` (`AppComposition.cs:48`): o relatório some ao fechar. Com o exe único sozinho, nada fica no cliente.
- O fechamento "Resolvido" veio da resposta do autor, não da realidade do papel.

## Defeitos e lacunas vistas
1. **Exe único não guarda relatório** sem configuração (decidir: caixa de saída sempre, mesmo sem envio? chave no exe?).
2. Rótulo da escolha repetido (`ListedPrinter.cs:20`).
3. "Pode aparecer um aviso do Windows pedindo a aprovação de um administrador" no exe que já é administrador.
4. O comando equivalente da página de teste mostra `Out-Printer`, mas a ação usa `PrintDocument`.
5. Erro físico (ribbon) não detectado: camadas D/C do plano "ark".

## 2º teste real, à tarde (2026-12-30, exe `Automaxion-2026-12-30-tarde.exe`, commit `d4e20e1`; protocolo EC56A895)
Preparo com `1-preparar.ps1` (fila, driver, USBPRINT e `argox.inf` removidos; busca automática de drivers desligada). Argox religada:
`USBPRINT` OK como dispositivo genérico, sem fila nem driver. Janela conduzida por automação de um terminal de administrador; a
resposta "Saiu certinha" e o fim foram do autor, olhando a etiqueta. Monitor: `monitor-tarde.log`.

| Hora | Fonte | O que aconteceu |
|---|---|---|
| 13:37:46 | janela | verificação: 6 ok, 1 problema ("Argox conectada sem driver"), o passo ficou no 4º lugar |
| 13:38:22.8 | janela | "Instalar o driver" |
| 13:38:24.8 | monitor | pasta `Automaxion-driver-25aa7092…` criada (extração em menos de 2,5 s; a tela já mostrava 45%) |
| 13:38:31 a 50 | monitor | `pnputil` + `drvinst`; a tela parada em 45% com o aviso "o Windows não informa quanto falta" |
| 13:38:37.1 | monitor | **fila "Argox OS-214 plus series PPLA" na USB002 com o driver certo** |
| 13:38:40 / 55 | monitor | o dispositivo passa por "Dispositivo de impressora genérico" e vira "Argox OS-214 plus series PPLA" |
| 13:38:57.4 | monitor | `pnputil` termina e **a pasta temporária some** |
| 13:39:33.9 | janela | "Imprimir etiqueta de teste" (o nosso `TestPagePrinter`, como usuário) |
| 13:39:37 a 41 | monitor | trabalho "Automaxion - página de teste" (1 pg) entra e sai da fila |
| 13:40 | autor | **a etiqueta saiu**, com o texto do Automaxion; "Saiu certinha"; tela do fim com os horários vistos |

Diferença para a manhã: desta vez a etiqueta **imprimiu** (de manhã as luzes alternavam: ribbon). Header: "A · Argox" e Fila/Propriedades
ativas com a impressora real (o autor abriu Propriedades pelo cinto). A Argox ficou padrão.

**Conferido na tela (fotos da janela do Automaxion em `fotos-tarde/`, só por PrintWindow):**
- `1` e `2`: progresso parado em **45%** com "O Windows está instalando o driver; ele não informa quanto falta…" aos 4 s e aos 9 s
  do `pnputil` (a extração dos ~95 MB levou menos de 2,5 s, por isso de 0 a 40% não aparece em foto).
- `3`: "Sua impressora está no Windows" (a tela abriu rolada para baixo, com "o que foi lido" aberto à direita: **não explicado**;
  pode ter sido clique; observar no próximo teste).
- `4`: "Como saiu a etiqueta?" com as 3 respostas; o trabalho foi aceito pelo Windows.
- `5`: o fim como no canvas: impressora desenhada "Pronta", "Padrão", driver "Seagull 2024.3.0.0 · assinado", "Instalada hoje às
  13:38", "1 etiqueta · saiu certinha"; "Ver no Windows" com os 6 atalhos ativos; linha do tempo 13:37 → 13:40 ("Em 3 minutos").

**O que saiu no papel:** a etiqueta de teste do Automaxion (`TestPageContent`): "Automaxion - teste de impressão", "Impressora: Argox
OS-214 plus series PPLA" e a data e hora, no canto superior esquerdo. Papel padrão do driver: **104 × 152 mm (4×6), 203 dpi, preto**;
o rolo real não foi medido.

**Relatório:** enquanto a avaliação está aberta só existe o rascunho `%LOCALAPPDATA%\Automaxion\relatorios\ec56a895-….rascunho.json`
(fechamento `Abandoned`, como todo rascunho; ações: `printing.driver.install.argox` Resolved, `printing.testpage.print`
Inconclusive, que é o certo: só a pessoa vê o papel). O definitivo é gravado no "Concluir atendimento".

**Ferramentas do ensaio:** o `winshot.ps1` pegou uma janela pequena do processo (491×32); o `winshot2.ps1` (scratchpad) usa a janela
maior achada pela automação. `Start-Process` falhou nesta sessão (0xffffffff); o monitor rodou como tarefa de fundo.

**Monitor da tarde, na íntegra** (`monitor-tarde.log` fica fora do git pelo `.gitignore`):
```text
13:36:45.049 monitor iniciado
13:36:52.279 [filas] Microsoft Print to PDF|PORTPROMPT:|Microsoft Print To PDF|Normal
13:36:52.556 [drivers-argox] 
13:36:58.551 [usbprint-argox] OK|ARGOX OS-214 plus PPLA  203dpi
13:36:59.129 [trabalhos] 
13:37:09.464 [spooler] PID 4360
13:37:09.896 [processos] Automaxion-2026-12-30-tarde#5216
13:37:09.978 [pasta-temporaria] 
13:38:24.792 [pasta-temporaria] Automaxion-driver-25aa70925b154fa2b919d8182f40235e
13:38:31.650 [processos] Automaxion-2026-12-30-tarde#5216 ;; drvinst#24452 ;; pnputil#11928
13:38:36.018 [processos] Automaxion-2026-12-30-tarde#5216 ;; drvinst#12904 ;; pnputil#11928
13:38:37.095 [filas] Argox OS-214 plus series PPLA|USB002|Argox OS-214 plus series PPLA|Normal ;; Microsoft Print to PDF|PORTPROMPT:|Microsoft Print To PDF|Normal
13:38:37.175 [drivers-argox] Argox OS-214 plus series PPLA
13:38:40.038 [usbprint-argox] OK|Dispositivo de impressora genérico
13:38:50.941 [processos] Automaxion-2026-12-30-tarde#5216 ;; pnputil#11928
13:38:55.612 [usbprint-argox] OK|Argox OS-214 plus series PPLA
13:38:57.397 [processos] Automaxion-2026-12-30-tarde#5216
13:38:57.410 [pasta-temporaria] 
13:39:37.468 [trabalhos] Argox OS-214 plus series PPLA#2|Automaxion - página de teste|Spooling|1pg
13:39:41.359 [trabalhos] 
```

