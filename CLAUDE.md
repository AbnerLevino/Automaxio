# Automaxion (AutomationPlatform)

Motor de diagnóstico e correção assistida de impressoras no Windows, mais um **painel web do suporte** que recebe o laudo de cada atendimento. Projeto pessoal do autor (aprendiz no suporte da Data System) para apresentar à empresa no fim do ano.

## Como trabalhar aqui
- Responder em **português do Brasil**, com explicações ricas e desenvolvidas (o autor não gosta de respostas curtas demais).
- O autor sabe **Java/POO** e está aprendendo C#: explicar comparando com Java/Spring. Modo professor: se pedir um conceito, ensinar primeiro e esperar "continue".
- **Um commit por unidade lógica**, terminando com a linha de coautoria. **Push só quando o autor pedir.**
- Dependência nova só com autorização. Não declarar teste aprovado sem rodar.
- Ausência de evidência não é evidência de ausência; nada de porcentagem inventada; o painel nunca mostra o que a automação não coletou.

## Estrutura
| Projeto | Papel |
|---|---|
| `Contracts` (net10.0) | `DiagnosticReport` (schema **1.4**: `reportId`, `origin`, `timeline`), eventos `GuidedEvent`, interfaces |
| `Engine` | Registro/execução de diagnósticos, `RemediationPipeline` (reconfere a condição se a confirmação demorar ≥ 1 min) |
| `Diagnostics.Printing` | Regras sem Windows: 7 verificações (spooler, estado, fila, dispositivo, padrão, porta, **driver**), `GuidedNotPrintingFlow`, `GuidedTimeline` **`Sharing/`** (compartilhamento de impressora): catálogo `knowledge.json` (comandos, descrição, risco, erros), `RulesTablePolicy`, `ConnectionLoop`, executor de passos com diário, fluxos `GuidedShareServerFlow`/`GuidedConnectFlow`/`GuidedRestoreFlow` |
| `Platform.Windows` | WMI (só leitura). Versão do driver vem de `MSFT_PrinterDriver` (root/StandardCimv2) **`Sharing/`**: registro, conta Convidado e contas locais, Gerenciador de Credenciais, `NetShareEnum`/`AddPrinterConnection`, WMI (lado servidor **verificado no ensaio de 2026-12-18**; cliente não); `InProcessElevatedExecutor` (quando o exe já é administrador) |
| `Host.Desktop` (WPF) | Janela do cliente. Envio ao painel via caixa de saída (`%LOCALAPPDATA%\Automaxion\caixa-de-saida`), X esconde com ícone na bandeja, instância única, abandono após 15 min sem resposta Cartões novos: Compartilhar impressora, Conectar a uma impressora compartilhada e Restaurar proteções; "Ver mais" em cada comando; `--demo compartilhar-<conecta|rodada2|pacote|falha>` |
| `Host.Elevated` | Executor com UAC, lista fixa de ações |
| `Server.Api` (ASP.NET Core, Controllers) | API do painel, SQLite/EF Core (migrations em `Data/Migrations`), catálogo dos 36 modelos homologados em `Catalog/printers.json`, SignalR `/hubs/chamados`. **`Analysis/`**: `JourneyAnalyzer` (passos e perguntas), `OverviewAnalyzer`, `ResolutionAnalyzer`, `AttentionRules`, `CauseNames`; rotas `GET /api/analise/{visao-geral,jornada,resolucao}` (leem os relatórios guardados, sem tabela nova) |
| `web/painel` | React + TypeScript + Mantine. **Quatro seções de análise**: Visão geral, Jornada, Resolução, Atendimentos (+ ficha). Período e Real/Demonstração na URL (`de`, `ate`, `demo`). Tipos gerados da API (`npm run api:tipos`). Fundo de aurora em `components/Aurora` |
| `Tools.DemoSeeder` | Enche o painel com atendimentos de demonstração (fluxo real sobre o `DemoPrintingProvider`, perfis de resposta incluindo desistências em pontos diferentes, 14 dias, semente fixa = sem duplicar) |
| `Tests`, `Server.Tests`, `web/painel` (Vitest+MSW) | 743 + 135 + 64 testes (2026-12-18; `Tests` e `Server.Tests` rodados no Windows, todos aprovados) |

## Comandos
```powershell
dotnet build; dotnet test
dotnet run --project Server.Api                      # API + painel compilado em http://localhost:5180
cd web/painel; npm run dev                           # painel em desenvolvimento (http://localhost:5173)
npm run build                                        # gera Server.Api/wwwroot
npm test
dotnet tool run dotnet-ef migrations add <Nome> --project Server.Api --output-dir Data/Migrations
dotnet run --project Host.Desktop -- --demo pausada  # janela com dados falsos
dotnet run --project Tools.DemoSeeder                # dados de demonstração no painel (--simular, --dias, --semente)
```
Envio da janela: `Host.Desktop/automaxion.config.example.json` (copiar para `automaxion.config.json`) ou variáveis `AUTOMAXION_SERVIDOR/CLIENTE/CHAVE`. Chaves de desenvolvimento em `Server.Api/appsettings.Development.json`.

