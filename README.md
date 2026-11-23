# Automaxion

Diagnóstico e correção assistida de **impressoras no Windows**, com um **painel web do suporte** que recebe o laudo de cada atendimento.

O usuário clica em **"Impressora não imprime"** e a janela investiga sozinha. Ela confere o serviço de impressão, as filas, o estado da impressora, o dispositivo, a impressora padrão, a porta e o driver, e mostra a causa em português simples. Quando sabe corrigir, pergunta antes e corrige. Depois confere de novo e pergunta ao usuário se voltou a imprimir. O que a automação não resolve vai para o painel, já com a linha do tempo, as evidências e a ficha do equipamento: o técnico abre o chamado sabendo o que foi visto e o que já foi tentado.

Projeto pessoal, feito no suporte da Data System.

```
 Máquina do cliente                                     Suporte
┌──────────────────────────────┐   relatório JSON    ┌──────────────────────────────┐
│ Janela (WPF)                 │   (schema 1.4)      │ Server.Api (ASP.NET Core)    │
│ 7 verificações, fluxo guiado │ ──────────────────► │  SQLite · catálogo de 36     │
│  correção com confirmação    │  caixa de saída +   │  modelos homologados         │
│  executor elevado (UAC)      │  reenvio, chave     │ Painel (React + Mantine)     │
└──────────────────────────────┘  por cliente        │  lista, gráfico, chamado,    │
                                                     │  tempo real (SignalR)        │
                                                     └──────────────────────────────┘
```

## Princípios

- **Verificar é só leitura.** As verificações consultam o Windows (WMI) e não mudam nada.
- **Corrigir só com confirmação**, e apenas ações de uma lista fixa. A que exige administrador passa por um executor separado, com o aviso do Windows (UAC).
- **"Resolvido" precisa de prova:** a resposta do usuário ou uma nova leitura objetiva, e o relatório diz qual das duas.
- **Ausência de evidência não é evidência de ausência.** "Não encontrei problema" nunca vira "está funcionando".
- **O painel não mostra o que a automação não coletou.** Também não inventa porcentagem.

Detalhes em [docs/SECURITY.md](docs/SECURITY.md).

## O que a automação faz hoje

| Situação encontrada | O que acontece |
|---|---|
| Fila pausada | Retoma a fila (com confirmação), confere e oferece página de teste |
| Serviço de impressão (Spooler) parado | Reinicia pelo executor elevado (aviso do administrador), confere e oferece página de teste |
| Papel atolado, tampa aberta (erro do próprio equipamento) | Pede a uma pessoa diante da impressora e confere de novo |
| Offline, sem porta, erro de dispositivo, trabalho preso, padrão virtual | Explica a causa e encaminha ao suporte com o relatório (a correção automática ainda não existe) |
| Nenhuma causa encontrada | Diz isso com clareza e oferece página de teste |
| Driver | Lê nome e versão de cada impressora física. O painel compara com o catálogo de homologadas (fiscal SC, térmica, etiqueta) |

## Requisitos

