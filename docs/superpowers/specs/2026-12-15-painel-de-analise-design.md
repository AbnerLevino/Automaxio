# Painel de análise da automação: desenho

Data: 2026-12-15 · Estado: rascunho para aprovação · Porte: projeto (duas fases)

## 1. Intenção e porquê

O painel nasceu como **fila de trabalho do suporte** (desenho de 2026-11-23). A direção mudou: o painel passa a ser o **registro e a análise da automação**. Quem o abre quer saber se a automação está funcionando, o que ela resolve, o que não resolve, para onde cada atendimento foi, como as pessoas reagiram e **onde elas travam no fluxo**, para melhorar passo a passo o que a janela faz.

O trabalho humano do suporte (assumir, anotar, encerrar) **não pertence a este painel**: quando a automação encaminha um atendimento, um painel futuro do suporte cuida dele. Este painel registra **para onde o atendimento foi**.

Público: quem avalia a automação (gestor, equipe do projeto) e o autor, que estuda os fluxos para evoluí-los. Não há atendimento humano nesta etapa.

O estudo do comportamento da pessoa (inatividade, abandono, escolhas, tempos) e a linha do tempo são **uma coisa só**: os sinais do comportamento entram na própria linha do tempo do relatório e o painel os lê pelo mesmo caminho.

## 2. Objetivos, não-objetivos, antiobjetivos

**Objetivos**
- Quatro seções que respondem, nesta ordem: *a automação está funcionando?* (Visão geral), *onde as pessoas travam?* (Jornada), *o que ela resolve e o que não resolve?* (Resolução), *o que aconteceu em cada atendimento?* (Atendimentos).
- Todo número do painel é um link para os atendimentos que o compõem. O laudo é a prova.
- Período e Real/Demonstração escolhidos num lugar só, valendo para todas as telas, guardados na URL.
- Análise **por passo do fluxo**: quantos chegaram, quantos seguiram, quantos pararam ali e quanto tempo ficaram.
- O destino de cada atendimento substitui a "situação no suporte".
- Reservar, desde já, o lugar dos sinais de comportamento que a janela ainda não envia, mostrando "ainda não coletado".
- Fase 2: a janela passa a registrar os sinais de comportamento (seção 7).

**Não-objetivos (nesta etapa)**
- Fila, atribuição, anotação e encerramento por técnico. A seção de trabalho do suporte e o campo do técnico saem da tela (o código da API fica, ver 6).
- Login, perfis, alertas por e-mail, exportação em PDF.
- Mudar o banco (tabelas novas). A modelagem em SQL Server é do autor e vem depois (plano do `CLAUDE.md`).
- Gráficos em geral: o painel usa o mínimo possível (ver 4).

**Antiobjetivos (falha mesmo que "funcione")**
- Mostrar o que a automação não coletou como se fosse zero. Sem dado = "ainda não coletado".
- Porcentagem solta, média sem o tamanho da amostra, ou rótulo que inventa motivo ("pergunta confusa", "cliente insatisfeito"). Demora numa pergunta pode ser um pedido físico. O painel mostra a medida, não o veredito.
- Taxa de abandono que parece completa mas só conta quem iniciou o atendimento (ver 7: quem abre e não inicia só aparece depois da fase 2, e o painel avisa isso).
- Perder a prova: um número que não leva aos atendimentos que o formam.
- A janela do cliente registrar conteúdo pessoal (documentos, nomes de arquivo, usuário do Windows). Os sinais novos são só de tempo e de navegação dentro do próprio atendimento.

## 3. Restrições

- Herdadas do `CLAUDE.md`: português do Brasil; dependência nova só com autorização; teste só é "aprovado" se foi rodado; nada de porcentagem inventada; o painel nunca mostra o que a automação não coletou.
- **Banco:** nenhuma tabela nova. O plano do SQL Server (modelado pelo autor) não pode ser decidido por tabelas criadas agora.
- **Relatório:** continua aditivo. A fase 2 sobe o schema para **1.5**; relatórios 1.4 e anteriores continuam válidos e aparecem sem os sinais novos.
- **Segurança:** a fase 2 amplia o que a janela coleta. O `docs/SECURITY.md` deve ser atualizado junto, antes de a coleta ligar.
- Sem pacote novo previsto. Os gráficos usam o que já existe (`@mantine/charts`), quando houver.