## Documentos
- Desenho do painel de chamados (fila do suporte, 2026-11-23): `docs/superpowers/specs/2026-11-23-painel-de-chamados-design.md`
- **Desenho vigente do painel (análise da automação, 2026-12-15):** `docs/superpowers/specs/2026-12-15-painel-de-analise-design.md`. O painel deixou de ser fila de suporte: registra o que a automação fez e **para onde o atendimento foi** (destino). `docs/ROADMAP.md` está defasado; este arquivo é a fonte.
- Compartilhamento de impressora: desenho `docs/superpowers/specs/2026-12-18-compartilhamento-de-impressora-design.md` · catálogo de comandos e erros (gerado) `docs/CATALOGO-COMPARTILHAMENTO.md` · vídeo e post `docs/DEMO-E-POST.md`
- Formato do relatório: `docs/DIAGNOSTIC-REPORT.md` · Segurança: `docs/SECURITY.md`

## Estado (2026-11-23)
Fases **P1 a P6 e a fase 7 feitas** (datas pelo atendimento, `Tools.DemoSeeder`, conferência visual, README) e enviadas ao GitHub.

**Painel de análise, fase 1 feita (2026-12-15)**, ainda **sem push**. Destino derivado só do `AutomationResult` (Abandonado e Falhou separados de "Encaminhado"); a seção de trabalho do suporte e o campo do técnico saíram da tela, mas `SupportStatus`, `SupportEvent`, as rotas `assumir/anotar/encerrar/reabrir` e `TicketWorkflow` **continuam no servidor** para um painel de suporte futuro. `GET /api/chamados/resumo` ficou sem uso na tela (pode sair). Medianas só com 5 ou mais amostras (`JourneyAnalyzer.MinSample`). `Boas-vindas e escolha da ajuda` e os sinais de inatividade aparecem como "ainda não coletado".
**Fase 2 pendente (mesmo desenho, seção 7):** atualizar `docs/SECURITY.md` primeiro; relatório **1.5** com eventos de comportamento (janela escondida/retomada, estado ao expirar aberta×escondida, tempo por tela, cartão escolhido); "visita sem atendimento" (abriu e fechou sem iniciar) com rota própria de ingestão; o painel já tem os lugares reservados.
Dev: a porta 5180 pode estar ocupada; subir com `Painel__HttpPort=5181` e `Painel__HttpsPort=7181` (variáveis de ambiente, sem mexer em arquivo). `npm run api:tipos` usa a 5180: com outra porta, rodar `npx openapi-typescript http://localhost:5181/openapi/v1.json -o src/api/schema.ts`. Servidor rodando trava as DLLs: parar antes de `dotnet build/test`.

Janela redesenhada em 2026-11-24 (tema em `Host.Desktop/Theme.xaml`, modo escuro com aurora; telas boas-vindas → "Com o que eu posso ajudar?" → conversa; design em `docs/superpowers/specs/2026-11-24-boas-vindas-e-escolha-design.md`). As opções da tela de escolha ficam em `HelpOptions` no `MainWindow.xaml.cs`.

## Rodada de 2026-12-18 (melhorias na janela e no painel) e próximo plano
Feito e testado (commits `d85b9d2` a `HEAD`, sem push):
- **Janela:** aviso na boas-vindas quando `DesktopConfig.Problem` existe; protocolo (8 primeiros caracteres do `reportId`) e botão "Copiar resumo" no fechamento que vai ao suporte (`ReportToChat.SupportNote`, sem nome de máquina); avisos da confirmação em linhas próprias; foco no primeiro botão e `LiveSetting` no log (**não testado com leitor de tela real**).
- **Servidor:** reincidência por busca binária (`TicketQueries.ToItemsAsync`; era O(n²): 4 mil atendimentos, Visão geral 1,6 s → 0,25 s) e cada JSON lido uma vez em `InputsAsync`; `CauseStat.WithoutCorrection`; `Overview.Previous` (período anterior de mesmo tamanho, `PeriodMath`); `GET /api/chamados/exportar` (CSV `;` com BOM, sem texto livre, apóstrofo contra injeção de fórmula, até 5 mil linhas).
- **Painel:** avisos de chegada em rajada com debounce de 1,5 s (`createBatcher`); Resolução com coluna "Sem correção tentada" e bloco "O que automatizar a seguir"; Visão geral compara com o período anterior (só contagens); link "Exportar CSV".
- Vídeo e post: `docs/DEMO-E-POST.md` (rascunho; confirmar com a Data System antes de divulgar; dúvida aberta sobre "a etiqueta" do vídeo).