- Windows 10 ou 11
- [.NET SDK 10](https://dotnet.microsoft.com/download)
- Node.js (LTS recente) e npm, só para mexer no painel web. O servidor já serve o painel compilado.

## Experimentar em 3 minutos (dados de demonstração)

```powershell
# 1. Painel: API + site em http://localhost:5180 (cria o banco SQLite na primeira vez)
dotnet run --project Server.Api

# 2. Em outro terminal: ~40 atendimentos de demonstração nos últimos 14 dias
dotnet run --project Tools.DemoSeeder

# 3. A janela do cliente com dados falsos (não toca no Windows), enviando ao painel
dotnet build Host.Desktop
Copy-Item Host.Desktop\automaxion.config.example.json Host.Desktop\bin\Debug\net10.0-windows\automaxion.config.json
dotnet run --project Host.Desktop -- --demo pausada
```

O seeder roda o **fluxo guiado de verdade** sobre os cenários falsos do `DemoPrintingProvider`, com as respostas do usuário programadas por perfil: resolvido, recusou corrigir, papel atolado, abandono, cancelado e outros. Os chamados entram marcados como **demonstração** e ficam fora dos contadores reais. A mesma semente gera os mesmos atendimentos, então rodar de novo não duplica nada. Opções: `--servidor`, `--dias`, `--semente`, `--simular` (não envia).

Cenários da janela (`--demo <nome>`): `tudo-ok`, `spooler-parado`, `pausada`, `offline`, `sem-porta`, `erro-dispositivo`, `papel-atolado`, `pouco-toner`, `fila-presa`, `padrao-virtual`, `sem-impressora`, `sem-acesso`, `varias`.

## Comandos

```powershell
dotnet build
dotnet test                                    # testes .NET (motor, janela, servidor)

cd web\painel
npm install
npm run dev                                    # painel em desenvolvimento: http://localhost:5173 (usa a API da 5180)
npm test                                       # testes do painel (Vitest + MSW)
npm run build                                  # gera Server.Api\wwwroot (rode depois de mudar o painel)
npm run api:tipos                              # regenera os tipos TypeScript a partir do OpenAPI da API

# migration nova no banco do painel
dotnet tool run dotnet-ef migrations add <Nome> --project Server.Api --output-dir Data/Migrations

# terminal (diagnóstico só leitura, com --json para integração)
dotnet run --project Host.Cli -- list
dotnet run --project Host.Cli -- run printing.not-printing
dotnet run --project Host.Cli -- run printing.full --json
```

Códigos de saída do terminal: `0` sem problema detectado, `1` problema encontrado, `2` inconclusivo, `3` a execução falhou, `64` comando inválido.

## Envio da janela ao painel

A janela lê `automaxion.config.json`, que fica ao lado do programa, ou as variáveis `AUTOMAXION_SERVIDOR`, `AUTOMAXION_CLIENTE` e `AUTOMAXION_CHAVE`. Sem configuração, nada sai da máquina.

- Cada relatório é gravado primeiro na **caixa de saída** (`%LOCALAPPDATA%\Automaxion\caixa-de-saida`) e depois enviado, com reenvio se o servidor estiver fora. Durante o atendimento, um rascunho é salvo a cada passo.
- Cada cliente tem a sua chave, que o servidor guarda só como hash. Uma máquina não envia em nome de outro cliente.
- Fora do `localhost`, o envio exige HTTPS.
- Se ninguém responder por 15 minutos, o atendimento é encerrado como **abandonado** e o que aconteceu até ali vai para o suporte.

As chaves de desenvolvimento estão em `Server.Api/appsettings.Development.json`. Elas são públicas: nunca use em produção.

## Estrutura

| Projeto | Papel |
|---|---|
| `Contracts` | Relatório (`DiagnosticReport`, schema 1.4), eventos do fluxo guiado, interfaces |
| `Engine` | Registro e execução de diagnósticos, `RemediationPipeline` (confirma, executa, verifica, audita) |
| `Diagnostics.Printing` | Regras sem Windows: as 7 verificações, causa provável, fluxo guiado, linha do tempo |
| `Platform.Windows` | WMI (só leitura), controle de fila, dados de demonstração |
| `Host.Desktop` | Janela WPF do usuário, ícone na bandeja, instância única, caixa de saída |
| `Host.Elevated` | Executor com aviso do administrador e lista fixa de ações |
| `Host.Cli` | Terminal, para diagnóstico e `--json` |
| `Server.Api` | API do painel (controllers), SQLite com EF Core, catálogo em `Catalog/printers.json`, SignalR em `/hubs/chamados` |
| `web/painel` | Painel do suporte em React + TypeScript + Mantine |
| `Tools.DemoSeeder` | Enche o painel com atendimentos de demonstração |
| `Tests`, `Server.Tests` | Testes xUnit, sem depender de impressora física |
| `tools/*.ps1` | Roteiros manuais no Windows real (filas falsas, aviso do administrador) |

## Testes

| Suíte | Testes |
|---|---|
| `Tests` (motor, regras, janela) | 512 |
| `Server.Tests` (API e banco, em memória) | 72 |
| `web/painel` (Vitest + MSW) | 15 |

## Limitações conhecidas

- **Painel sem login.** Por enquanto ele roda só na máquina do autor, com dados de demonstração e máquinas de teste. O técnico apenas digita o nome para registrar as ações. O login vem antes de qualquer uso com dados reais de clientes.
- Trata **uma causa por atendimento** (a principal). Se outra aparecer depois, o fechamento avisa.
- O driver é só lido e comparado com o catálogo. A automação não atualiza driver.
- A integração com o ERP USE depende de mecanismo oficialmente suportado ([docs/USE-INTEGRATION.md](docs/USE-INTEGRATION.md)).

## Documentos

- [Formato do relatório](docs/DIAGNOSTIC-REPORT.md) · [Segurança](docs/SECURITY.md) · [Arquitetura](docs/ARCHITECTURE.md) · [Roadmap](docs/ROADMAP.md)
- Desenho do painel: [docs/superpowers/specs/2026-11-23-painel-de-chamados-design.md](docs/superpowers/specs/2026-11-23-painel-de-chamados-design.md)