## 4. Abordagens consideradas

De onde vêm os números da análise:

| | O que é | Prós | Contras |
|---|---|---|---|
| **A (escolhida)** | A API lê os relatórios do período e uma classe pura (`JourneyAnalyzer`) calcula passos, tempos e respostas na hora | Não mexe no banco; a análise sai da mesma fonte do laudo; testável com linhas do tempo falsas; o comentário do usuário (só existe no JSON) entra de graça | Desserializa cada relatório a cada consulta; lento com milhares de atendimentos |
| B | Tabelas de eventos e passos preenchidas na entrada | Escala; filtro por passo com índice | Migração e reprocessar os antigos; decide a modelagem que é do autor (SQL Server) |
| C | Um segundo JSON "jornada" resumido, guardado por chamado | Mais leve que A | Dado derivado que envelhece se a regra mudar; recálculo dos antigos |

Escolha do autor: **A**. O analisador não conhece o banco: quando o SQL Server for modelado, a fonte dos dados pode virar B trocando só quem o alimenta.

Sobre os gráficos: nenhum gráfico novo é obrigatório. A Visão geral mostra os destinos numa **única barra empilhada**; o resto é número, frase e lista ordenada, com barras horizontais simples dentro das tabelas quando ajudam a comparar.

## 5. A estrutura do painel

Regras comuns a todas as telas:
- Barra de topo com a marca, a navegação (quatro seções) e, ao lado, o **período** e o seletor **Todos / Reais / Demonstração**, na URL (`?de=&ate=&demo=`). Mudar de seção mantém os dois.
- Contagens sempre como "21 de 46". Com amostra pequena (menos de 5 atendimentos no recorte), medianas e tempos aparecem como "poucos dados" e o painel mostra só as contagens.
- Todo número é um link para **Atendimentos** com o filtro correspondente já aplicado.
- Sinal que depende da fase 2 aparece com a etiqueta "ainda não coletado" no lugar exato onde vai aparecer.
- Mantém o tema Mantine claro/escuro e a aurora do fundo.

### 5.1 Visão geral (entrada, `/`)

Pergunta: *a automação está funcionando?*

1. **Manchete:** uma frase com os números do período. Ex.: "Em 14 dias a automação atendeu 46 pessoas e resolveu 21 sem ajuda."
2. **Para onde foram os atendimentos:** uma barra empilhada e uma legenda com a contagem de cada destino: Resolvido pela automação, Encaminhado ao suporte, Cancelado pelo usuário, Abandonado, Falhou. Cada trecho é link.
3. **Como as pessoas reagiram:** "X de Y avaliaram"; distribuição das notas de 1 a 5 (contagem por nota, sem média solta); os comentários mais recentes, cada um com link para o atendimento; quantos cancelaram e quantos abandonaram.
4. **Em que a conclusão se apoia:** dos resolvidos, quantos foram confirmados pela leitura do computador e quantos só pela palavra do usuário (do `closing.basis`).
5. **Merece atenção:** de 3 a 5 frases geradas por regra a partir dos números, nunca por texto livre. Ex.: "A causa 'fila offline' foi encontrada 8 vezes e nunca resolvida." Regras da primeira versão em 8.
6. A série por dia que existe hoje fica como uma linha pequena opcional no fim da página. Se não ajudar a história, sai.

### 5.2 Jornada (`/jornada`)

Pergunta: *onde as pessoas travam?* É o laboratório de fluxo.

