# Vídeo de demonstração e post no LinkedIn (rascunho, 2026-12-18)

Nada aqui foi publicado. Antes de postar, **confirme com a Data System** (gestor/Caio) se o projeto pode ser divulgado:
ele usa o contexto da empresa e pode virar processo oficial. Mostre só dados de demonstração.

## Preparar o ambiente (10 minutos)

```powershell
# terminal 1: painel em porta livre
$env:Painel__HttpPort = "5181"; $env:Painel__HttpsPort = "7181"
dotnet run --project Server.Api

# terminal 2: dados de demonstração (14 dias, semente fixa: não duplica)
dotnet run --project Tools.DemoSeeder -- --servidor http://localhost:5181

# terminal 3: a janela com dados falsos, enviando para o painel
$env:AUTOMAXION_SERVIDOR = "http://localhost:5181"
$env:AUTOMAXION_CLIENTE = "LOJA-TESTE"
$env:AUTOMAXION_CHAVE = "dev-chave-loja-teste"
dotnet run --project Host.Desktop -- --demo pausada
```

Abra o painel em `http://localhost:5181/?demo=true` (só demonstração). Feche abas, notificações e qualquer janela com dado real.

## Roteiro (cerca de 2 minutos)

| Tempo | Tela | O que mostrar e dizer |
|---|---|---|
| 0:00 | Janela, boas-vindas | "Quando a impressora para de imprimir, o cliente liga para o suporte. Aqui, ele abre este assistente." Mostrar o selo **Demonstração**. |
| 0:15 | Janela, escolha da ajuda | "Com o que eu posso ajudar?" Clicar em **Impressora não imprime**. |
| 0:25 | Janela, conversa | O assistente verifica o serviço de impressão, as filas, a porta, o driver. "Ele só lê o computador. Nada muda sem a confirmação." |
| 0:50 | Janela, confirmação | A pergunta "Posso retomar a impressora?", com os avisos em linhas separadas. Clicar em **Sim, pode fazer**. |
| 1:05 | Janela, fechamento | "Resolvido", a página de teste, a avaliação por estrelas. |
| 1:20 | Painel, Visão geral | O atendimento chegou **em tempo real**. "Quantos foram resolvidos sozinhos, quantos foram para o suporte, e o comparativo com o período anterior." |
| 1:40 | Painel, Jornada | "Onde as pessoas travam: cada passo, quantos chegaram e quantos pararam." |
| 1:55 | Painel, Resolução | O bloco **O que automatizar a seguir**: "o painel mostra o que a automação ainda não sabe corrigir." |
| 2:10 | Painel, Atendimentos | **Exportar CSV**. Fechar com o nome do projeto. |

Dicas: grave a janela e o painel lado a lado; deixe o ritmo natural da conversa (é parte do charme); evite mostrar o terminal.

**Dúvida em aberto:** "a etiqueta" do vídeo. Se for a impressora de etiquetas (categoria Etiqueta do catálogo), falta um cenário
de demonstração com esse modelo; se for o selo "Demonstração", já aparece nas duas telas.

## Rascunho do post

> Passei um tempo trabalhando num projeto de aprendiz no suporte e queria compartilhar o que saiu dele.
>
> Quando a impressora de um cliente para de imprimir, o atendimento costuma ser uma sequência de perguntas e verificações
> repetidas. Montei um assistente em C# (WPF) que faz essa sequência sozinho: lê o estado do Windows, descobre a causa
> provável, e só corrige com a confirmação da pessoa. Depois conferiu de novo, de forma independente, antes de dizer que resolveu.
>
> Do outro lado, um painel web (ASP.NET Core + React) recebe o laudo de cada atendimento e mostra onde as pessoas travam,
> o que a automação resolve e, principalmente, o que ela ainda não resolve.
>
> Três coisas que aprendi:
> 1. Um sistema que se diz resolvido sem conferir é pior que nenhum: o relatório registra se a conclusão veio da leitura do computador ou da palavra do usuário.
> 2. Medir antes de otimizar: uma consulta do painel levava 1,6 s com 4 mil atendimentos; o culpado era um cálculo quadrático, e agora leva 0,25 s.
> 3. Mostrar o que **não** foi coletado, em vez de um zero que parece dado.
>
> Ainda faltam várias correções para a automação fazer sozinha, e o painel já aponta por onde começar.
>
> Veja o vídeo de demonstração (dados fictícios). Feedback é bem-vindo.
>
> #csharp #dotnet #automação #suporte #aprendizado

Ajuste o texto ao seu jeito. Os números do post (1,6 s e 0,25 s) vêm da medição feita em 2026-12-18 com 4 mil atendimentos de teste.
