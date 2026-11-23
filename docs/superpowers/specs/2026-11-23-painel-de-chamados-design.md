# Painel de chamados da automação: desenho

Data: 2026-11-23 · Estado: rascunho para aprovação · Porte: projeto (várias fases)

## 1. Intenção e porquê

Hoje o Automaxion investiga, corrige o que sabe corrigir e confere se resolveu, mas o relatório de cada atendimento **some quando a janela fecha** (`InMemoryReportSink`). O suporte não fica sabendo de nada.

A ideia é que a automação seja o **primeiro contato** do cliente com o suporte. Quando ela resolve, o caso fica registrado. Quando não resolve, o técnico recebe um **laudo técnico** pronto: qual impressora, qual driver, como estava a fila, o que foi verificado, o que o usuário respondeu, o que foi tentado, se a correção foi conferida e por quê não resolveu. Assim ele não começa do zero.

O painel **não substitui o Movidesk**, que é onde o chamado existe como atendimento (cliente, prazo, conversa). O painel é o laudo do que a automação viu e fez na máquina, e um chamado do Movidesk pode apontar para ele por link.

Contexto: projeto pessoal do autor, aprendiz no suporte da Data System, para apresentar à empresa no fim do ano. A Data System ainda não adotou a ideia. Nesta etapa **tudo roda na máquina do autor**, com dados de demonstração e máquinas de teste próprias. O objetivo é ficar profissional, aprender (C# vindo de Java, ASP.NET Core, React) e deixar o sistema pronto para uma implantação futura, sem tratar dela agora.

## 2. Objetivos, não-objetivos, antiobjetivos

**Objetivos**
- A janela do cliente envia o relatório de **todo** atendimento encerrado para um servidor.
- Painel web com duas telas: a **lista de chamados** com status e filtros, e o **chamado** com informação estruturada do que a automação fez, se resolveu e como.
- O relatório passa a guardar a **linha do tempo** do atendimento e a **origem** (cliente e máquina).
- Leitura do **driver** de cada impressora (só leitura), comparada com o catálogo de modelos homologados, aparecendo na ficha do equipamento.
- O técnico do suporte pode **assumir**, **anotar** e **encerrar** um chamado.
- Fechar a janela sem querer não perde o atendimento: ele continua aberto por até **15 minutos sem interação**; depois disso vira chamado **Abandonado**, com o que foi feito até ali.

**Não-objetivos (nesta etapa)**
- Instalar ou atualizar driver (fica para a fase H do desenho de 2026-10-28).
- Docker, nuvem, servidor da empresa, instalador.
- Integração com o Movidesk (é o "próximo passo" da apresentação).
- Clientes reais da Data System enviando dados.
- Integração com o USE.

**Antiobjetivos (falha mesmo que "funcione")**
- Perder um relatório porque a máquina estava sem internet ou o servidor estava fora.
- A janela do cliente travar ou demorar a encerrar porque o envio não respondeu.
- O painel mostrar algo que a automação **não coletou** (inventar driver, versão ou estado).
- A tela do cliente dizer "enviado ao suporte" quando o relatório ainda não chegou.
- O painel aberto na rede sem nenhuma proteção, listando chamados de todos.
- Enviar nomes de documentos, conteúdo, credenciais ou o usuário do Windows.

## 3. Restrições

- Herdadas: sem IA externa; não coletar nomes de documentos; ausência de evidência não é evidência de ausência; sem porcentagens inventadas; um commit por unidade lógica; push só no gatilho "Parar para ir embora".
- **Dependência nova só com autorização do autor.** A seção 9 lista as que este desenho traz, para aprovação item a item.
- **Mudança consciente de regra:** o `docs/SECURITY.md` diz hoje "não envia dados pela rede". Este desenho reverte isso de forma explícita: o relatório sai da máquina, por HTTPS, com chave da instalação. O `SECURITY.md` deve ser reescrito junto com a fase que liga o envio.
- **Dados reais ficam fora:** enquanto o servidor for pessoal, nenhuma máquina de cliente real da Data System aponta para ele (LGPD e regras da empresa).
- **Modo de aprendizado:** o autor sabe Java e POO, e está aprendendo C#. Cada fase deve explicar os conceitos novos com comparação ao Java (records, `async`/`await`, LINQ, propriedades, nullable, injeção de dependência do ASP.NET Core). Modo professor: se o autor pedir um conceito, ensinar primeiro e esperar "continue".
- Sem Docker por enquanto: tudo deve rodar com `dotnet run` e `npm run dev`, sem instalar servidor de banco.

## 4. Abordagens consideradas

| | O que é | Prós | Contras |
|---|---|---|---|
| A | Painel dentro do `Host.Desktop` | Nenhum projeto novo | A janela roda na máquina do cliente: o programa do caixa conteria a lista de chamados de todos os clientes. Mistura o público leigo com o técnico |
| B | Programa desktop separado (WPF) para o suporte | Reaproveita WPF | Instalar e atualizar em cada PC do suporte; não tem link por chamado (não dá para colar no Movidesk) |
| **C (escolhida)** | **Painel web**: API ASP.NET Core + banco + tela React | Abre em qualquer navegador; cada chamado tem endereço; vários técnicos ao mesmo tempo; a API usa o mesmo `Contracts` | Mais peças (servidor, banco, front) |

Tela do painel, dentro de C:

| | Prós | Contras |
|---|---|---|
| Blazor (C#) | Uma linguagem; usa os tipos de `Contracts` direto | Menos comum no mercado |
| **React + TypeScript (escolhida)** | O autor já conhece; padrão do mercado | Duas linguagens. Mitigado gerando os tipos TypeScript a partir da descrição OpenAPI da API, para o relatório continuar com uma única fonte de verdade (o C#) |

Escolha do autor: **C com React + TypeScript**, "por já conhecer e saber como funciona, além de ser o padrão da indústria".

Estilo da API: **Controllers** (escolha do autor, "padrão de indústria, mantendo a estrutura familiar com métodos HTTP"), em vez de Minimal APIs. São os equivalentes diretos do `@RestController` do Spring.

Componentes visuais do painel:

| | Prós | Contras |
|---|---|---|
| shadcn/ui | Visual atual, componentes viram código do projeto | É Tailwind; o autor já conhece e quer explorar outro caminho |
| MUI | A mais conhecida | Visual Material datado sem muito trabalho de tema |
| **Mantine (escolhida)** | Bonita sem configurar; feita para painéis (tabela, filtros, datas, `Timeline`, gráficos); modo escuro embutido; estilo com CSS Modules e tema em TypeScript, sem Tailwind | Menos comum que MUI |

Escolha do autor: **Mantine**.

## 5. Arquitetura

```
 MÁQUINA DO CLIENTE                    SERVIDOR (por ora, a máquina do autor)       SUPORTE
 Host.Desktop                          Server.Api (ASP.NET Core)                   Navegador
  fluxo guiado ─► relatório 1.4  HTTPS  POST /api/reports ─► banco (SQLite)        web/painel
  HttpReportSink ──────────────────────►  GET  /api/tickets…  ◄──────────────────  (React+TS)
  caixa de saída local (offline)          PATCH /api/tickets/{n} (status, nota)
                                          SignalR: "chamado novo"  ─────────────►
```

Camadas existentes ficam. Entram:

1. **`Server.Api`** (`net10.0`, novo projeto na solução): recebe relatórios, guarda, serve a lista e o detalhe, e recebe o trabalho do suporte. Referencia `Contracts`, nunca `Platform.Windows`.
2. **`web/painel`** (Vite + React + TypeScript): só fala com a API.
3. **`HttpReportSink`** no lado do cliente: implementa o `IReportSink` que já existe (`Host.Desktop/Composition/AppComposition.cs`, cujo comentário já prevê "trocar aqui quando existir"). O fluxo guiado não muda.
4. **Verificação de driver** (`Diagnostics.Printing` + `Platform.Windows`) e **catálogo de modelos homologados**.

### 5.1 Relatório 1.4 (aditivo)

O schema cresce sem quebrar (1.3 → 1.4). Relatórios antigos continuam válidos. Campos novos:

- **`reportId`**: GUID criado na máquina do cliente. O servidor usa para não duplicar quando a caixa de saída reenvia.
- **`origin`**: `clientCode` (código do cliente configurado na instalação), `machineName`, `appVersion` e **`isDemo`** (verdadeiro quando a janela roda com `--demo`). Sem usuário do Windows, sem CNPJ.
- **`timeline`**: a sequência do atendimento com horário: etapas iniciadas e terminadas com veredito, impressoras encontradas e mudanças de estado, **perguntas feitas e a resposta do usuário** (por exemplo, qual impressora escolheu), causa encontrada, ações e fechamento. As notas técnicas (`TechnicalNote`) entram, marcadas como técnicas. Hoje tudo isso passa pela tela e se perde: o relatório guarda achados, evidências e ações, mas não a sequência nem as respostas.
- **Dados de driver** por impressora, vindos da verificação nova (5.4).

A linha do tempo deve ser montada **no núcleo** (onde o fluxo produz os eventos e recebe as respostas), não na tela WPF, para que qualquer host produza o mesmo relatório.

### 5.2 Envio e caixa de saída

- Ao encerrar o atendimento, o relatório vai primeiro para uma **caixa de saída local** (arquivo JSON por relatório, numa pasta do perfil do usuário) e só depois tenta o envio. Enviou: sai da caixa. Falhou: fica, e é reenviado ao abrir a janela e periodicamente.
- O envio **nunca segura** a tela: o atendimento encerra na hora, e o envio corre por fora com tempo limite.
- A tela diz a verdade: o cartão de encerramento nasce com "Os detalhes serão enviados ao suporte." e, se o servidor confirmar enquanto a janela estiver aberta, muda para "Os detalhes foram enviados ao suporte." Se a janela fechar antes, o relatório segue na caixa de saída. Isso substitui os textos atuais, que "não prometem envio" porque não havia destino.
- O endereço do servidor, a chave da instalação e o `clientCode` vêm de configuração. Sem configuração, o envio fica desligado e o comportamento de hoje continua.

### 5.2.1 Atendimento aberto, inatividade e abandono

Hoje fechar a janela encerra o programa, e o fluxo guiado (que está parado esperando uma resposta) morre junto. Decisão do autor: o atendimento sobrevive a um fechamento acidental.

- **O X esconde, não encerra.** A janela some e o Automaxion fica como ícone na área de notificação do Windows (a "setinha" ao lado do relógio), com o aviso "Seu atendimento continua aberto. Clique aqui para voltar." Clicar no ícone traz a **mesma janela**, com a conversa onde parou. O ícone usa o `NotifyIcon` do Windows Forms, que já faz parte do SDK do .NET (sem pacote novo).
- **Instância única:** abrir o programa de novo pelo atalho traz a janela existente em vez de abrir uma segunda.
- **15 minutos sem interação** (janela aberta ou escondida) encerram o atendimento como **Abandonado**: o fluxo é cancelado, o relatório parcial sai com a linha do tempo até ali e o ícone some. O tempo é configurável; 15 minutos é o padrão porque pedidos físicos ("troque a bobina e ligue a impressora") levam vários minutos.
- **Sem atendimento em andamento**, o X encerra o programa normalmente.
- **Rascunho contra desligamento:** a cada passo, o relatório parcial é salvo na caixa de saída como rascunho. Ao abrir, o programa fecha como Abandonado (e envia) todo rascunho parado há mais de 15 minutos. Desligar o PC no meio não perde o chamado.
- **Condição conferida de novo:** hoje a pré-condição de uma correção é conferida antes da pergunta "posso corrigir?". Se a resposta demorar, o estado pode ter mudado. A correção passa a reconferir a pré-condição depois da confirmação, antes de executar.

### 5.3 Servidor e banco

- **SQLite** via **Entity Framework Core**: o banco é um arquivo, sem instalar nada e sem Docker. Trocar para PostgreSQL ou SQL Server depois é trocar o provedor.
- Cada chamado guarda o **relatório inteiro em JSON** (é a prova e nunca se perde campo) e, ao lado, **colunas extraídas** para lista e filtro: número do chamado, recebido em, cliente, máquina, impressora principal, categoria, causa, resultado da automação, situação no suporte, nota do usuário.
- Número do chamado sequencial, gerado pelo servidor (#1042). O `reportId` garante que o reenvio não cria um segundo chamado.
- **Ingestão** protegida por chave (cabeçalho). Há **uma chave por `clientCode`**, cadastrada na configuração do servidor. O servidor recusa o relatório se a chave não existir ou não for a do `clientCode` que o relatório declara. Assim uma máquina não envia em nome de outro cliente.
- Por padrão o servidor escuta só na própria máquina (`localhost`, HTTPS com o certificado de desenvolvimento do .NET). Escutar na rede local, para máquinas de teste, é uma opção explícita. Nesse modo, HTTP sem criptografia só é aceito com uma chave de configuração de desenvolvimento, e isso aparece como aviso no servidor e no painel, no mesmo espírito do `AUTOMAXION_DEV_ELEVATED`.

### 5.4 Driver (só leitura) e catálogo

- Uma verificação nova, no padrão `ICheck`, lê para cada fila física o **nome do driver** e a **versão** que o Windows informa. Vira a 7ª etapa do quadro ("Driver").
- A máquina do cliente envia só **fatos brutos** (nome do driver, versão, identificador do dispositivo). Quem reconhece o modelo é o **servidor**, com o catálogo. Assim o catálogo é atualizado num lugar só, sem reinstalar nada nos clientes, e chamados antigos podem ser reclassificados quando o catálogo melhora. Antes da P6 existir, modelo e categoria aparecem como "não identificada". A instalação automática de driver (fase H, fora deste desenho) vai precisar do catálogo também no cliente; isso fica para o desenho dela.
- O **catálogo** é um arquivo de dados versionado no repositório, com os 36 modelos homologados em três categorias (Fiscal, somente SC: 7; Térmica: 19; Etiqueta: 10). Cada modelo tem: marca, modelo, categoria, padrões para reconhecer o modelo (pelo nome do driver, da fila ou do identificador do dispositivo) e, **quando conhecida**, a versão homologada do driver.
- Resultado por impressora: **homologada** (modelo reconhecido), **não catalogada**, e quanto ao driver: **igual ao homologado**, **diferente/anterior**, ou **versão homologada desconhecida**. Sem versão homologada no catálogo, o painel diz isso, nunca "atualizado".
- Driver **diferente** é **aviso**, não causa bloqueante: não prova que é o motivo de não imprimir. Driver **ausente** continua sendo a causa que já existe (código 28 do dispositivo).

### 5.5 Status: dois eixos

Seguindo a regra do projeto de separar "rodou?" de "o que as evidências dizem?":

- **Resultado da automação** (vem do relatório): Resolvido, Não resolvido, Inconclusivo, Cancelado pelo usuário, **Abandonado** (15 minutos sem interação, ver 5.2.1), Falhou (falha, tempo limite, permissão).
- **Situação no suporte** (é do painel):
  - **Fechado automaticamente**: resultado Resolvido.
  - **Aguardando suporte**: Não resolvido, Inconclusivo, Abandonado ou Falhou. Abandonado entra na fila porque um cliente que desistiu no meio provavelmente ainda está sem imprimir.
  - **Cancelado pelo usuário**: registrado, fora da fila.
  - **Em atendimento**: um técnico assumiu.
  - **Encerrado pelo suporte**: com anotação.
- Um técnico pode reabrir qualquer chamado, inclusive um fechado automaticamente. Reaberto, ele volta para **Aguardando suporte**.
- **Encerrar exige anotação**: é ela que diz o que o técnico fez e alimenta a próxima automação a construir.
- **Mapeamento do relatório:** `FlowResult.Resolved` → Resolvido; `NotResolved` → Não resolvido; `Inconclusive` → Inconclusivo; `FlowResult.Cancelled` → Cancelado pelo usuário; `ExecutionStatus` `Failed`, `TimedOut` ou `PermissionDenied` → Falhou. Relatório concluído sem `closing` (diagnóstico fora do fluxo guiado) → Inconclusivo.
- **Quem é o técnico, sem login:** na primeira vez, o painel pede o nome, guarda no navegador e envia junto com assumir, anotar e encerrar. O servidor registra esse nome em cada ação do suporte. Quando o login existir, o nome passa a vir dele.
- **Chamados de demonstração** (`isDemo`) aparecem com um selo "DEMONSTRAÇÃO" e os contadores mostram demonstração e real separados, para a estatística da apresentação nunca misturar dado falso com dado real sem dizer.

## 6. As telas do painel

### 6.1 Lista de chamados

- Contadores no topo do período: total de atendimentos, resolvidos sozinhos, aguardando, em atendimento. É a estatística central da apresentação (quanto a automação resolve sem ninguém do suporte).
- Ao lado, um gráfico pequeno por dia: **resolvidos sozinhos × encaminhados ao suporte** (`@mantine/charts`).
- Abas por situação; a **padrão é "Aguardando suporte"**.
- Filtros: cliente, categoria (Fiscal / Térmica / Etiqueta), período, resultado.
- Colunas: hora, cliente e máquina, impressora e categoria, causa encontrada, resultado da automação, situação no suporte.
- **Chamado repetido:** marca quando a mesma impressora da mesma máquina teve outros chamados nos últimos 30 dias, com a quantidade.
- **Tempo real:** chamado novo aparece sem recarregar (SignalR).

### 6.2 Chamado

Do mais humano ao mais técnico:

1. **Cabeçalho**: número, cliente, máquina, data, duração, os dois status, botão **Assumir**.
2. **Resumo** em linguagem simples (do `summary` e do `closing` do relatório).
3. **Linha do tempo**: cada verificação com veredito, cada pergunta com a resposta do usuário, cada ação, o fechamento e em que ele se baseou (resposta do usuário ou leitura objetiva), a avaliação e o comentário.
4. **Ficha do equipamento**: impressoras da máquina (física/virtual, padrão, porta, estado), modelo e categoria do catálogo, driver instalado contra o homologado, estado do dispositivo e da fila (quantidade de trabalhos, nunca nomes).
5. **Ações tentadas**: dos `ActionRecord`: confirmada ou não, aprovação do administrador recusada, o que a conferência posterior leu.
6. **Histórico**: outros chamados da mesma impressora ou máquina, com link.
7. **Detalhes técnicos** recolhidos: evidências, fontes consultadas e status, limitações, notas técnicas, e o JSON original.
8. **Trabalho do suporte**: anotação livre e **Encerrar**.

## 7. Fases

Cada fase termina com build sem avisos, testes aprovados e commit por unidade lógica.

| Fase | Entrega | Critério de pronto |
|---|---|---|
| **P1. Relatório 1.4** | `reportId`, `origin`, `timeline` no núcleo; resultado Abandonado com relatório parcial; reconferir a pré-condição depois da confirmação; serializador; testes | Fluxos de teste produzem linha do tempo completa, incluindo respostas do usuário; fluxo cancelado no meio produz relatório parcial; relatório 1.3 antigo continua lendo |
| **P2. API e banco** | `Server.Api`, SQLite/EF Core, ingestão com chave e sem duplicar, lista com filtros, detalhe, assumir/anotar/encerrar, OpenAPI | Testes de integração da API com banco de teste; reenviar o mesmo `reportId` não duplica |
| **P3. Envio pela janela** | `HttpReportSink`, caixa de saída com rascunhos, configuração, textos verdadeiros na tela, ícone na área de notificação, instância única, inatividade de 15 min, `SECURITY.md` e `README.md` reescritos | Com servidor fora, o relatório fica na caixa e chega quando o servidor volta; a tela nunca espera o envio; fechar no X e clicar no ícone volta à mesma conversa; inatividade gera Abandonado (testado com relógio falso) |
| **P4. Painel: lista** | `web/painel` com tipos gerados da API, lista, abas, filtros, contadores | Lista mostra chamados enviados pela janela em modo demonstração |
| **P5. Painel: chamado** | As oito seções de 6.2 | Um chamado de cada cenário de demonstração abre com todas as seções preenchidas ou explicitamente vazias |
| **P6. Driver e catálogo** | Verificação de driver, catálogo dos 36 modelos, ficha do equipamento | Testes com dados falsos; execução real documenta o que o Windows devolve na máquina do autor |
| **P7. Vivo e demonstração** | Tempo real, chamados repetidos, gerador de chamados de demonstração (ferramenta própria, que roda os cenários do `--demo` com respostas programadas e envia, marcados `isDemo`). O `Host.Cli` continua só diagnosticando e não envia | O gerador popula o painel com um conjunto realista para a apresentação |

Ordem: P1 → P2 → P3 → P4 → P5; P6 pode vir depois de P1 em paralelo; P7 por último.

## 8. Testes

- Núcleo e janela: continuam xUnit com fakes, no padrão atual.
- API: testes de integração subindo a API em memória com banco SQLite de teste.
- Painel: testes de componentes nas telas de lista e chamado.
- Verificação de driver: fakes do provedor; a leitura real do WMI é conferida manualmente na máquina do autor, como foi na fase A.

## 9. Dependências novas (aprovar item a item)

| Onde | Dependência | Para quê |
|---|---|---|
| `Server.Api` | ASP.NET Core (parte do SDK .NET) | A API |
| `Server.Api` | `Microsoft.EntityFrameworkCore.Sqlite` (+ ferramentas de migração) | Banco |
| `Server.Api` | `Microsoft.AspNetCore.OpenApi` | Descrição da API para gerar os tipos TS |
| `Server.Api` | SignalR (parte do ASP.NET Core) | Tempo real |
| Testes | `Microsoft.AspNetCore.Mvc.Testing` | Testes de integração da API |
| `web/painel` | Node.js, Vite, React, TypeScript | O painel |
| `web/painel` | React Router, TanStack Query | Rotas e chamadas à API |
| `web/painel` | `openapi-typescript` | Gerar os tipos a partir da API |
| `web/painel` | `@microsoft/signalr` | Tempo real |
| `web/painel` | TanStack Table | Ordenação e paginação da lista |
| `web/painel` | date-fns | Datas ("há 5 minutos") |
| `web/painel` | Vitest, Testing Library, MSW | Testes do painel com API falsa |
| `web/painel` | Mantine (`@mantine/core`, `hooks`, `dates`, `notifications`, `charts` + Recharts) | Componentes visuais e gráficos |
| `web/painel` | `openapi-fetch` | Chamadas tipadas à API |
| `Host.Desktop` | Windows Forms (parte do SDK, `UseWindowsForms`) | Ícone na área de notificação |

## 10. O que fica para quem for construir

- O formato exato de cada item da linha do tempo e como o núcleo a monta.
- Onde fica a caixa de saída no disco e o intervalo de reenvio.
- Formato do arquivo de configuração do cliente.
- Nomes de rotas, paginação da lista, organização das pastas do front.
- Como reconhecer cada modelo do catálogo (quais padrões de nome) e qual fonte do Windows dá a versão de driver mais confiável. A versão de `Win32_PrinterDriver` não é a versão do arquivo do driver: isso precisa ser verificado na máquina real.
- O tema visual dentro da Mantine (cores, tipografia), seguindo a identidade do Automaxion.

## 11. Decisões minhas (para o autor conferir)

1. **SQLite em vez de PostgreSQL**, porque o autor pediu para não lidar com Docker e instalação agora.
2. **Cancelado pelo usuário fica fora da fila** do suporte (registrado, mas sem pedir ação).
3. **Driver diferente do homologado é aviso, não causa bloqueante.**
4. **Janela de 30 dias** para "chamado repetido", configurável.
5. **Origem sem usuário do Windows e sem CNPJ**: só código do cliente e nome da máquina.
6. **Servidor só em `localhost` por padrão.**
7. **Login dos técnicos no painel** fica para depois de P7, porque nesta etapa o painel só roda na máquina do autor. Escutar na rede local sem login deve vir acompanhado de aviso.
8. **Uma chave por código de cliente**, conferida contra o `clientCode` do relatório.
9. **HTTP na rede local só com chave de desenvolvimento explícita e aviso**; o padrão é HTTPS em `localhost`.
10. **O catálogo mora no servidor**: o cliente manda fatos brutos e o servidor reconhece o modelo.
11. **Técnico identificado por nome digitado**, guardado no navegador, até existir login.
12. **Encerrar exige anotação; reabrir volta para "Aguardando suporte".**
13. **Chamados de demonstração marcados** e contados à parte.
14. **Cartão de encerramento** começa com "serão enviados" e muda para "foram enviados" quando o servidor confirma.
15. **Abandonado entra na fila "Aguardando suporte".**
16. **Ações do suporte como `POST` com verbo** (`assumir`, `anotar`, `encerrar`, `reabrir`) em vez de um `PATCH` genérico, para cada transição ter sua regra.
17. **Chaves dos clientes guardadas como hash** no banco.
18. **O `Server.Api` serve o painel compilado**, para um único `dotnet run` subir tudo; no desenvolvimento, o Vite repassa `/api`.
19. **Claro e escuro seguem o sistema.**
20. **A ação reconfere a pré-condição depois da confirmação**, porque a resposta pode demorar até 15 minutos.