**Achado:** das causas, só *spooler parado* e *fila pausada* têm ação implementada. `SetPrinterOnline`, `CancelStuckJobs` e `SetDefaultPrinter` são só ids em `ScenarioModel.cs`; essas causas caem em `HandOffToSupport`. O `DriverCheck` coleta o driver, mas o `CauseAnalyzer` nunca gera causa de driver.

**Plano das automações que faltam (uma por vez; cada uma: brainstorming → ação com pré-condição e verificação → testes → cenário de demonstração → conferir o painel):**
1. `SetPrinterOnline` (fila offline). 2. `SetDefaultPrinter` (sem padrão/padrão virtual). 3. `CancelStuckJobs` (aviso de perda de dados, N3). 4. Causa de driver no `CauseAnalyzer`. 5. "Instalar drivers" (cartão "Em breve"). O autor quer **escrever pelo menos uma delas** (sugestão: `SetPrinterOnline`, a mais parecida com `ResumePrinterAction`), com o Claude ensinando e revisando.
Fica para depois: login no painel, SQL Server, exe único/assinatura, relatório 1.5, retenção de comentários, remover código de suporte sem uso.

## Quadro de verificação do "Impressora não imprime" (2026-12-22)
**Feito, sem push.** A janela deste fluxo deixou de ser chat: é um quadro de duas colunas (esquerda: as 7 verificações com "Ver mais" estilo terminal; direita: as causas em ordem, com as perguntas como botões **dentro** dos cartões). A conversa só aparece na escolha da ajuda e, no fim, embaixo do quadro (conclusão, avaliação). Fundo cinza-claro (`Brush.BoardCanvas`) com cartões brancos, sem a aurora; a aurora continua nas outras telas.
- **Eventos novos (`Contracts/GuidedFlow.cs`):** `CausesRanked` (todas as causas da rodada, com `CauseTreatment` Fix/Person/Support, `StepKey` e `IsActive`; emitido após cada rodada, vazio = nada sobrou), `ActionApplied` (a correção rodou; antes da conferência), `StepFinished.Detail` (`StepDetail`: comando equivalente + valor lido, tabela fixa em `PrintingSteps`) e `StepStarted.Total` ("3 de 7"). Relatório continua **1.4**; a linha do tempo ignora os eventos novos.
- **`GuidedBoard`** (C# puro) guarda causas, rodadas, contagens e marca "corrigido agora" (o programa agiu naquela verificação) × "resolvido agora" (sumiu sem ação dele); `StepFor(record)` liga a ação à verificação para o "antes → depois". `EquivalentCommands` (Diagnostics.Printing) dá o comando equivalente de cada correção (só para ler; nunca executado).
- **Tela:** `VerificationView` + `TerminalBlock` (Rendering), estilos no `Theme.xaml`. `WpfGuidedScreen` só usa o quadro quando recebe um `VerificationFrame` (`HelpOption` com `verification: true`); sem ele, tudo segue como chat (o compartilhamento não mudou). Em janela < 900 px as colunas ficam empilhadas.
- **Decisões:** a oferta da página de teste e o "saiu certo?" vêm em sequência no cartão "Voltou a imprimir?" (o fluxo pergunta nessa ordem), e a escolha das impressoras é um cartão próprio na direita. "Não deu para ver" nunca vira ok (o quadro diz "Isso não quer dizer que está ok").
- **Falta:** o compartilhamento no mesmo padrão (hoje continua em chat); verificação com leitor de tela real; conferido só com `--demo` (pausada, papel-atolado, varias, tudo-ok, sem-acesso, compartilhar-conecta), não com Windows de verdade. 722 + 135 testes.

## Identificação do modelo da impressora USB (2026-12-22)
**Feito, sem push; 862 + 135 testes passando no Windows.** Só leitura. Tudo em `Diagnostics.Printing/Identification/` (regra sem Windows) + `Platform.Windows/WindowsPrinterConnectionProvider` (lê).
- **Ordem de confiança** (`UsbPrinterIdentifier`): 1) ID de hardware `USBPRINT\...` (o Windows monta do ID IEEE 1284 que a impressora envia; vem **cortado em 20 caracteres** + 4 dígitos de verificação, e fabricante e modelo colados, então o texto não é separado); 2) VID/PID na `UsbIdentityTable` (`usb-ids.json`, **vazia**: só entra linha vista em máquina real, com `evidence`); 3) o **nome do driver** da fila (desvio consciente do pedido "nome da fila": o nome da fila é livre e viraria palpite; driver genérico/Microsoft/Universal não conta). Nada bateu: "não consegui identificar o modelo pelo USB".
- **Ligação fila → dispositivo:** pela **porta** (`USB002`) que o Windows grava em `Enum\USBPRINT\...\Device Parameters\PortName`, só entre dispositivos **presentes**. Sem dispositivo = `NotLinked`; desconectado = `Disconnected`; dois presentes = `Ambiguous`; porta COM = `SerialBridge` (VID/PID é do chip). Nenhum desses vira modelo.
- **Verificação "Dispositivos de impressão"** (`PrinterIdentificationCheck.MergeInto`, chamado em `PrintingSnapshotCollector.DeviceStep`): uma etapa só ("4 de 7"); a evidência traz uma linha por impressora; USB da classe 07 conectado **com erro** (ex.: 28, sem driver) entra nos fatos e o `CauseAnalyzer` cria a causa `DeviceError` de sempre; **fila diferente do USB** é achado `Medium` (aviso), não problema. Leitura que falha aparece, não some. Não instala nada.
- **Cartão à vista no quadro (2026-12-22):** o evento `ConnectionChecked` leva um `ConnectionCard` (modelo em destaque, de onde veio, cuidado a ter; tom Confirmed/Warning/Unknown); `GuidedBoard.Connections` o guarda e `VerificationView.AddConnections` o desenha no topo da coluna da direita, antes das causas e também quando não há causa. Não fica só no "Ver mais". Conferido só por testes: **a tela real ainda precisa ser olhada**.
- **Escolha ANTES das verificações (2026-12-22):** `GuidedNotPrintingFlow.RunCoreAsync` agora lê só a lista (`NotPrintingScenario.ListPrintersAsync` → `ListedPrinter`: nome, porta, modelo USB), mostra o cartão do modelo, pergunta "Quais impressoras?" (cada opção com a porta e o modelo; virtuais por último, com "(virtual)") e só então roda as 7 verificações com o alvo escolhido (as leituras continuam em todas as filas). Cancelar na escolha = relatório `Completed` com `Closing = Cancelled` e nenhuma verificação (`CancelledBeforeChecks`). O fato `connection-check` não se repete (a coleta lembra o que já disse). O rótulo da opção (com a porta) é o que vai para a resposta na linha do tempo. Ainda **não** esconde as virtuais atrás de "mostrar virtuais" (era parte da fatia 4 do desenho).
- **Relatório continua 1.4:** cada impressora vira `TechnicalNote` com `Data` `type = connection-check` (evento `ConnectionChecked`). **Painel e servidor NÃO mudaram**; a ligação ao catálogo `printers.json` é do servidor (reclassifica pelo nome do driver/fila) e **não foi feita**: depende de decidir se o painel passa a usar o texto identificado. Hoje só a tabela VID/PID traz `CatalogId`.
- **Coleta:** `tools/ensaio/coletar-impressoras.ps1 -Saida x.json` (filas, drivers, USBPRINT presentes ou não, USB presentes com erro, seriais USB). Rodar nos atendimentos para montar a tabela.
- **Demonstração:** `--demo usb-identificada|usb-nao-identificada|usb-fila-diferente|usb-sem-driver|usb-serial` (os outros cenários também mostram o modelo falso "HP LaserJet Pro M404").
- **Verificado em máquina real (2026-12-22, só leitura, pelo `Host.Cli`):** Argox OS-214 **conectada** (USB002, VID_1664/PID_019A) identificada pelo ID da impressora (`ARGOX OS-214 plus PP`, cortado em 20); Argox **ausente** (código 45) = `Disconnected`; conversor Prolific com erro 10 ignorado por não ser classe impressora.
- **NÃO verificado:** o caso **sem driver** (código 28) e **fila diferente do USB** só com dados falsos; o truncamento foi visto em duas impressoras (Argox e TSC), ambas pelo ID `USBPRINT`; o modelo completo está no id da instância (`ARGOX_OS-214_PLUS_PPLA_203DPI`) e **não é lido** (ideia: extrair só o trecho do meio). A tela do quadro com o cartão ainda não foi conferida por uma pessoa.

