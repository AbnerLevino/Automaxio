# Boas-vindas e escolha da ajuda na janela (design curto)

Data: 2026-11-24 · Projeto: `Host.Desktop` (WPF) · Tamanho: mudança pequena (só camada visual da janela)

## Intenção
Hoje a janela abre direto na conversa, com um único botão ("Impressora não imprime") no rodapé. O autor quer uma
entrada de verdade: apresentar o Automaxion antes de qualquer coisa e, depois, deixar a pessoa escolher com o que
precisa de ajuda. Hoje só existe "Impressora não imprime", mas virão outras (ex.: instalar driver), e a tela de
escolha é onde elas vão morar.

## O que muda
Três telas em sequência, na mesma janela (tema escuro com a aurora atrás de todas):

1. **Boas-vindas** (ao abrir): sem cabeçalho nem rodapé. No centro, o ícone do Automaxion grande em círculo azul,
   o nome e uma descrição curta ("Assistente de impressão. Eu verifico o que está acontecendo e só altero algo com a
   sua confirmação."), e o botão principal **Iniciar verificação**.
2. **Escolha da ajuda**: cabeçalho de hoje; título "Com o que eu posso ajudar?" e um cartão de vidro escuro por opção,
   clicável inteiro (ícone, título, uma linha explicando). Hoje: só **Impressora não imprime**.
3. **Conversa** (a tela de hoje): clicar no cartão já começa o atendimento; a escolha aparece como fala do usuário.
   O botão do rodapé deixa de ser "Impressora não imprime" e vira **Escolher outra ajuda** (volta à tela 2),
   desabilitado enquanto o atendimento roda, como hoje.

**Quadro "O que estou vendo"**: só um pouco mais de respiro. Continua em pílulas, do mesmo tamanho, e o quadro não
cresce de forma notável: alguns pixels a mais entre as pílulas (lado e linha) e entre as pílulas e a barra.

## Abordagens consideradas
- **A. "Iniciar verificação" só abre a tela de hoje** (o usuário ainda clica em "Impressora não imprime" na conversa):
  dois cliques para a mesma coisa.
- **B. Iniciar → tela de escolha → o cartão escolhido já começa o atendimento** (**escolhida pelo autor**): cada
  clique avança; a tela de escolha comporta as opções futuras.

## Não objetivos / anti-objetivos
- Nada muda no fluxo de diagnóstico (`Diagnostics.Printing`), no relatório nem no painel: só a janela.
- A tela de escolha não mostra diagnóstico adiantado (o painel/janela nunca mostra o que a automação não coletou).
- O quadro não pode crescer a ponto de esconder as mensagens.

## Decisões do Claude (o autor pode corrigir)
- Ao fim do atendimento a janela continua na conversa; volta às boas-vindas só quando é aberta de novo.
- No modo demonstração, o selo "Demonstração" aparece também nas boas-vindas.
- As animações de troca de tela seguem o `Motion` (respeitam "reduzir animações" do Windows).
- As opções da tela 2 ficam numa lista no código da janela (título, descrição, ícone, ação), para a próxima opção
  entrar sem mexer no desenho.

## Em aberto
- Opções futuras aparecem na tela 2 como cartões apagados "em breve", ou só quando estiverem prontas?
