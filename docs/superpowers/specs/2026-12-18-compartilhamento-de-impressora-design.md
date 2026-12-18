# Compartilhamento de impressora: desenho da versão 1 (curto)

Data: 2026-12-18 · Estado: **em construção** (o autor pediu para começar a codar; o desenho foi acertado em conversa e fica registrado aqui) · Porte: projeto, em fases

## 1. Intenção e porquê
Compartilhar uma impressora (ex.: térmica USB num PC) com outros PCs do Windows sempre dá erro, e o técnico gasta tempo lembrando e digitando, no PowerShell, uma lista de permissões que muda de máquina para máquina. A automação passa a conhecer essa lista, na ordem certa, e a seguir sozinha até a impressora conectar. **Meta: reduzir o tempo gasto nesses atendimentos.**
Versão 1: **ferramenta interna do suporte** (o exe é colocado na máquina durante o atendimento, via AnyDesk). O USE vem depois, e a v1 deixa o terreno aberto para ele e para o "cérebro".

## 2. Objetivos, não-objetivos, antiobjetivos
**Objetivos:** (a) janela do **servidor** (quem tem a impressora): escolher a impressora, ligar o compartilhamento, mostrar nome/IP/nome do compartilhamento; (b) janela do **cliente**: digitar `\\nome` ou IP, tentar conectar, tratar os erros e fechar com página de teste; (c) cada comando tem um **"Ver mais"** (o que faz, por que agora, o que reduz, como desfazer, equivalente técnico); (d) registrar tudo, desde o primeiro atendimento, para o cérebro aprender depois.
**Não-objetivos (v1):** painel recebendo esses atendimentos pela rede, aprendizado automático, assinatura do exe, integração com o USE, servidor mudado remotamente pelo cliente.
**Antiobjetivos:** a automação ver ou guardar senha; executar texto livre (a inteligência escolhe a sequência, nunca escreve o comando); deixar proteção reduzida sem registro e sem "Restaurar proteções"; um passo que reduz proteção ser promovido por estatística sem o autor aprovar.

## 3. Restrições
- Português do Brasil; sem PowerShell como motor (registro, SMB via WMI/COM, credenciais e contas pelas APIs do Windows); dependência nova só com autorização; teste só é "aprovado" se rodou.
- Relatório continua 1.4: as tentativas vão como `TechnicalNote` com `Data` estruturado (um tipo de evento novo faria servidores antigos recusarem o relatório).
- **Sempre administrador** (decisão do autor): o exe pede o UAC uma vez ao abrir. Muda o modelo do `docs/SECURITY.md` (atualizar antes de ligar a elevação permanente).

## 4. Abordagens consideradas
| | |
|---|---|
| **A (escolhida)** | Duas rodadas dirigidas (comando do erro) e, se ainda falhar, o pacote completo, tentando após cada passo. Tabela fixa, versionada, escrita pelo autor |
| B | Pacote completo logo na primeira rodada: mais rápido, mas reduz proteção sem necessidade e o painel nunca aprende o que resolveu |
| C | "Cérebro" escolhendo a ordem a partir dos atendimentos anteriores: exige a janela ler do servidor (canal novo) e começa sem dados |
Escolha do autor: **A, com o terreno do C pronto**: (1) registro estruturado de cada tentativa, (2) tabela de conhecimento como dado versionado, (3) ponto de troca `INextStepPolicy`. O painel de estatísticas e a revisão da tabela pelo autor vêm depois.

## 5. O que foi decidido
- Duas janelas (servidor e cliente), um cartão para cada. O servidor é preparado uma vez; N clientes se conectam depois.
- Ciclo do cliente: tenta → erro 1 → passos do erro 1 → tenta → erro 2 → passos do erro 2 → tenta → se ainda falhar, **pacote** (uma confirmação listando tudo; um passo por vez; tenta após cada um; para ao conectar). Erro que a tabela não conhece vai direto ao pacote.
- Registro de cada tentativa: número, fase, **código numérico** do erro (nunca o texto), passos aplicados, resultado, versão da tabela. Contexto: versão do Windows do cliente, tipo do alvo (nome ou IP), **nome** do servidor (nunca o IP, a conta nem a senha).
- Cada mudança guarda o valor anterior (diário local) para "Restaurar proteções".
- Relatório fica local na v1 (caixa de saída + copiar); a importação no painel vem depois.
- A conta de compartilhamento é **comum, com senha gerada**, nunca administrador com senha fixa.
- Testes: rede falsa (erros injetados) para o ciclo e para o vídeo; o comportamento real só se confirma em duas instalações do Windows.

## 6. Fases
1. **Núcleo sem Windows:** tabela, política, ciclo, registro (com testes). ← começou em 2026-12-18
2. Janela do servidor (compartilhar + cartão com nome/IP).
3. Janela do cliente: sensor (verificações e tentativa) e as ações do Windows, uma por vez.
4. Pacote, diário e "Restaurar proteções"; exe único com `requireAdministrator`.
5. Painel: tentativas na ficha e estatística "erro × ação"; importação de relatórios.

## 7. O que fica para quem for construir
Confirmar cada chave do registro e cada código de erro no ensaio real (a tabela inicial vem dos comandos que o autor usou à mão e é **semente, não verdade**); como a conexão é por usuário (impressora e credencial), se o administrador que aprovou o UAC for outra conta que a do cliente; comportamento de antivírus/EDR com o exe sem assinatura; textos finais do "Ver mais".