## Compartilhamento de impressora (2026-12-18)
**Fases 0 a 5 dos anexos feitas. O lado servidor rodou numa máquina real em 2026-12-18 (ensaio, sessão 1, abaixo); o lado cliente ainda não.** Especificação: anexos A e B (`docs/superpowers/specs/2026-12-18-compartilhamento-anexo-*.md`); catálogo **gerado** `docs/CATALOGO-COMPARTILHAMENTO.md` (regerar: `AUTOMAXION_UPDATE_DOCS=1 dotnet test Tests --filter CatalogDocTests`); segurança no `docs/SECURITY.md`; roteiro do ensaio `docs/ENSAIO-COMPARTILHAMENTO.md` + `tools/ensaio/coletar-estado.ps1`.
- **Catálogo v3** (`knowledge.json`): modo, effect, direção segura, requires, confiança; erros por lado; grupos G1–G4 (servidor) e K0–K4 (cliente).
- **Servidor** (`SharingServerFlow.cs`): domínio → impressora → compartilhar → modo (sem senha / conta) → uma confirmação → grupos (um reinício) → verificação → teste → código `AMX1:` + senha à parte → reaplicar.
- **Cliente** (`SharingClientFlow.cs`): código ou endereço → sondagem → K0 (rede) → tentativa (90 s) → `ErrorClassifier` + `RulesTablePolicy` + `ConnectionLoop`; erro do servidor só orienta.
- **Histórico** (`SharingHistoryFlow.cs`): `%ProgramData%\Automaxion`, desfazer uma linha ou tudo, nunca reduzindo proteção.
- **Demonstração:** `--demo compartilhar-conecta|rodada2|pacote|falha|servidor-modo-conta|cliente-24h2-convidado|erro-lado-servidor|445-fechada|dominio|named-pipe-sem-servidor-preparado`.
- **Decisões do autor:** 0x11B só no servidor; 0x5 sem senha vai ao servidor e, se voltar, K4; 0x5 modo conta é do servidor; ordem G1→G4 por dependência; a rede é ligada nas duas máquinas.
- **Inteligência (fase avançada, adiada):** cada tentativa grava o contexto; o ponto de troca é `INextStepPolicy`. Falta um jeito de os relatórios chegarem ao painel.
- **No Fedora:** a solução compila com `-p:EnableWindowsTargeting=true`, mas `Tests` e a janela só rodam no Windows.
- **Próximos:** (1) terminar o ensaio (ver abaixo); (2) corrigir o catálogo e o código com os achados; (3) "Instalar drivers"; (4) assinatura do exe.

