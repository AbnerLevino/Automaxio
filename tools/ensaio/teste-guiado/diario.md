# Diário do teste guiado (roteiro em [`ROTEIRO.md`](ROTEIRO.md))

Máquina: notebook do trabalho, Windows 11 Pro build 26300. Repositório: `dev\Automaxio`, branch `impl-look`.

## Passo 1: ponto de partida (2026-12-23, 13:00, só leitura)

| Item | Esperado | Lido | Ok? |
|---|---|---|---|
| Fila da Argox | nenhuma | só "Microsoft Print to PDF" | ✓ |
| Driver Argox no spooler | nenhum | 0 | ✓ |
| Pacote `argox.inf` no repositório de drivers | nenhum | não listado no `pnputil`; nenhuma pasta `argox*` em `FileRepository` | ✓ |
| Dispositivo USBPRINT da Argox | nenhum | não existe (só a TSC TTP-244CE, fantasma, não tocada) | ✓ |
| Remoção (`Desktop\ensaio\remover-argox.log`, 12:57:12) | tudo removido | driver excluído, pacote "excluído com êxito", `pacotes: False` | ✓ |
| Pacote em `C:\Program Files\Automaxion\drivers\argox-os-214-plus` | 21 arquivos, igual ao backup | 21 arquivos, 99.484.904 bytes, 0 diferenças de nome/hash com `Desktop\ensaio\argox-pacote-backup` | ✓ |
| Assinatura do `Argox.cat` (Program Files) | válida, Seagull | `Valid`, "Seagull Software, LLC" | ✓ |
| `SearchOrderConfig` | 0 | 0 | ✓ |
| Reinício DEPOIS da remoção | sim | **não** (ver abaixo) | ✗ |

**Reinício:** o último boot foi em 2026-12-16 08:43:40. O script de remoção reiniciou o Spooler no passo "2"
(o log mostra "Aguardando que o serviço ... seja iniciado"), mas isso foi ANTES de excluir o driver e o pacote,
não depois. O horário do processo do Spooler não pode ser lido sem administrador, e o log de Sistema
(evento 7036) não trouxe nenhuma linha do Spooler nas últimas 3 horas, então não há prova de reinício depois
da remoção.

**Conclusão do passo 1:** tudo limpo, mas o roteiro manda PARAR e reiniciar o computador antes de seguir.

Observação à parte: a cópia em Program Files foi gravada às 12:24:34. Isso importa no passo 2 (ver se é a versão
nova da página de teste).

**Decisão do autor (13:0x):** não dá para reiniciar o computador. Pelo roteiro ("o computador OU o spooler"), vale
reiniciar só o Spooler: `p1-reiniciar-spooler.ps1` (administrador, saída em `p1-reiniciar-spooler.txt`).
Limitação registrada: se o aviso "driver não está instalado" voltar, não dá para descartar 100% um resto de estado
em outro serviço do Windows (só o reinício completo descartaria).

**Reinício do Spooler (13:02:45, `p1-reiniciar-spooler.txt`):** administrador: True; antes PID 7392, iniciado
12:56:56 (foi o reinício do próprio script de remoção, 16 s ANTES de o pacote ser excluído às 12:57:12, ou seja,
antes da remoção, como suspeitado); `Restart-Service: ok`; depois PID 20712, iniciado 13:02:46. ✓ Reiniciou de
verdade e DEPOIS da remoção.

**Releitura do passo 1 (13:02:57):** só a fila "Microsoft Print to PDF"; 0 drivers Argox; pacote ausente
(nem no `pnputil`, nem pasta); 0 USBPRINT Argox; `SearchOrderConfig` 0; Spooler Running, PID 20712. ✓

**Passo 1: concluído.** Ponto de partida limpo, com o Spooler reiniciado depois da remoção.

## Novo roteiro do autor: "TESTE REAL DO AUTOMAXION" (13:05). ANTES: PARADO

| Checagem | Resultado |
|---|---|
| Argox instalada? (13:05:45) | não: 0 fila, 0 driver, pacote ausente, 0 USBPRINT ✓ |
| `SearchOrderConfig` | 0 ✓ |
| Cópia em Program Files = código atual? | sim: as 4 DLLs (Platform.Windows, Diagnostics.Printing, Host.Desktop, Host.Elevated) têm o mesmo hash do build de 12:24, que inclui o último commit (`8a4fb57`) ✓ |
| Página de teste já usa `PrintDocument`? | **NÃO** ✗ |

**Motivo da parada:** `Platform.Windows/WmiPrinterControl.cs`, linhas 17-18: `PrintTestPageAsync` ainda chama o
método WMI `Win32_Printer.PrintTestPage` (o que devolvia 5 = acesso negado). Não existe `PrintDocument` em nenhum
arquivo nem em nenhum commit de nenhuma branch (`git log --all -S PrintDocument` vazio). A correção nunca foi feita;
nesta sessão só mudaram QUANDO a página é oferecida e o texto da pergunta (`8a4fb57`), não COMO ela é impressa.
Pelo roteiro: não adianta testar a versão antiga. Monitor NÃO foi ligado. Esperando decisão do autor.

