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
| `Diagnostics.Printing` | Regras sem Windows: 7 verificações (spooler, estado, fila, dispositivo, padrão, porta, **driver**), `GuidedNotPrintingFlow`, `GuidedTimeline` |
| `Platform.Windows` | WMI (só leitura). Versão do driver vem de `MSFT_PrinterDriver` (root/StandardCimv2) |
| `Host.Desktop` (WPF) | Janela do cliente. Envio ao painel via caixa de saída (`%LOCALAPPDATA%\Automaxion\caixa-de-saida`), X esconde com ícone na bandeja, instância única, abandono após 15 min sem resposta |
| `Host.Elevated` | Executor com UAC, lista fixa de ações |
| `Server.Api` (ASP.NET Core, Controllers) | API do painel, SQLite/EF Core (migrations em `Data/Migrations`), catálogo dos 36 modelos homologados em `Catalog/printers.json`, SignalR `/hubs/chamados` |
| `web/painel` | React + TypeScript + Mantine. Tipos gerados da API (`npm run api:tipos`) |
| `Tests`, `Server.Tests`, `web/painel` (Vitest+MSW) | ~512 + 71 + 14 testes |

## Comandos
```powershell
dotnet build; dotnet test
dotnet run --project Server.Api                      # API + painel compilado em http://localhost:5180
cd web/painel; npm run dev                           # painel em desenvolvimento (http://localhost:5173)
npm run build                                        # gera Server.Api/wwwroot
npm test
dotnet tool run dotnet-ef migrations add <Nome> --project Server.Api --output-dir Data/Migrations
dotnet run --project Host.Desktop -- --demo pausada  # janela com dados falsos
```
Envio da janela: `Host.Desktop/automaxion.config.example.json` (copiar para `automaxion.config.json`) ou variáveis `AUTOMAXION_SERVIDOR/CLIENTE/CHAVE`. Chaves de desenvolvimento em `Server.Api/appsettings.Development.json`.

## Documentos
- Desenho aprovado do painel: `docs/superpowers/specs/2026-11-23-painel-de-chamados-design.md`
- Formato do relatório: `docs/DIAGNOSTIC-REPORT.md` · Segurança: `docs/SECURITY.md`

## Estado (2026-11-23)
Fases **P1 a P6 feitas e commitadas**. **Falta a fase 7** (o autor retoma com o comando **"fase 7"**):
1. Resumo diário e filtro de datas por **data do atendimento** (`StartedAtUtc`) em vez de recebimento, em `Server.Api/Tickets/TicketQueries.cs` (a ordem da lista continua por recebimento; repetição continua por recebimento).
2. `Tools.DemoSeeder` (console net10.0-windows): roda os cenários do `DemoPrintingProvider` com respostas programadas (perfis: resolvido, recusou corrigir, papel atolado, abandono, cancelado...), relógio no passado espalhado em ~14 dias, clientes de demonstração, `isDemo = true`, e envia ao `/api/relatorios`.
3. Conferência visual do painel com dados (ex.: screenshot headless do Edge) e reescrever o `README.md` (está desatualizado).
4. Ao fim: commit e **push para o GitHub** (o autor já pediu push ao terminar tudo).

Pendência aberta: numa sonda de UI, a pergunta "qual impressora?" se respondeu sozinha duas vezes (Epson, ~2 s). Não reproduziu em 4 tentativas seguidas e a versão anterior não teve o problema; suspeita de clique físico do autor. Perguntar a ele.
