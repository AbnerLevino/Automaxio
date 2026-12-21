# Conexão da impressora no "Impressora não imprime" (desenho)

Data: 2026-12-21 · Autor: Abner · Estado: **aguardando aprovação** (nada foi construído)

## Intenção e porquê

No atendimento "impressora parou de imprimir" o suporte testa a página de teste e, se não sai, vai conferindo o que há:
a primeira pergunta é **"a impressora está realmente conectada?"**. Hoje a janela não responde isso, e o que sabe
fica escondido. Quem usa isto é o suporte da Data System (o autor e os colegas), em atendimento remoto; o painel
registra o que a automação encontrou.

O que há hoje, lido no código e confirmado numa sonda na máquina do autor (2026-12-21, só leitura):

- As 7 verificações (spooler, estado, fila, dispositivo, padrão, porta, driver) rodam sempre e **continuam**.
- A fila de uma USB desconectada aparece como `WorkOffline = True` (a causa vira "offline", sem o motivo).
- A verificação de dispositivos usa `Win32_PnPEntity`, que só devolve dispositivos **presentes**: o USB ausente é
  **invisível** e o resultado é "nenhum dispositivo com erro".
- O `PortCheck` já classifica a conexão (`PortKind`: USB, TCP/IP, WSD, compartilhada, virtual, sem porta), mas o
  `PrinterCard` da tela não mostra isso, e a ficha do painel só mostra uma palavra de estado ("offline", "nada encontrado").
- Os fatos úteis (porta, endereço, quantos trabalhos) ficam no acordeão "Detalhes técnicos" do painel.
- A sonda achou o que falta: `Get-PnpDevice` devolve também os **não presentes**, com `IsPresent`, `LastArrivalDate` e
  `LastRemovalDate`; o registro (`Enum\USBPRINT\...\Device Parameters`, `PortName`) liga a fila (porta `USB002`) ao
  dispositivo. Os logs **não** servem para "visto por último": `PrintService/Operational` e `DriverFrameworks` estão
  desligados e o `Kernel-PnP/Configuration` não registrou a remoção do dia.

## Objetivos

1. A janela e o painel mostram, por impressora, **como ela está conectada e se está conectada**, com os fatos à frente
   (tabela), em vez de narração e de uma palavra de estado.
2. Dois caminhos por tipo de conexão: **USB** (presente agora, última remoção, ligação fila→dispositivo) e
   **compartilhada** (servidor responde, compartilhamento existe).
3. Uma **hipótese com a base** quando os fatos apontam uma causa (ex.: USB ausente → provável cabo ou impressora
   desligada), para o atendente julgar.
4. Passo 1 do fluxo: **listar as impressoras sem verificar nada**, mostrando o tipo de conexão, e deixar marcar uma ou
   mais; virtuais escondidas atrás de uma caixa "mostrar virtuais".

## Fora do escopo (agora)

Colunas e filtros novos na lista do painel; causa de driver; idade do trabalho mais antigo; leitura de logs de
eventos; filas duplicadas; verificação de **IP direto** e **WSD** (aparecem como "Rede (IP)"/"WSD", **não
verificado**); ligar qualquer log do Windows; ações de correção para a nova causa (é física); aprendizado automático;
troca de banco; exe único.

## O que NÃO pode acontecer (anti-objetivos)

- Concluir "conectada" pela **ausência de erro**. Cada fato tem três estados: **medido ok**, **medido com falha**,
  **não verificado**; "não verificado" nunca aparece como ok.
- Alterar a máquina do cliente (nenhum log ligado, nenhum serviço parado). Tudo é leitura.
- Gravar nome de documento, usuário do Windows, IP da máquina ou qualquer texto livre de evento.
- Quebrar o que já funciona: ações, página de teste, fechamento, relatório 1.4, os 688 + 135 + 64 testes.

## Restrições

- Relatório continua **1.4**; os fatos novos vão na linha do tempo como `TechnicalNote` com `Data` (precedente do
  compartilhamento: `type = connect-attempt`). Aqui, `type = connection-check`. O painel já aceita tipo desconhecido
  pelo nome sem quebrar.
- Pacote novo só com autorização. Acesso ao Windows por API nativa (P/Invoke) sem pacote, ou outro meio que o
  construtor justifique.
- Atualizar `docs/SECURITY.md` **antes** de cada fatia que passa a ler algo novo (dispositivos não presentes e registro
  na fatia 1; tráfego de rede na fatia 3).
- Modo professor: o autor quer escrever a verificação da fatia 1 (mesma forma do `PortCheck`, provedor falso nos
  testes); Claude ensina com o paralelo em Java e revisa.
- Não declarar aprovado sem rodar os testes; a camada Windows nova só vale depois de ensaio em máquina real.

## Abordagens consideradas

- **A. Evoluir o fluxo atual em fatias.** Reaproveita ações, página de teste, fechamento e testes; cada fatia é
  testável. Contra: mover a pergunta de "quais impressoras" para antes das verificações mexe no coração do fluxo.
- **B. Fluxo novo ao lado do antigo.** Sem risco para o atual, mas duplica correção, teste e fechamento, e o painel
  teria de entender dois formatos.
- **C. Só reorganizar a ficha, sem coleta nova.** Rápido, mas não resolve a lacuna (o USB ausente é invisível).

**Escolhida pelo autor: A**, porque a lacuna é de coleta e a A a resolve sem duplicar o que existe.

## Desenho (como o autor decidiu)

Fluxo: abrir → **encontrar** (lista + tipo de conexão, sem testar nada; marcar uma ou mais; virtuais atrás da
caixa) → **verificar** (as 7 de hoje, mais a de conexão por tipo) → **ficha** (fatos à frente) → **hipótese** com a
base → agir como hoje (nada muda sem confirmação) → página de teste → fechamento → relatório.