## Decisão do autor (13:08): rodar o fluxo real inteiro com a versão atual e MEDIR, antes de corrigir

**Evidência que já existia (relatório do 1º teste real, caixa de saída, `a5b71beb-...json`, 12:42:12, `isDemo: false`):**
- `printing.driver.install.argox` → **Resolved** ("a fila 'Argox OS-214 plus series PPLA' foi criada na porta USB002...").
- `printing.testpage.print` → **ExecutionFailed**: "A ação não foi concluída: o Windows respondeu com o código 5.."
- Fechamento: **NotResolved / UserAnswer** ("a impressão continua sem funcionar"): caiu na pergunta genérica.
- Defeitos menores vistos: ponto duplicado em "código 5.."; um rascunho "Abandoned" (`045e4226-...rascunho.json`)
  criado 8 s DEPOIS do relatório final (12:42:20).

**Preparação da medição (13:10):**
- Monitor só de leitura rodando (`monitor.ps1` → `monitor.log`, só mudanças, a cada 2 s; parar criando `PARAR`).
- Marca do `setupapi.dev.log` no início: 601.424 bytes (`setupapi-inicio.txt`); no fim, ler só o que veio depois.
- Log PrintService/Operational: `p3-ligar-log-impressao.ps1` (administrador). Estado anterior **IsEnabled=False**
  (voltar a False no fim); agora True.

## Execução do fluxo real (janela de `C:\Program Files\Automaxion`, PID 17916, protocolo 8BF92CFF)

| Horário | Fonte | Evento |
|---|---|---|
| 13:12:52 | monitor | Argox ligada pelo autor: `USBPRINT OK, ARGOX OS-214 plus PPLA 203dpi`, sem fila criada (busca em 0 funcionou) |
| 13:13:49 | janela | aberta pelo Explorer; título "Automaxion" (sem demonstração) ✓ |
| 13:14:08 | janela | escolha: "ARGOX OS-214 plus PP (sem fila, porta USB002) — porta USB002 · sem fila instalada" (modelo certo ✓; texto repetido e cortado ✗) |
| 13:14:3x | janela | 7 verificações em ~6 s; causa nº 1 "Falta instalar o driver da impressora na porta USB002 (ARGOX OS-214 plus PP)", confirmação clara ✓; "Dispositivos" em vermelho com "Nenhum dos 3 dispositivo(s) reporta erro" ✗ |
| 13:14:46.8 | janela | clique "Sim, pode fazer"; autor aprovou o UAC |
| 13:14:53.8 | monitor | Host.Elevated + pnputil + drvinst rodando |
| 13:14:55 | PrintService 316 | driver "Argox OS-214 plus series PPLA" (Version-3, arquivos Seagull_V3_*) adicionado |
| 13:14:55.8 | monitor | fila criada: Argox OS-214 plus series PPLA, USB002, driver certo |
| 13:14:57.4 | monitor | dispositivo aparece por instantes como "Dispositivo de impressora genérico" |
| 13:15:03 | PrintService 300 | "A impressora Argox OS-214 plus series PPLA foi criada" |
| 13:15:06.0 | monitor | dispositivo vira "Argox OS-214 plus series PPLA" |
| 13:15:07.2 | monitor | executor e pnputil terminam (~20 s do clique ao fim) |
| 13:15:1x | janela | "antes → depois ✓ conferido", 7 ok; a padrão virou a Argox (o Windows fez sozinho); cartão do USB bate com o monitor ✓ |
| 13:15:17 | janela | oferta "Deseja imprimir uma página teste? Vou mandar para a impressora 'Argox OS-214 plus series PPLA'..." (fila certa ✓; "vai gastar uma folha" numa etiquetadora ✗ detalhe) |
| 13:15:33.5 | janela | clique "Imprimir uma página de teste" |
| 13:15:35 | PrintService 800 | "Trabalho de spool 2" (o trabalho ENTROU na fila) |
| 13:15:35 | PrintService 310 | "documento 2, Documento de Impressão, de abner.levino, foi excluído em Argox..." (sem evento 307 "impresso") |
| 13:15:3x | janela | "A ação não foi concluída: o Windows respondeu com o código 5.." e volta "Faça um teste de impressão agora (imprima um documento qualquer)" ✗ |

**Autor: NÃO saiu etiqueta às 13:15:35.** Código 5 confirmado; o trabalho do WMI foi criado e excluído sem processar.

### Isolando a causa (passo "se a página não sair")