### Ensaio real, 1ª sessão (2026-12-18, Windows 11 Pro build 26300, uma máquina só, fora de domínio)
Primeira vez que o código Windows do compartilhamento rodou em máquina real. Detalhes e tabela no `docs/ENSAIO-COMPARTILHAMENTO.md` (seção "Resultados"). Fotos do estado em `Desktop\ensaio\DESKTOP-GDD7KBG-{antes,depois-sem-senha}` (só na máquina, fora do git).
- **`dotnet test` no Windows:** 743/743 (`Tests`) e 135/135 (`Server.Tests`). Três testes do `KnowledgeTableV3Tests` falhavam só no Windows porque o `core.autocrlf` entrega o `knowledge.json` com CRLF; corrigido no teste (`ReplaceLineEndings`).
- **Servidor, modo sem senha (cenário 1): PASSOU.** Compartilhou a fila, ligou descoberta de rede e compartilhamento de arquivos e impressoras nos três perfis, Convidado, `forceguest=1`, chaves RPC; saiu o código `AMX1:` com o IP certo (só a placa ativa). O estado medido por fora bate com o que o programa disse.
- **Diário: PASSOU no que deu para ver.** Só grava o que de fato mudou (a 2ª rodada não regravou firewall, serviços nem impressora; a assinatura SMB já era 0 e não gerou entrada) e guarda o valor anterior certo (serviços `3`, `forceguest 0`, Convidado `0`, chave RPC "não existia").
- **Servidor, modo conta (cenário 5): INCOMPLETO.** A conta `automaxion-print` foi criada, mas a janela foi fechada (pelo Claude, para abrir outra) antes da verificação e do cartão com a senha. Refazer do zero.
- **Achado 1, impressoras virtuais:** o Windows recusa compartilhar Microsoft Print to PDF e XPS Document Writer com **erro 3022 (`0xBCE`, ERROR_PRINTER_NOT_SHAREABLE)**, mesmo como administrador. O `Win32_Printer.Put()` (`WindowsSharingParts.cs`) esconde esse código e a janela mostra "Falha genérica" (WMI `0x80041001`). `Set-Printer`/`MSFT_Printer` e o `SetPrinter` do winspool devolvem o código real. **A fazer:** trocar o `Put()` por `MSFT_Printer` ou winspool, pôr `0xBCE` no `knowledge.json` (regenerar o catálogo) e avisar/filtrar na lista do servidor.
- **Achado 2, instância única:** não dá para ter duas janelas (uma para cada modo); abrir de novo só traz a atual para frente.
- **Fila de teste:** como a máquina só tem filas virtuais, foi criada "Automaxion Teste" (driver embutido *Generic / Text Only*, porta `nul:`). Remover no fim do ensaio (`Remove-Printer "Automaxion Teste"`).
- **Restauração (cenário 10, lado servidor): desfez 12/12 sem falha**, rodando o mesmo `SharingRestorer.RestoreAsync` do Histórico por um executável descartável (a sessão não tinha controle da janela). Registro, contas e `secedit` ficaram **idênticos** ao `antes`; fila descompartilhada.
- **Achado 3, firewall restaurado sem fidelidade:** antes do ensaio o perfil **Público** tinha o compartilhamento de arquivos e impressoras ligado (18 regras do grupo `@FirewallAPI.dll,-28502`), mas o diário gravou o grupo como `Previous: 0` (provável causa: o perfil só conta como ligado se **todas** as regras do grupo estiverem, e a do "Trabalhador do Serviço de Spooler" estava desligada). Ao desfazer, o Público ficou fechado: mais protegido que antes (a regra "nunca reduzir" valeu), mas diferente. Além disso, ligar o grupo fez o Windows **separar** regras de vários perfis em cópias por perfil. **A fazer:** gravar e restaurar o firewall **por regra**, não por grupo. O autor decidiu deixar o Público fechado nesta máquina.
- **Achado 4, sobras pequenas:** o `upnphost` voltou a Manual mas continua rodando (antes estava parado; restaurar o estado, não só o tipo de início); o `print$` criado pelo Windows ao compartilhar a primeira fila continua (inofensivo).
- Máquina **restaurada**; continua a fila de teste "Automaxion Teste" (remover no fim do ensaio). Fotos `antes`, `depois-sem-senha` e `restaurado` em `Desktop\ensaio`.
- **Falta:** corrigir os achados 1, 3 e 4; modo conta do zero; cenários do cliente (2 a 9, precisam de outro PC); botão manual (seção 3); perguntas da seção 5.