1. **Os passos em ordem**, numa tabela com barras: boas-vindas e escolha da ajuda (fase 2), as sete verificações, as perguntas ao usuário, a correção, a confirmação e a avaliação. Para cada passo: **chegaram**, **seguiram**, **pararam aqui**, **tempo mediano**. Passos cuja origem é da fase 2 mostram "ainda não coletado".
2. **Perguntas:** para cada pergunta do fluxo (identificada pelo tipo e pelo texto), a distribuição das respostas e o tempo mediano até responder. Os tempos de **pedido físico** ("troque a bobina") ficam separados dos demais, porque demoram por natureza.
3. **Onde terminam os abandonos e os cancelamentos:** contagem por passo em que pararam (o último acontecimento antes do `Interrupted`/cancelamento).
4. **Inatividade (fase 2):** quantos expiraram com a janela aberta e quantos com a janela escondida na bandeja, e quantos retomaram pelo ícone. Antes disso, uma linha explica "ainda não coletado: hoje todo abandono é registrado do mesmo jeito".
5. Clicar num passo ou numa resposta abre **Atendimentos** filtrado pelos que pararam ali ou que deram essa resposta.

### 5.3 Resolução (`/resolucao`)

Pergunta: *o que ela resolve e o que não resolve?* É a lista do que automatizar a seguir.

1. **Por causa encontrada:** quantos atendimentos, quantos a automação resolveu, quantos foram encaminhados, e a correção candidata (se existe). Ordenada pelos que mais foram encaminhados.
2. **Por ação tentada:** das `ActionRecord`: quantas foram confirmadas pelo usuário, quantas resolveram, quantas falharam, quantas o administrador não aprovou, quantas não precisaram (a condição já tinha mudado).
3. **Equipamentos:** por categoria (Fiscal, Térmica, Etiqueta) e por modelo do catálogo, com a situação do driver contra o homologado e a reincidência (mesma impressora na mesma máquina em 30 dias). Modelo fora do catálogo aparece como tal, sem inventar categoria.
4. **Sem causa:** os atendimentos "nenhuma causa encontrada" ganham uma linha própria: são os que o fluxo ainda não sabe diagnosticar.

### 5.4 Atendimentos (`/atendimentos`)

Pergunta: *o que aconteceu em cada um?* É a lista de hoje transformada em registro. A rota antiga `/chamados` redireciona para a nova, com a mesma barra de endereço.

- Sem abas de situação de suporte. O filtro principal é o **destino**.
- Colunas: quando, cliente e máquina, impressora, causa, **percurso** (ex.: "7 etapas · 2 perguntas · 4 min"), destino, nota.
- Filtros: destino, causa, onde parou, categoria, cliente, período, Real/Demonstração, busca. Todos na URL; **o botão voltar da ficha preserva o filtro** (hoje perde).
- Na ficha, "Voltar" volta à lista exatamente como estava, e há "anterior/próximo" dentro do recorte filtrado.
- **Ficha do atendimento:**
  1. Cabeçalho com número, cliente, máquina, data, duração e **destino** (com "para onde foi").
  2. Resumo e em que a conclusão se apoia.
  3. **Jornada do atendimento:** a linha do tempo atual com o **tempo entre cada evento** e as perguntas com o tempo de resposta. Os sinais de comportamento da fase 2 entram aqui como marcas.
  4. Ficha do equipamento, ações tentadas, histórico da máquina e detalhes técnicos (o que já existe).
  5. **Sai da ficha:** o cartão "Trabalho do suporte" e o campo do técnico no topo.

## 6. Destino e o que sai da tela

O **destino** é derivado só do `AutomationResult` do relatório (a situação de suporte deixa de ser usada pela tela):

| Resultado da automação | Destino mostrado |
|---|---|
| Resolved | Resolvido pela automação |
| NotResolved, Inconclusive | Encaminhado ao suporte |
| CancelledByUser | Cancelado pelo usuário |
| Abandoned | Abandonado |
| Failed | Falhou |