Fatias, nesta ordem (cada uma testável na janela):

1. **USB.** Verificação de conexão: presente agora, última remoção/chegada, ligação fila→dispositivo. Causa nova
   "o dispositivo USB de 'X' não está presente".
2. **Ficha** na janela e no painel, com o tipo de conexão no `PrinterCard`, e o texto de "nada encontrado" dizendo
   o que **não** foi verificado.
3. **Compartilhada.** Servidor responde e compartilhamento existe (precisa do `SECURITY.md` antes).
4. **Escolha antes** das verificações, com a caixa "mostrar virtuais".

## Minhas decisões (o autor pode recusar)

- A causa de USB ausente tem **confiança confirmada para o fato** (o Windows diz que o dispositivo não está presente)
  e a orientação é só "verifique cabo, energia e porta USB"; a automação **não** afirma que o cabo é a causa.
- "Offline" da mesma fila vira **consequência** dessa causa (como trabalhos parados já são consequência de fila
  pausada), para não aparecerem duas causas para o mesmo fato.
- A nova causa é física: segue o caminho do equipamento (`GuideAsync`: pede a verificação e reconfere), em vez de
  entregar direto ao suporte.
- Esconder virtuais da lista **não** desliga a verificação de impressora padrão: "padrão é virtual" continua
  aparecendo como linha do sistema.
- As 7 verificações do sistema continuam rodando para todas as filas; a seleção decide o alvo da análise e as
  verificações por tipo. O spooler é verificado antes de tudo.
- Fatos novos como `TechnicalNote` com `Data` (relatório 1.4), seguindo o compartilhamento.
- **Quem lê (decidido pelo autor, 2026-12-21):** nesta rodada a janela é lida pelo **atendente**, que faz o
  atendimento junto com a automação: a tabela usa **termos técnicos** (porta `USB002`, presente/ausente, datas de
  chegada e remoção, endereço). Haverá "os dois mundos" (uma visão em linguagem simples para o cliente), mas
  **fica para uma rodada futura** e não entra neste desenho.

## Escolha de impressoras: o que já existe e o que a fatia 4 muda

Os commits `cdefffb` e `56bf1a7` já fazem o "Impressora não imprime" **perguntar sempre quais impressoras analisar**
(uma ou várias, virtuais marcadas, caixas de seleção na janela) **depois** de rodar as verificações
(`GuidedNotPrintingFlow`, passo 1; `CauseAnalyzer.Analyze(snapshot, selecionadas)` restringe o alvo). A fatia 4 é só:
(a) **mover** essa pergunta para antes das verificações por tipo, listando com o tipo de conexão, e (b) esconder as
virtuais atrás da caixa "mostrar virtuais". Os testes do `GuidedNotPrintingFlow` que dependem da ordem serão
reescritos; a pergunta em si não é nova.

## Minhas decisões sobre os casos de borda (o autor pode recusar)

- **Só filas marcadas geram a causa.** Dispositivos USB não presentes **sem fila ligada a eles** (impressoras antigas
  esquecidas, como a de um modelo que o cliente já trocou) são ignorados. Como a escolha já restringe o alvo da
  análise hoje, a fatia 1 não depende da fatia 4: a causa nasce para as filas que o `CauseAnalyzer` considera alvo.
- **"Ausente" não exige `WorkOffline`.** Basta a fila USB estar ligada a um dispositivo com `IsPresent = False`: o
  Windows pode mostrar a fila como pronta mesmo sem o aparelho.
- **Várias impressoras:** uma causa por fila. Mantém a precedência atual do `CauseAnalyzer`: spooler parado (1) e fila
  pausada (2) vêm antes; a nova causa fica no mesmo nível de "offline" (3). A causa principal é a de menor número e,
  empatando, a de nome que vem antes; as outras seguem como achados. Duas USB marcadas, uma ausente e outra presente:
  só a ausente gera causa.
- **A ficha do painel lê só os `TechnicalNote` com `type = connection-check`.** O contrato do relatório (1.4) e a
  lista do painel não mudam nesta rodada.

## Em aberto (o construtor decide, dentro destas pistas)

- A API do Windows para dispositivos **não presentes** e suas datas (CfgMgr32/SetupAPI por P/Invoke, ou outro meio), e
  como ligar a fila ao dispositivo quando há modelos idênticos ou o registro não tem a entrada.
- O que fazer quando a fila é USB mas a ligação não é encontrada: proposta = verificação **não avaliável**, nunca
  "ausente".
- Se o Windows lista as filas com o **spooler parado** (não testado; exigiria parar o serviço).
- Como a janela mostra a tabela (controles WPF), dentro do tema existente.
- Cenários de demonstração (`--demo`) para USB ausente e USB presente, com provedor falso em memória.

## O que já foi verificado e o que não foi

Verificado (sonda, 2026-12-21, esta máquina, USB **ausente**): os fatos da seção "O que há hoje". **Não** verificado:
como a mesma fila aparece com o USB **conectado**; o comportamento com o spooler parado; qualquer código C# novo (a
sonda foi em PowerShell).

**Critério de pronto da fatia 1:** testes com o provedor falso passando **e** ensaio real, **com a impressora USB que
o autor tem para testar**, nos dois estados: conectada (a ligação fila→dispositivo, `IsPresent = True`, status da fila)
e desconectada (a causa aparece, com a última remoção). O resultado do ensaio fica registrado; o que o ensaio mostrar
de diferente da sonda corrige o desenho antes de seguir para a fatia 2. O spooler parado continua sem teste (exigiria
parar o serviço; só com pedido do autor).