| Horário | Teste | Windows (PrintService) | Papel (autor) |
|---|---|---|---|
| 13:15:35 | Automaxion: WMI `Win32_Printer.PrintTestPage` | 800 (entrou), 310 (excluído). Sem 801/842/307. Ação: código 5 | nada |
| 13:16:29 | `"Teste ..." \| Out-Printer` (usuário comum) | 800, 801, 842 (erro 0x0), **307 impresso**, USB002, 1.032 bytes, 1 pág. | **só avançou uma etiqueta em branco** |
| 13:18:02 | `rundll32 printui.dll,PrintUIEntry /k /n "<fila>"` (usuário comum, saída 0) | 800, 801, 842 (0x0), **307 impresso**, USB002, 6.279.504 bytes, 1 pág. | **nada saiu; POWER e READY piscando alternados e rápido (impressora em erro)** |

O autor relata que a página de teste pelas Propriedades do Windows normalmente sai como "página de configuração".

**Leitura do Windows às 13:19:20, com a impressora piscando em erro:** fila `Normal`, `JobCount 0`; WMI
`PrinterStatus=3 DetectedErrorState=0 ExtendedPrinterStatus=2 WorkOffline=False`; dispositivo `OK`; nenhum
evento de impressão depois das 13:18:03. **O Windows não enxerga o erro da impressora.** `Get-PrintConfiguration`:
`PaperSize` vazio (a fila não sabe o tamanho da etiqueta).

**Conclusões até aqui:**
1. Defeito do Automaxion confirmado: `WmiPrinterControl.PrintTestPageAsync` (WMI) recebe código 5 e o trabalho é
   descartado, enquanto o mesmo pedido pelo `printui` passa no Windows como usuário comum.
2. Achado sério: com a Argox em erro físico, as 7 verificações diriam "ok" (o Windows não recebe o estado dela).
3. Hipótese, NÃO confirmada: mídia/tamanho de papel da fila (vazio) incompatível com a etiqueta → `Out-Printer` em
   branco e página de teste de 6 MB levando a impressora a erro.

**Recuperação:** o autor desligou e ligou a Argox; as luzes voltaram ao normal (monitor: 13:20:32 `Unknown`,
13:20:36 `OK`, a única vez que o Windows percebeu algo). Etiquetas/ribbon/tampa: não informado.

### Fechamento
- 13:20:51: resposta "Ainda não" na pergunta genérica. Cartão final: "Ainda não está resolvido... Considerei a sua
  resposta", com **"Protocolo:" vazio** (o cabeçalho mostra 8BF92CFF).
- 13:20:52: só o rascunho gravado; 13:21:17: relatório final `8bf92cff-...json` (isDemo false, Completed):
  instalação Resolved; página de teste ExecutionFailed "código 5.."; fechamento NotResolved/UserAnswer. Bate com o
  que aconteceu, mas não registra que o trabalho foi criado e excluído.
- ~13:21:2x: a janela voltou sozinha para "Com o que eu posso ajudar?".
- 13:21:39: monitor parado.
- 13:23:22: `p7-encerrar.ps1` (administrador): log Operational `IsEnabled=False` (estado anterior) e
  `SearchOrderConfig=1`; conferido por fora. ✓ Encerrado. A Argox fica instalada (fila, driver e pacote).

### Resumo

| Momento | Esperado | Janela | Windows | Resultado |
|---|---|---|---|---|
| 1. Escolha | Argox com modelo certo | "ARGOX OS-214 plus PP (sem fila, porta USB002)" | USBPRINT OK, sem fila | ✓ (texto repetido e cortado) |
| 2. Causa | "não instalada", texto claro | causa nº 1 clara, confirmação com Seagull 2024.3.0.0 | sem fila, sem driver | ✓ ("Dispositivos" vermelho com "nenhum reporta erro") |
| 3. Instalar | explica, UAC, andamento | explicou; UAC apareceu e foi aprovado; ~20 s | pnputil/drvinst 13:14:53→13:15:07, fila 13:14:55 | ✓ (não medi se a tela mostra andamento durante os 20 s) |
| 4. Resultado | bate com o Windows | "✓ conferido", 7 ok, Argox padrão | fila USB002 + driver certo, padrão | ✓ |
| 5. Página de teste | oferece, fila certa, 1 etiqueta | ofereceu na fila certa; "código 5.." e voltou à pergunta genérica | trabalho 2 criado e excluído (800→310), nada impresso | ✗ |
| 6. Relatório | mesma história | Resolved + ExecutionFailed + NotResolved/UserAnswer | igual | ✓ (incompleto; "Protocolo:" vazio na tela) |

Isolamento da página de teste: `Out-Printer` → Windows "impresso", papel só avançou uma etiqueta em branco;
`printui /k` → Windows "impresso" (6,3 MB), nada saiu e a Argox entrou em erro (POWER/READY piscando), invisível
para o Windows. **Nenhum caminho produziu uma etiqueta legível neste teste.**

Não testado: aviso nas Propriedades da impressora; etiqueta legível por qualquer caminho; mídia/tamanho de etiqueta
da fila (`PaperSize` vazio); o mesmo fluxo com `SearchOrderConfig = 1`; leitor de tela.
