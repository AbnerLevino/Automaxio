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