## Distribuição em exe único (brainstorm aberto, 2026-12-09)
O gestor (Caio) quer a janela como **um arquivo só, sem instalar**, colocado nos PCs dos clientes pelo time de equipamentos do suporte; na prática o projeto pode virar **processo oficial da Data System**. O canal de acesso (AnyDesk etc.) é só a porta de entrada: o desenho **não pode depender dele**. Nada foi implementado; falta aprovar o desenho.

Medido: `dotnet publish Host.Desktop -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true` gera **1 exe de ~72 MB** (sem compressão/nativos embutidos: 165 MB e 5 DLLs soltas). WPF não aceita trimming nem AOT, então esse é o piso. Confirmado em 2026-12-18 que esse exe abre a janela (~76 MB). O single-file **engole o `Host.Elevated.exe`** (o `Program.cs` dele tem 2 linhas; a lógica está em `Platform.Windows`), então a ideia é um modo `--elevado` do mesmo exe, que se relança com `runas`.

Duas travas separadas:
1. **Confiança na elevação:** `ExecutableTrust` recusa pedir o UAC se o executor estiver em pasta que usuário comum altera (de propósito; `docs/SECURITY.md`, linhas 46 e 61 deixam distribuição e assinatura "não desenhadas"). Caminhos: **A** assinatura digital com thumbprint fixo (destino real; precisa de certificado, que não existe na máquina do trabalho) ou **B** aprovação consciente do risco, só para piloto (hoje já existe `AUTOMAXION_DEV_ELEVATED=1`). Instalar-se sozinho em `Program Files` foi descartado (é instalação disfarçada).
2. **Quem aprova o UAC no cliente:** o app só reage depois (recusa vira `ElevationDenied`); detectar o cenário antes (administrador, usuário comum com credencial, usuário comum sem credencial) seria novo, via tipo de token. Sem credencial só cabem as ações N1.

Em aberto: a Data System tem/consegue certificado de assinatura? qual cenário é o mais comum nos clientes? como a chave por cliente chega a um exe genérico (hoje vem do `automaxion.config.json` ao lado)? e, sendo oficial, o `Server.Api` não pode ficar no notebook pessoal (`SECURITY.md`, linha 21; ver plano do SQL Server).

**Próximo passo decidido pelo autor: instalar drivers.** Já existe o cartão "Instalar drivers" com selo "Em breve" (sem ação, `Start = null`); o fluxo ainda precisa ser pensado do zero (começar pelo brainstorming).

Atenção: `Server.Api/wwwroot` está no `.gitignore`. Depois de mudar o painel, rodar `npm run build`, senão o servidor serve um painel velho (foi o que derrubou a página do chamado na P6).

Pendência aberta: numa sonda de UI, a pergunta "qual impressora?" se respondeu sozinha duas vezes (Epson, ~2 s). Não reproduziu em 4 tentativas seguidas e a versão anterior não teve o problema; suspeita de clique físico do autor. Perguntar a ele.

## Plano do banco de dados em SQL Server (ativação: o autor diz **"Banco de dados"**)
Ao ouvir "Banco de dados", carregar este plano e começar (ou retomar) pela primeira etapa não concluída.

Decisão de 2026-11-23: trocar o SQLite por **SQL Server** (é o banco da empresa; o gestor consulta pelo SSMS) em vez de banco "online" tipo Supabase. Supabase descartado: a API REST, o login e o tempo real dele duplicam o que já existe em ASP.NET, e o `SECURITY.md` proíbe dados reais de clientes num servidor pessoal. **Quem modela e escreve é o autor**; o Claude ensina, revisa e liga as pontas (modo professor: explicar com paralelo em Java/JPA/Flyway e esperar "continue").

Regras: banco **separado** (nunca ligar ao banco de clientes nem ao do USE; integração com o USE só por mecanismo oficial). Pacote novo (`Microsoft.EntityFrameworkCore.SqlServer`, DbUp etc.) só com autorização. Só a API fala com o banco; as máquinas dos clientes continuam enviando para `/api/relatorios`.

