# Formato do relatório

JSON em camelCase, enums como texto, versão do esquema em `schemaVersion` (atual: **1.4**). A versão muda quando o formato muda de forma incompatível; a 1.1 acrescentou `actions` (correções tentadas, com status, confirmação e verificação posterior) e a 1.2 acrescentou `closing` (como o fluxo guiado terminou e em que se baseia: resposta do usuário ou leitura objetiva) e a 1.3 acrescentou `feedback` (nota de 1 a 5 e comentário do usuário ao encerrar). A 1.4 acrescentou `reportId`, `origin`, `timeline` e o resultado `Abandoned`. Relatórios anteriores continuam válidos: o campo novo vem vazio.

## Campos

| Campo | Descrição |
|---|---|
| `schemaVersion` | Versão do formato |
| `diagnosticId` | Ex.: `printing.device-recognition` |
| `executionStatus` | A execução conseguiu rodar? |
| `overallStatus` | O que as evidências concluem? |
| `startedAtUtc`, `completedAtUtc` | ISO 8601 |
| `summary` | Resumo em linguagem natural |
| `findings` | Problemas encontrados (`id`, `title`, `description`, `severity`, `confidence`, `evidenceIds`) |
| `evidence` | Fatos observados (`id`, `source`, `description`) |
| `sources` | Fontes consultadas e o resultado de cada uma |
| `limitations` | O que não foi verificado ou não pode ser afirmado |
| `recommendations` | Próximos passos sugeridos (só texto; nada é executado) |
| `errorMessage` | Detalhe técnico quando `executionStatus` ≠ `Completed` |
| `actions` | Correções tentadas (1.1): `actionId`, `status`, `confirmed`, `summary`, `preconditionDetail`, `executionDetail`, `verificationDetail` e, opcional, `executionOutput` (evidência bruta da execução, até 4 mil caracteres: código e saída do `pnputil`, se o driver ficou no spooler, motivo de um 3010 lido do `setupapi.dev.log`; só informa, nunca decide o `status`. Acrescentado na 1.4 sem mudar a versão: quem não conhece o campo o ignora) |
| `closing` | Como o fluxo guiado terminou: `result` (`Resolved`, `NotResolved`, `Inconclusive`, `Cancelled`, `Abandoned`) e `basis` (1.2) |
| `feedback` | Nota e comentário do usuário (1.3) |
| `reportId` | GUID do atendimento, criado na máquina; quem recebe usa para não contar o mesmo relatório duas vezes (1.4) |
| `origin` | `clientCode`, `machineName`, `appVersion`, `isDemo`: preenchido pelo programa instalado, não pelo diagnóstico (1.4) |
| `timeline` | O atendimento na ordem: `atUtc`, `kind`, `text` (legível) e `data` (pares chave/valor para programas). Inclui cada pergunta ao usuário seguida da resposta (1.4) |

## `timeline`: tipos

`Narration`, `TechnicalNote` (só para o suporte), `StepStarted`, `StepFinished` (`data.step`, `data.verdict`), `PrintersFound`, `PrinterStateChanged` (`data.printer`, `data.state`), `DriverFound` (um por impressora física: `data.printer`, `data.driver`, `data.version`, `data.manufacturer`; a versão é a do pacote do driver, de `MSFT_PrinterDriver`), `Question` (`data.type`: `confirm`, `choose`, `physical`, `resolved`), `Answer` (`data.answer`), `CauseFound` (`data.code`, `data.printer`, `data.action`), `NoCauseFound`, `Action` (`data.action`, `data.status`, `data.confirmed`), `Closing` (`data.result`, `data.basis`), `Feedback` (`data.rating`), `Interrupted`.

## Atendimento abandonado

Se uma pergunta da janela fica 15 minutos sem resposta, o atendimento é encerrado com `closing.result` = `Abandoned`, `executionStatus` = `Cancelled`, a linha do tempo até ali (terminando em `Interrupted`) e as evidências já coletadas. Nada mais é alterado no computador.

## `executionStatus`

`Completed`, `Failed`, `PermissionDenied`, `TimedOut`, `Cancelled`.

## `overallStatus`

| Valor | Significado |
|---|---|
| `ProblemConfirmed` | Evidência direta de problema (ex.: o Windows reporta código de erro) |
| `ProblemProbable` | Indícios, sem prova direta |
| `NoProblemDetected` | As verificações feitas não encontraram problema. **Não prova que ele não existe.** |
| `Inconclusive` | Evidência insuficiente para concluir |
| `NotEvaluated` | A execução falhou; nada foi concluído |

## `confidence` (sem porcentagem)

- `Confirmed`: provado por evidência direta.
- `Probable`: sugerido por evidência indireta.

Não existe pontuação numérica: um número só seria honesto com uma base estatística que não temos.

## Regras do diagnóstico `printing.device-recognition`

| Situação observada | `overallStatus` |
|---|---|
| Algum dispositivo (qualquer tipo) com `ConfigManagerErrorCode` ≠ 0 | `ProblemConfirmed` (`Confirmed`, severidade High) |
| Dispositivo **USB** sem erro e **nenhuma fila física/de rede** instalada (fila consultada com sucesso) | `ProblemProbable` (`Probable`, Medium) |
| Dispositivo **USB** sem erro e fila física presente, ou fila não verificável | `NoProblemDetected` |
| Só itens virtuais/de sistema, filas de rede sem dispositivo, ou nenhum dispositivo | `Inconclusive` ("nenhuma impressora física detectada") |
| Fonte de dispositivos indisponível / sem permissão | `Inconclusive`, com a fonte registrada em `sources` |
| Exceção durante a coleta | `executionStatus` `Failed`/`PermissionDenied`, `overallStatus` `NotEvaluated` |

### Virtual x física

Todas as filas e dispositivos são **listados** em `evidence`, rotulados. Itens virtuais não são removidos: informam o que o Windows tem, mas **não contam como prova de impressora real**.

- **Fila virtual:** a *porta* é `PORTPROMPT:`, `FILE:`, `NUL:`, `SHRFAX:` ou `XPSPort:` (a porta é usada porque o nome muda com o idioma do Windows). Porta desconhecida **não** é presumida virtual.
- **Dispositivo USB:** o `DeviceID` começa com `USB\` ou `USBPRINT\`.
- Uma fila de rede (porta `IP_...`) sozinha **não** gera `NoProblemDetected`: a conectividade de rede não é verificada.

Códigos de erro com descrição própria: 10, 22, 24, 28, 43, 45; os demais recebem uma mensagem genérica com o número.

## Privacidade

O relatório não inclui nomes de documentos da fila, conteúdo de arquivos, credenciais nem dados pessoais. Inclui nome e identificador do dispositivo (que podem conter número de série USB).