- Abandonado e Falhou **não** contam como "encaminhado" aqui. Decisão minha (ver 10): o desenho de novembro os mandava para a fila; sem fila, o que importa para a análise é separá-los.
- **Fica como está no servidor:** `SupportStatus`, `SupportEvent`, as rotas `assumir`/`anotar`/`encerrar`/`reabrir` e o `TicketWorkflow`. O painel deixa de chamá-las e de mostrá-las. Quando existir o painel do suporte, elas voltam a ser usadas, e o destino "Encaminhado ao suporte" poderá carregar o número do atendimento no sistema de suporte.
- **Sai da tela:** `SupportCard`, `EventList`, `TechnicianField` (o nome do técnico), as abas de situação e a mensagem "informe seu nome".

## 7. Os sinais de comportamento (fase 2, no mesmo desenho)

A janela passa a registrar, **dentro da própria linha do tempo** (relatório **1.5**), novos tipos de evento. Os nomes finais são do construtor; o conteúdo é este:

| Sinal | Para que serve |
|---|---|
| Janela escondida na bandeja / janela trazida de volta | Separar "esqueceu escondida" de "ficou olhando" e medir quanto tempo o atendimento ficou pausado |
| Estado ao expirar por inatividade (aberta ou escondida) | O motivo estruturado do abandono, no lugar do texto fixo de hoje |
| Tempo em cada tela do cliente | Onde a pessoa demora |
| Cartão escolhido na tela "Com o que eu posso ajudar?" e uso de "Escolher outra ajuda" | Quais ajudas a pessoa procura |
| **Visita sem atendimento:** abriu a janela e fechou sem iniciar | O topo do funil, hoje invisível |

- A **visita sem atendimento** não tem relatório completo: é um registro mínimo ("abriu, escolheu ou não, fechou") enviado pela mesma caixa de saída e pela mesma chave. Isso exige uma rota nova na ingestão. **É a parte que mais mexe no que se coleta**, por isso o `SECURITY.md` é atualizado antes.
- Nada que identifique a pessoa ou o conteúdo da máquina entra. Só tempos, nomes de telas e escolhas dentro do atendimento.
- Enquanto a fase 2 não existir, o painel mostra "ainda não coletado" nesses lugares. Quando o relatório 1.5 chegar, as mesmas telas passam a mostrar os números, sem mudar de estrutura.

## 8. Como o `JourneyAnalyzer` calcula (fase 1)

Entrada: os relatórios do período (a lista de `DiagnosticReport` com a `origin`, o resultado e a linha do tempo). Saída: os objetos que as três telas de análise mostram. Sem banco, sem relógio, sem HTTP: só dados em memória, por isso é testado com linhas do tempo montadas à mão.

Definições (todas só com o que a linha do tempo de hoje já tem):

- **Passo** = um par `StepStarted` / `StepFinished` com a mesma chave `step`. *Chegaram* = atendimentos com `StepStarted` dele. *Seguiram* = os que tiveram um evento posterior à sua conclusão. *Pararam aqui* = os cujo último acontecimento significativo (ignorando `Narration` e `TechnicalNote`) antes de `Interrupted` ou do cancelamento está dentro dele.
- **Tempo do passo** = horário do `StepFinished` menos o do `StepStarted`. **Tempo de resposta** = horário do `Answer` menos o da `Question` anterior. Sempre mediana, com o tamanho da amostra.
- **Pergunta** = identificada por `data.type` (`confirm`, `choose`, `physical`, `resolved`) e pelo texto. A resposta vem de `data.answer`.
- **Parou em** = o passo ou a pergunta em aberto no último evento antes do `Interrupted` ou do `Cancelou`.
- **Base da conclusão** = `closing.basis` (resposta do usuário, leitura objetiva, nada a conferir).
- Relatório sem `timeline` (versão anterior à 1.4): conta nos totais por destino, mas não entra em nada que dependa de passo, e a tela diz quantos ficaram de fora.