Etapas:
1. **Modelo conceitual** (no papel, pelo autor): entidades e relacionamentos com cardinalidade. Candidatas que hoje são só texto ou JSON: Cliente, Máquina (hoje `Ticket.MachineName`), Impressora instalada na máquina, Driver, Modelo homologado/categoria (hoje `Catalog/printers.json`), Chamado, Evento do suporte, Técnico (hoje só um nome digitado), linha do tempo (decidir: JSON fiel ao relatório ou tabela consultável). O Claude revisa contra o relatório 1.4 (`docs/DIAGNOSTIC-REPORT.md`): o que o relatório já traz e o que o modelo inventaria sem a automação ter coletado.
2. **Modelo físico em T-SQL à mão** (opção A escolhida): `CREATE TABLE`, PK, FK, `UNIQUE` (ex.: `ReportId`), índices justificados pelas consultas do painel (`TicketQueries`), tipos (`datetimeoffset`, `nvarchar(n)`, `rowversion` para dois técnicos assumindo o mesmo chamado, `nvarchar(max)` + `CHECK (ISJSON(...))` para o relatório). Scripts versionados e numerados, estilo Flyway (ex.: `Server.Api/Data/Sql/V001__inicial.sql`).
3. **Decidir como os scripts são aplicados**: EF Core só mapeando (sem gerar migrations) + scripts aplicados por ferramenta (DbUp) ou por migration EF com `migrationBuilder.Sql(...)`. Apresentar prós e contras e o autor decide.
4. **Mapear no EF Core** com Fluent API sobre o esquema do autor (como `@Entity`/`@Table`/`@ManyToOne` do JPA); trocar o provedor em `Program.cs`; connection string em `appsettings.Development.json`/user-secrets (nunca senha no git).
5. **Ajustar consultas e testes**: busca com `LIKE` passa a depender da collation; datas passam a ser `datetimeoffset` de verdade; `Server.Tests` hoje usa SQLite em memória → decidir entre LocalDB, container (Testcontainers) ou manter um provedor de teste. Rodar tudo antes de declarar aprovado.
6. **Ingestão e reclassificação do catálogo** sobre as tabelas novas; `Tools.DemoSeeder` para popular; conferência visual do painel.
7. **Portabilidade para Linux** (notebook pessoal do autor): mover `DemoPrintingProvider` (só usa interfaces de `Contracts`/`Diagnostics.Printing`, nada de Windows) para fora de `Platform.Windows`, para o `Tools.DemoSeeder` virar `net10.0` e rodar no Linux.

Ambiente verificado em 2026-11-23 (notebook do trabalho, Windows 11 Pro): i5-1035G1 (4 núcleos), **7,8 GB de RAM** (~1,2 GB livres com servidor, Edge e editor abertos), **134 GB livres** no C:. Não há SQL Server, LocalDB, sqlcmd, Docker nem WSL instalados. Recomendação para esta máquina: **SQL Server Express LocalDB** (mesmo motor do Express, sobe sob demanda e desliga sozinho quando ocioso, não fica como serviço ocupando RAM), mais o SSMS ou a extensão SQL Server (mssql) do VS Code para consultar. É notebook da empresa: confirmar com a TI antes de instalar. Conferir com o gestor a versão de SQL Server da empresa (2019/2022/2025) para alinhar.

Linux (notebook pessoal): rodam `Contracts`, `Engine`, `Diagnostics.Printing`, `Server.Api`, `Server.Tests` e `web/painel` (`dotnet test Server.Tests`, não a solução inteira). Só no Windows: `Host.Desktop` (WPF), `Host.Elevated`, `Host.Cli`, `Platform.Windows`, `Tests` e, até a etapa 7, `Tools.DemoSeeder`. SQL Server no Linux: o autor usa **Fedora KDE Plasma**, que não está na lista oficial de instalação direta (só Ubuntu/RHEL/SLES) → usar o container oficial `mcr.microsoft.com/mssql/server` com **Podman** (já vem no Fedora, mesmos comandos do Docker; exige x64 e ≥ 2 GB de RAM para o container). LocalDB não existe no Linux. Ainda não se sabe a RAM nem a arquitetura (x64/ARM) do notebook pessoal: perguntar antes de montar o ambiente lá.

## Identificação de impressora por hardware (ativação: o autor diz **"Térmicas"**)
Ao ouvir "Térmicas", carregar este plano e começar (ou retomar) pela primeira etapa não concluída.

**Objetivo original:** acabar com o técnico lendo o ID de hardware no Gerenciador de Dispositivos na mão; o Automaxion identifica sozinho o modelo da impressora conectada.

