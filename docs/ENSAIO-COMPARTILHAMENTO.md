# Roteiro do ensaio do compartilhamento (duas máquinas Windows)

Nada do código Windows do compartilhamento rodou em máquina real. Use computadores de teste, nunca de cliente.

## 0. Antes, na máquina de desenvolvimento (Windows)

```powershell
git pull
dotnet build
dotnet test        # no Fedora o projeto Tests não roda: esta é a primeira execução completa
dotnet publish Host.Desktop -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:AutomaxionAdmin=true
```

Antes das máquinas reais, ver a janela com dados falsos: `dotnet run --project Host.Desktop -- --demo compartilhar-conecta` (e os demais cenários listados no `CLAUDE.md`).

## 1. O que anotar de cada máquina
Edição e build do Windows, rede (cabo ou Wi-Fi), antivírus. Ideal: uma combinação com cliente 24H2 Pro e outra com Windows 10.

## 2. Coletar o estado (nas duas, PowerShell como administrador)
`tools\ensaio\coletar-estado.ps1 -Momento antes` (depois repetir com `-Momento depois` e `-Momento restaurado`).

## 3. O botão manual (uma vez, no servidor)
Coletar `antes-do-botao`, clicar em "Desativar compartilhamento protegido por senha", coletar `depois-do-botao`, voltar.
Comparar `secedit.inf` e `registro.txt`: o botão muda só o `forceguest`?

## 4. Cenários

| # | Cenário | Esperado | Resultado |
|---|---|---|---|
| 1 | Servidor sem senha, do zero | verificação passa, sai o cartão com código | |
| 2 | Cliente cola o código | conecta; página de teste sai | |
| 3 | Cliente com o K0 recusado | conecta mesmo assim? (se sim, rever se o K0 é necessário) | |
| 4 | Cliente 24H2 Pro, servidor sem senha | bloqueio de Convidado; **anotar o código exato** | |
| 5 | Servidor modo conta, do zero | cartão separado com a senha; cliente pede só a senha | |
| 6 | Senha errada de propósito | erro anotado; o programa não mexe no servidor | |
| 7 | Impressora descompartilhada no servidor | cliente só orienta; "Tentar de novo" funciona depois de reaplicar | |
| 8 | Spooler parado no servidor | orienta; "Reaplicar preparo" religa | |
| 9 | Servidor desligado | porta 445 não responde; cancelar não altera nada no cliente | |
| 10 | Restaurar proteções nas duas | estado "restaurado" igual ao "antes" | |

## 5. Confirmar (perguntas abertas do catálogo)
- Cada `effect`: vale na hora, ou só depois de reiniciar o spooler ou o serviço Servidor?
- O serviço Servidor reinicia pelo programa, ou há dependentes que impedem?
- As regras do firewall cobrem a porta 135 e as portas do spooler (erro 0x709)?
- O Windows aceita a credencial guardada com o nome e com o IP?
- A edição (`EditionID`) lida confere com a real; a detecção de domínio e de notebook acerta?
- Se quem aprovou o UAC for outra conta, a impressora aparece para o usuário do cliente?

Anotar todo código de erro novo: ele entra no `knowledge.json`.

## 6. Com uma máquina só (Windows 11)
Dá para fazer: `dotnet test`; todas as demonstrações; o preparo real do servidor (cenários 1 e 5), coletando o estado antes, depois e após restaurar; o "Histórico" (cenário 10 para esse lado).
Fica para a empresa: tudo que depende de um cliente (2 a 9).
**Atenção:** o preparo do servidor reduz proteções de verdade. Desfaça pelo Histórico no fim e compare o estado; não faça em computador em domínio nem em rede pública.