Frases de "Merece atenção" (primeira versão, todas por regra):
1. Causa com 3 ou mais atendimentos e nenhum resolvido.
2. Passo onde pararam 3 ou mais atendimentos no período.
3. Pergunta com mediana de resposta muito acima das demais do mesmo tipo, só com 5 ou mais respostas (a regra apenas aponta; não diz o motivo).
4. Equipamento com 2 ou mais reincidências em 30 dias.
5. Driver diferente do homologado associado a atendimentos não resolvidos (a frase diz "associado", nunca "causa").

## 9. A API

Rotas novas de leitura, só `GET`, no padrão Controllers do projeto, com `de`, `ate` e `demo`:

- `/api/analise/visao-geral`: manchete, destinos, reação das pessoas, base das conclusões e frases de atenção.
- `/api/analise/jornada`: passos, perguntas, onde pararam.
- `/api/analise/resolucao`: causas, ações, equipamentos.

A lista e a ficha continuam em `/api/chamados` (a rota não muda, só o nome na tela), com o filtro novo `destino` e os filtros `parouEm` e `resposta`, e o **comentário do usuário** passa a vir na ficha e nas linhas que o têm. Os tipos TypeScript continuam gerados da API (`npm run api:tipos`). O resumo antigo (`/api/chamados/resumo`) pode ser removido quando a Visão geral o substituir.

## 10. Decisões minhas (para o autor conferir)

1. **Quatro seções** (Visão geral, Jornada, Resolução, Atendimentos), em vez de uma tela única.
2. **Destino derivado só do resultado da automação**, com Abandonado e Falhou separados de "Encaminhado ao suporte".
3. **A rota `/chamados` vira `/atendimentos`** (com redirecionamento) e a tela troca "chamado" por "atendimento", porque o painel registra a automação, não um chamado de suporte.
4. **Menos de 5 atendimentos no recorte: só contagens**, sem mediana.
5. **Sem média de nota solta**: distribuição por nota e "X de Y avaliaram".
6. **As cinco regras de "Merece atenção"** da seção 8 e os limites (3 e 5).
7. **Mudança consciente de regra** na fase 2: o `SECURITY.md` passa a permitir tempos e navegação dentro do atendimento e a visita sem atendimento.
8. **A fase 1 não toca a janela**: a análise nasce com o que a linha do tempo 1.4 já tem.
9. **O código de suporte do servidor fica**; só a tela deixa de usá-lo.
10. **O seeder de demonstração** passa a gerar jornadas mais variadas (desistência em pontos diferentes, perguntas com respostas diferentes), para o painel não nascer vazio nas apresentações.

## 11. Fases

| Fase | Entrega | Critério de pronto |
|---|---|---|
| **1. Análise com o que existe** | `JourneyAnalyzer` + rotas `/api/analise/*`; barra de topo com período e Real/Demonstração; as quatro seções; destino no lugar da situação de suporte; ficha com tempos; voltar preservando filtro; seção de suporte escondida; seeder com jornadas variadas; tipos gerados | Testes do analisador com linhas do tempo falsas (incluindo relatório 1.3 sem timeline, abandono, cancelamento, pedido físico); testes do painel; `dotnet build` sem avisos; conferência visual das quatro seções com o seeder |
| **2. Sinais de comportamento** | Relatório 1.5; sinais da seção 7 na janela; visita sem atendimento (rota de ingestão); painel acende os lugares reservados; `SECURITY.md` atualizado antes | Testes do que a janela grava; abandono com janela aberta e escondida distinguidos nos testes; relatório 1.4 continua lendo; painel mostra "ainda não coletado" para relatórios antigos |

## 12. O que fica para quem for construir

- Nomes das rotas e dos DTOs, organização das pastas do painel, a biblioteca de barras dentro das tabelas (com o que já existe).
- Os nomes finais dos eventos novos da fase 2 e o formato do registro de visita.
- Como medir o "seguiram" quando um passo é pulado por uma condição do fluxo.
- Textos exatos das frases de atenção e das legendas.
- Se a Visão geral mantém ou não a série por dia.
- Desempenho: a abordagem A é a escolha para o volume atual; o limite em que ela deixa de servir não foi medido.