**Peça 1, feita (2026-12-22): tabela de tradução VID/PID.** `Diagnostics.Printing/Identification/UsbIdentityTable.cs` + `usb-ids.json` (embutido, no padrão do `knowledge.json`). Começa **vazia** de propósito — nenhum código inventado. `Parse` valida tudo (vid/pid 4 hex, sem repetição, fabricante/modelo/evidence obrigatórios). Ainda **não está ligada a nada** (nenhum diagnóstico consulta). Commit `3609868`, branch `impl-look`, **sem push** para `main` (PR #1 aberto).

**Pesquisa de fontes oficiais (2026-12-22, 8 buscas) — achado principal:** toda impressora que é **classe impressora de verdade** para o Windows (Epson TM-T20, Bixolon SLP-TX400, Argox OS-214 plus, Elgin L42 Pro) aparece com um ID `USBPRINT\...` vindo do texto IEEE 1284 — **não VID/PID**. Ou seja, essas já se resolvem sozinhas pelo caminho 1 (1284), e a tabela de VID/PID **não ajuda nelas**. A tabela só teria uso nos aparelhos que **não** são impressora de verdade para o Windows — e esses são exatamente os de risco:
- **Bematech MP-4200 TH confirmado**: aparece como "Porta (COM/LPT/Serial)", não impressora — usa conversor USB-serial por dentro. Achados variantes do mesmo modelo com VID/PID **diferentes** (FI, FI II, Miniprinter). Prováveis candidatos ao mesmo risco: Daruma, Diebold, Control iD, Jetway, Sweda, Tanca, Elgin i7/i8/i9 (mesma categoria de mercado).
- Único achado com alguma chance (Zebra GC420T, `VID_0A5F/PID_00D3`) veio só de site agregador de driver, não de documentação oficial da Zebra (a própria Zebra admite não ter tabela pública) — **não entrou na tabela**, confiança insuficiente.
- **Conclusão:** a tabela VID/PID embutida tende a ficar pequena por natureza; o grosso dos térmicos/fiscais brasileiros não é candidato seguro a ela, e teria que vir de coleta real (script ainda não feito) com muita cautela por modelo.

**Peça 2, em aberto (ideia de 2026-12-22, ainda só brainstorming): perguntar o modelo direto à impressora via ESC/POS.** A maioria dessas térmicas (mesmo as com conversor serial) fala ESC/POS e tem o comando **`GS I` (`0x1D 0x49`, "Transmit printer ID")**, que faz a própria impressora responder com fabricante/modelo/firmware — resolve o problema de raiz, não depende do VID/PID do chip. É assim que o utilitário oficial da Epson identifica o modelo.

**Por que isso é uma categoria de risco nova, não só "mais uma verificação":** até aqui o Automaxion só **lê** (WMI, registro — nunca escreve no equipamento). O `GS I` exige **abrir a porta e escrever bytes nela**, mesmo sendo um comando de só pergunta. Riscos a decidir antes de implementar:
1. **Conflito de porta**: se o spooler ou o PDV já tem a porta aberta, abrir de novo pode falhar ou **interferir numa venda em andamento**. Precisa de um jeito seguro de detectar "porta em uso" e desistir.
2. **Impressora fiscal é regulada** (os `"categoria": "Fiscal"`, `"somenteSC": true` do catálogo são ECF, fiscalizados): mandar comando fora do fluxo do aplicativo homologado pode ter implicação de conformidade, mesmo sendo só leitura de informação. Tratar fiscal com mais cautela que térmica comum, possivelmente excluir do começo.
3. **Dialeto não é universal**: achado de mercado (anúncio de loja) de um modelo "compatível com ESC/POS" mas "não suporta ESC/Bematech" — não existe um comando garantido para todas as marcas; precisa testar protocolo por protocolo, por marca.

**Próxima etapa ao retomar:** brainstorming completo (como detectar porta em uso com segurança, quais marcas testar primeiro — térmica comum antes de fiscal —, se fiscal fica de fora da primeira versão, qual nível de confiança registrar quando o comando funciona vs. quando não responde). Só depois disso: desenho → implementação.

## Ideias para depois (não são planos; só discutir se o autor puxar o assunto)
- **Janela no Linux via Avalonia** (2026-11-23): trocar o WPF do `Host.Desktop` pelo Avalonia (XAML quase igual, roda em Windows/Linux/macOS) para desenvolver a janela em modo demonstração no Fedora. Medição: ~910 linhas presas ao WPF (`Rendering/`, `MainWindow`, `App`, bandeja via WinForms) e ~1.040 já portáveis (`Guided/`, `Chat/`, `Reporting/`, `Composition/`); o `GuidedPresenter` só conhece `IGuidedScreen`. Diagnóstico real continua só no Windows (WMI/UAC; clientes são Windows). Descartadas: versão web (exigiria agente local com porta HTTP na máquina do cliente, contra o `SECURITY.md`) e VM com Windows (pesada; depende da RAM). Pacote novo, precisa de autorização.
