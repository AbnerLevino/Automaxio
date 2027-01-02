# Teste guiado: reinstalar o driver da Argox pelo Automaxion e imprimir a página de teste

Roteiro definido pelo autor em 2026-12-23. A Argox JÁ foi removida antes deste teste: não remover mais nada.
O papel do Claude é observar cada etapa e procurar erros. O andamento fica em [`diario.md`](diario.md).

## Regras
- Um passo por vez: dizer o que vai fazer e o que espera, comparar com o resultado e esperar o "continue".
- Leituras o Claude roda. Para administrador: um `.ps1` pequeno nesta pasta, que grave a saída num `.txt`,
  explicado antes, com a linha para o autor rodar. Quando o autor disser "rodei", o Claude lê o arquivo.
- O que só aparece na tela ou no papel, o Claude pergunta. Não tocar em outras impressoras.
- Não consertar nada durante o teste. Anotar tudo no `diario.md`.

## 1. Ponto de partida (só leitura)
- Confirmar que não há fila, driver no spooler nem pacote da Argox. Se sobrou algo, PARAR.
- O computador ou o spooler reiniciou DEPOIS da remoção? Se não, pedir para reiniciar o computador e retomar
  pelo `diario.md`. No teste anterior isso não foi feito e pode ter causado o aviso "driver não está instalado"
  nas Propriedades.
- Conferir o pacote em `C:\Program Files\Automaxion\drivers\argox-os-214-plus`: 21 arquivos e assinatura válida
  da Seagull. Comparar com o backup.
- Anotar o `SearchOrderConfig`. Precisa estar em 0 para o Windows não instalar sozinho.

## 2. A página de teste já foi corrigida?
- A versão antiga usa `Win32_Printer.PrintTestPage`, que devolve 5 (acesso negado).
- Ver se o código já usa `PrintDocument` e se a cópia em Program Files é a versão nova.
- Se não for, avisar e corrigir ANTES do teste: `PrintDocument`, usuário comum, papel padrão da fila, UMA
  etiqueta. Rodar a suíte completa. Sem pacote novo e sem push. Depois passar o script para atualizar a cópia
  em Program Files.

## 3. Preparar a observação
- Script de administrador: ligar o log `Microsoft-Windows-PrintService/Operational`.
- Monitor em segundo plano, só leitura: a cada 2 segundos, registrar com horário as mudanças em fila, driver,
  dispositivo USBPRINT, trabalhos de impressão e início do spooler.

## 4. Instalar
- Pedir para ligar a Argox. Confirmar: dispositivo presente, sem fila.
- O autor abre a janela real pelo Explorer, escolhe "Impressora não imprime", a Argox, e aprova a instalação.
  Perguntar o que apareceu em cada tela.
- Assim que terminar, ler: fila, porta, driver, arquivos, `setupapi.dev.log` e os logs do PrintService.
  Repetir após 1 minuto. Procurar qualquer erro, mesmo com a janela dizendo ok.
- Pedir para abrir as Propriedades e dizer se o aviso apareceu.

## 5. Página de teste
- O autor pede a página pela janela. Conferir se o trabalho entrou na fila, se deu erro e o que o relatório
  registrou. Perguntar se a etiqueta saiu, quantas e se está legível.

## 6. Só se a página não sair (um por vez, parar no que explicar)
- a) O que a ação registrou: erro, acesso negado ou enviado?
- b) `"Teste" | Out-Printer` na Argox. Se sair, o defeito é do Automaxion.
- c) `rundll32 printui.dll,PrintUIEntry /k /n "<fila>"`. Se só este sair, o problema está em como o programa imprime.
- d) Se nenhum sair: porta da fila × porta do dispositivo, fila pausada ou offline, papel, luz de erro na
  impressora. Só depois, com o ok do autor, reiniciar o spooler e repetir b.
- Dizer a causa com a evidência e propor a correção. Esperar o "pode".

## 7. Encerrar, mesmo se falhar
- Parar o monitor, voltar o log Operational ao estado anterior e o `SearchOrderConfig` para 1.
- Resumo em tabela: etapa, o que a janela disse, o que o Windows mostrou, passou ou falhou. Listar também o que
  não foi testado.

## Critério de aprovação
Aprovado só se a etiqueta sair pela janela do Automaxion, as Propriedades abrirem sem aviso e a janela não disser
nada que o Windows desminta.
