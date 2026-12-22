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
| `Platform.Windows` | WMI (só leitura). Versão do driver vem de `MSFT_PrinterDriver` (root/StandardCimv2) **`Sharing/`**: registro, conta Convidado e contas locais, Gerenciador de Credenciais, `NetShareEnum`/`AddPrinterConnection`, WMI (**não verificado em máquina real**); `InProcessElevatedExecutor` (quando o exe já é administrador) |
| `Host.Desktop` (WPF) | Janela do cliente. Envio ao painel via caixa de saída (`%LOCALAPPDATA%\Automaxion\caixa-de-saida`), X esconde com ícone na bandeja, instância única, abandono após 15 min sem resposta Cartões novos: Compartilhar impressora, Conectar a uma impressora compartilhada e Restaurar proteções; "Ver mais" em cada comando; `--demo compartilhar-<conecta|rodada2|pacote|falha>` |
| `Host.Elevated` | Executor com UAC, lista fixa de ações |
| `Server.Api` (ASP.NET Core, Controllers) | API do painel, SQLite/EF Core (migrations em `Data/Migrations`), catálogo dos 36 modelos homologados em `Catalog/printers.json`, SignalR `/hubs/chamados`. **`Analysis/`**: `JourneyAnalyzer` (passos e perguntas), `OverviewAnalyzer`, `ResolutionAnalyzer`, `AttentionRules`, `CauseNames`; rotas `GET /api/analise/{visao-geral,jornada,resolucao}` (leem os relatórios guardados, sem tabela nova) |
| `web/painel` | React + TypeScript + Mantine. **Quatro seções de análise**: Visão geral, Jornada, Resolução, Atendimentos (+ ficha). Período e Real/Demonstração na URL (`de`, `ate`, `demo`). Tipos gerados da API (`npm run api:tipos`). Fundo de aurora em `components/Aurora` |
| `Tools.DemoSeeder` | Enche o painel com atendimentos de demonstração (fluxo real sobre o `DemoPrintingProvider`, perfis de resposta incluindo desistências em pontos diferentes, 14 dias, semente fixa = sem duplicar) |
| `Tests`, `Server.Tests`, `web/painel` (Vitest+MSW) | 688 + 135 + 64 testes (2026-12-18) |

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

## Compartilhamento de impressora (2026-12-18)
**Feito, sem push.** Desenho: `docs/superpowers/specs/2026-12-18-compartilhamento-de-impressora-design.md`. Catálogo completo (comando, descrição, risco, erros e correções): `docs/CATALOGO-COMPARTILHAMENTO.md`, **gerado** do `Diagnostics.Printing/Sharing/knowledge.json` (regerar: `AUTOMAXION_UPDATE_DOCS=1 dotnet test Tests --filter CatalogDocTests`). Segurança: seção nova no `docs/SECURITY.md` (modo administrador permanente, diário, senhas).
- **Janela do servidor** (quem tem a impressora): escolhe a impressora, liga o compartilhamento, aplica o pacote do servidor (uma confirmação listando tudo) e mostra um cartão **fixo** com nome, IP, compartilhamento e a senha gerada (só aparece uma vez; nem IP nem senha vão para o relatório).
- **Janela do cliente**: pede `\nome` ou IP, tenta conectar e segue o ciclo: comando do erro (até 2 rodadas) → pacote completo (um passo por vez, tentando após cada um) → página de teste. Cada comando aplicado tem "Ver mais" (o que faz, por que, o que reduz, como desfazer, equivalente técnico).
- **Restaurar proteções**: desfaz, na ordem inversa, o diário (`%LOCALAPPDATA%\Automaxion\diario-de-alteracoes.json`); só aceita entradas que o catálogo conhece.
- **Cérebro (terreno pronto):** `INextStepPolicy` (hoje `RulesTablePolicy`, lê a tabela), tabela versionada (cada relatório grava a versão), cada tentativa na linha do tempo (`SharingTimeline`, como `TechnicalNote` com `Data`; relatório continua 1.4). O painel lê isso em `GET /api/analise/compartilhamento` (`SharingAnalyzer`) e mostra o cartão "Compartilhamento" na Resolução (erro × passo, versões, servidores pelo nome) e as tentativas sempre visíveis na ficha. **Não há aprendizado automático**: o autor revisa a tabela (passo que reduz proteção nunca muda sozinho).
- **Exe único:** `dotnet publish Host.Desktop -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true [-p:AutomaxionAdmin=true]`. Medido: 1 exe de ~76 MB que **abre** (versão comum). Com `AutomaxionAdmin=true` leva o manifesto `requireAdministrator` (conferido nos bytes, **não executado**: pede UAC). O arquivo único engole o `Host.Elevated.exe`, então com o exe já administrador as ações elevadas rodam dentro do processo (`InProcessElevatedExecutor`).
- **Demonstração:** `dotnet run --project Host.Desktop -- --demo compartilhar-conecta|rodada2|pacote|falha` (Windows e rede falsos em memória; nada toca o computador nem o disco). Com `AUTOMAXION_SERVIDOR/CLIENTE/CHAVE` o relatório vai ao painel (como demonstração).
- **NÃO verificado em máquina real:** `Platform.Windows/Sharing` (chaves de registro, `NetShareEnum`, `AddPrinterConnection`, contas, credencial, WMI) só foi testado com o computador falso. As chaves e os códigos de erro da tabela são **semente**, vindos dos comandos que o autor usou à mão. Ensaio em duas instalações do Windows é o próximo passo (a VM exige Hyper-V, confirmar com a TI). Outros riscos abertos: antivírus/EDR com exe sem assinatura; conexão e credencial são por usuário (se o administrador do UAC for outra conta que a do cliente, a impressora aparece para o administrador).
- **Próximos passos:** (1) ensaio real e ajuste da tabela; (2) importar relatórios no painel (as máquinas dos clientes não alcançam o notebook) e página de estatística maior; (3) passos documentados mas ainda não executados (perfil de rede, firewall, serviços de descoberta, limpar conexões antigas, instalar driver à mão); (4) "Instalar drivers" (a conexão já instala o driver pelo Windows); (5) assinatura do exe.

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

## Ideias para depois (não são planos; só discutir se o autor puxar o assunto)
- **Janela no Linux via Avalonia** (2026-11-23): trocar o WPF do `Host.Desktop` pelo Avalonia (XAML quase igual, roda em Windows/Linux/macOS) para desenvolver a janela em modo demonstração no Fedora. Medição: ~910 linhas presas ao WPF (`Rendering/`, `MainWindow`, `App`, bandeja via WinForms) e ~1.040 já portáveis (`Guided/`, `Chat/`, `Reporting/`, `Composition/`); o `GuidedPresenter` só conhece `IGuidedScreen`. Diagnóstico real continua só no Windows (WMI/UAC; clientes são Windows). Descartadas: versão web (exigiria agente local com porta HTTP na máquina do cliente, contra o `SECURITY.md`) e VM com Windows (pesada; depende da RAM). Pacote novo, precisa de autorização.
