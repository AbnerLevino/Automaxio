# Driver embutido no exe único (2026-12-30)

## Problema
O exe único "sempre administrador" (`-p:AutomaxionAdmin=true`) é o formato pedido para o AnyDesk: um arquivo, dois cliques,
um aviso do Windows. Mas a instalação do driver procura o pacote em `drivers\` **ao lado do executor** e só aceita essa pasta
se ela for protegida (`ExecutableTrust`). Um exe solto na área de trabalho do cliente não tem a pasta, e a ação termina em
"pacote ausente" (código 23).

## Decisão
O pacote vai **dentro do exe** e é extraído só na hora de instalar, para uma pasta temporária protegida, apagada no fim.

1. **Embutir, só no exe publicado de propósito.** `-p:AutomaxionDrivers=<pasta>` (a pasta com `argox-os-214-plus\...`)
   inclui cada arquivo como recurso do `Host.Desktop`, com o nome `drivers/<pasta do modelo>/<caminho relativo>`. Sem a
   propriedade, nada muda (compilação comum, testes, `dotnet run`). Os ~95 MB do pacote **não vão para o git**.
2. **Onde o executor procura, em ordem:** (a) `drivers\` ao lado do executor, como hoje (versão em pasta e `Host.Elevated`);
   (b) se não existir, o pacote embutido no exe. Nenhum dos dois = código 23, como hoje.
3. **Extração protegida**, só dentro do processo já elevado e só para a ação pedida (só a pasta daquele modelo):
   - pasta nova `%ProgramData%\Automaxion-driver-<guid>`, criada **já com permissão fixa** (Sistema e Administradores,
     herança desligada). O `ProgramData` dá escrita a Usuários nas subpastas por herança; por isso a permissão é explícita.
   - se a pasta já existir, recusa (nome aleatório; ninguém consegue preparar a pasta antes). Depois de criar, confere que o
     dono é Administradores ou Sistema.
   - cada arquivo é gravado com "criar novo" (nunca sobrescreve) e só com caminho relativo simples (sem `..`, sem raiz).
4. **Daí em diante, o caminho de sempre:** `ExecutableTrust` no `.inf` e no `.cat`, assinatura do `.cat` com o signatário
   exato do catálogo, `pnputil`, fila na mesma aprovação.
5. **Limpeza:** a pasta é apagada no fim, dando certo ou não (`finally`). O `pnputil` já copiou o pacote para o repositório
   de drivers do Windows; a fila usa de lá. Se a limpeza falhar, o resultado da ação não muda, e a pasta fica protegida.

## O que não muda
Lista fixa de ações, catálogo embutido decidindo o que instalar, assinatura obrigatória, conferência relendo o Windows,
relatório 1.4. A versão em pasta (`Program Files\Automaxion\drivers`) continua funcionando igual.

## Custo e limites
- Exe de ~76 MB passa a algo entre 110 e 140 MB (medir no publish). Cada marca nova soma o pacote dela.
- Só vale no exe que já roda como administrador (in-process). O `Host.Elevated` separado continua lendo só a pasta.
- Assinatura do próprio exe continua inexistente (`SECURITY.md`).

## Testes
- Unidade: extração para pasta falsa (caminhos `..`/raiz recusados, pasta existente recusada, limpeza no erro), ordem
  pasta-ao-lado → embutido → código 23, e o executor usando a pasta extraída.
- Real: remover a Argox, abrir o exe único na área de trabalho, instalar, conferir que a pasta temporária sumiu, imprimir.
