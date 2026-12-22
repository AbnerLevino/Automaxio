# Roteiro do ensaio do compartilhamento (duas máquinas Windows)

O lado servidor já rodou numa máquina real (sessão 1, ver **Resultados** no fim); o lado cliente ainda não. Use computadores de teste, nunca de cliente.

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
| 1 | Servidor sem senha, do zero | verificação passa, sai o cartão com código | **2026-12-18: passou** (ver Resultados) |
| 2 | Cliente cola o código | conecta; página de teste sai | |
| 3 | Cliente com o K0 recusado | conecta mesmo assim? (se sim, rever se o K0 é necessário) | |
| 4 | Cliente 24H2 Pro, servidor sem senha | bloqueio de Convidado; **anotar o código exato** | |
| 5 | Servidor modo conta, do zero | cartão separado com a senha; cliente pede só a senha | 2026-12-18: incompleto (conta criada; janela fechada antes do cartão) |
| 6 | Senha errada de propósito | erro anotado; o programa não mexe no servidor | |
| 7 | Impressora descompartilhada no servidor | cliente só orienta; "Tentar de novo" funciona depois de reaplicar | |
| 8 | Spooler parado no servidor | orienta; "Reaplicar preparo" religa | |
| 9 | Servidor desligado | porta 445 não responde; cancelar não altera nada no cliente | |
| 10 | Restaurar proteções nas duas | estado "restaurado" igual ao "antes" | 2026-12-18, lado servidor: 12/12 desfeitas; registro e contas idênticos; **firewall diferente** (ver Resultados) |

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

## Resultados

### Sessão 1 (2026-12-18): uma máquina, Windows 11 Pro build 26300
Máquina fora de domínio, Ethernet em rede Privada. O Radmin VPN (perfil Público) foi desligado antes, porque o preparo abre o compartilhamento em todos os perfis. Janela rodando como administrador (build Debug).

**Antes de tudo:** `dotnet test` deu 743/743 em `Tests` e 135/135 em `Server.Tests`. Três testes do catálogo falhavam só no Windows (CRLF do `core.autocrlf`); corrigido no teste.

**Primeira tentativa: falhou, e o motivo é um achado.** A máquina só tinha filas virtuais. Ao compartilhar a Microsoft Print to PDF, a janela mostrou "A ação não foi concluída: Failed: Falha genérica". Investigação:
- O log `Microsoft-Windows-WMI-Activity/Operational` mostra o `PutInstance` em `Win32_Printer` devolvendo `0x80041001` (WBEM_E_FAILED), com a janela elevada.
- `Set-Printer` (MSFT_Printer) devolve `HRESULT 0x80070BCE`, e o `SetPrinter` do winspool, **erro 3022, "A impressora especificada não pode ser compartilhada"** (ERROR_PRINTER_NOT_SHAREABLE). O XPS Document Writer deu o mesmo erro.
- Conclusão: o Windows não deixa compartilhar essas filas virtuais, e o `Win32_Printer.Put()` esconde o código real. Nada mudou na máquina e o diário ficou vazio (correto).
- A fazer: trocar o `Put()` por `MSFT_Printer` ou winspool (para ler o código), incluir `0xBCE` no `knowledge.json` com uma mensagem clara e avisar ou filtrar essas filas na lista do servidor.

**Fila de teste.** Criada a fila "Automaxion Teste" com o driver embutido *Generic / Text Only* na porta `nul:` (o que se imprime nela some). Remover no fim do ensaio.

**Cenário 1 (sem senha): passou.** O código `AMX1:` saiu com computador, IP da placa ativa (192.168.1.108; o Radmin ficou de fora), nome `Elgin`, modo `no-password`, build e edição certos. Diferenças `antes` × `depois` medidas pelo `coletar-estado.ps1`:
- `forceguest` 0 → 1 e secedit `EnableGuestAccount` 0 → 1 (se o botão manual do Windows muda só o `forceguest` continua em aberto: seção 3);
- `RpcProtocols = 7` e `RpcAuthnLevelPrivacyEnabled = 0` criados (não existiam);
- FDResPub, SSDPSRV, upnphost e fdPHost de Manual para Automático, rodando (o upnphost estava parado);
- regras dos grupos Descoberta de Rede e Compartilhamento de Arquivo e Impressora ligadas em Domínio, Privado e Público;
- compartilhamento `Elgin` (PrintQueue) e `print$` apareceram.

**Diário (`%ProgramData%\Automaxion\historico-compartilhamento.json`).** Grava só o que mudou de fato: a segunda rodada não regravou firewall, serviços nem impressora, e a assinatura SMB, que já era 0, não gerou entrada. Os valores anteriores estão certos (serviços `3`, `forceguest` 0, Convidado 0, chaves RPC "não existia").

**Cenário 5 (modo conta): incompleto.** A conta `automaxion-print` foi criada (22:34), mas a janela foi fechada para abrir outra antes da verificação e do cartão com a senha. Achado: a janela é de instância única, então não dá para ter uma janela para cada modo.

**Cenário 10 (restaurar), lado servidor.** Desfeitas 12/12 linhas, sem falha, pelo mesmo `SharingRestorer.RestoreAsync` do botão "desfazer tudo" (rodado por um executável descartável, sem a janela). Comparação `restaurado` × `antes`:
- registro, contas e `secedit`: **idênticos**; fila descompartilhada;
- **firewall diferente:** antes, o perfil Público tinha o compartilhamento de arquivos e impressoras ligado (18 regras: SMB, NetBIOS, eco ICMP, spooler RPC). O diário gravou o grupo como `Previous: 0` e, ao desfazer, desligou todas no Público. Ficou mais protegido do que antes, mas não igual. Provável causa: o perfil só conta como ligado quando todas as regras do grupo estão ligadas (a do "Trabalhador do Serviço de Spooler" estava desligada). Também: ligar o grupo fez o Windows separar regras de vários perfis ("Domain, Private") em cópias por perfil. **Correção:** gravar e restaurar o firewall por regra;
- `upnphost` voltou a Manual mas segue rodando (antes, parado); `print$` continua (criado pelo Windows ao compartilhar a primeira fila, inofensivo).

**Estado deixado na máquina:** restaurado (o Público ficou fechado, por decisão do autor). Continua a fila de teste "Automaxion Teste". Próxima sessão: corrigir os achados e refazer o modo conta do zero.
