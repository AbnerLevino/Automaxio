# Anexo A — Catálogo de erros e comandos do compartilhamento

Data: 2026-12-18 · Estado: **especificação para o `knowledge.json` v3** (ainda não implementado) · Acompanha o [Anexo B — fluxo](2026-12-18-compartilhamento-anexo-b-fluxo.md) e o [desenho do compartilhamento](2026-12-18-compartilhamento-de-impressora-design.md).

## Como ler

- **Confiança:** `[doc]` confirmado na documentação da Microsoft · `[campo]` relato consistente de técnicos · `[semente]` só a nossa experiência, a validar no ensaio em duas máquinas.
- **Lado:** onde o problema está e onde a correção roda. Erro do lado do **servidor** nunca dispara mudança no cliente: o cliente orienta o técnico a voltar ao servidor.
- **Modo:** `sem senha` (Convidado + proteção por senha desligada) ou `conta` (conta de impressão `automaxion-print` no servidor + credencial guardada no cliente). O modo é **por servidor**: com `forceguest=1`, todo logon de rede vira Convidado, então os dois modos não convivem no mesmo servidor.
- **Compatibilidade:** nenhum id existente some. Passo que muda de comportamento ganha id novo; o antigo fica documentado e fora dos pacotes.

## Achados que mudaram o desenho

1. **Convidado e assinatura SMB andam juntos.** No Windows 11 24H2 e no Windows Server 2025 em diante, as conexões SMB de entrada e de saída precisam ser assinadas por padrão. Se o cliente exige assinatura, o Windows nem tenta o Convidado. Ligar só o "aceitar convidado" não resolve. `[doc]`
2. **A exigência vale nos dois sentidos no 24H2 Pro, Enterprise e Education; a Home não exige.** Um **servidor** 24H2 Pro em modo sem senha pode precisar desligar a exigência de assinatura de entrada (passo novo). `[doc]`
3. **O bloqueio de Convidado pode aparecer como "caminho de rede não encontrado".** `[doc]`
4. **As chaves de RPC estavam no lado errado.** `RpcAuthnLevelPrivacyEnabled=0` é do **servidor**. `RpcProtocols=7` é do servidor (aceitar pipes nomeados e TCP). `RpcUseNamedPipeProtocol=1` é do cliente. O padrão é TCP nos dois lados, então o ajuste do cliente só funciona se o servidor já tiver sido preparado. `[doc]`
5. **`forceguest`:** no modo "Somente Convidado", todo logon de conta local pela rede vira Convidado. Se a conta Convidado estiver desligada nesse modo, os logons SMB falham. `[doc]`
6. **`0xBCB`:** o código significa "driver precisa ser baixado". Desde agosto de 2021, instalar driver por Point and Print exige administrador `[doc]`, e o nosso exe já roda elevado. Em impressoras térmicas há casos de driver sem catálogo válido, e aí a saída é instalar o driver à mão. `[campo]`

## Erros

### 0x00000035 (53) — "O caminho de rede não foi encontrado"
- **Lado:** servidor/rede, exceto o caso especial.
- **Sensor:** sondagem (o nome resolve? a 445 responde?) + modo do código de conexão + edição/build do cliente.
- **Causas, em ordem:**
  1. O nome não resolve. `[campo]`
  2. A porta 445 está fechada no servidor (firewall ou serviço Servidor/LanmanServer). `[campo]`
  3. O servidor está em outra rede ou desligado. `[campo]`
  4. **Caso especial:** o nome resolve, a 445 está aberta, o modo é sem senha e o cliente é 24H2 Pro/Ent/Edu → é bloqueio de Convidado por exigência de assinatura. `[doc]`
- **Correções:** (1) usar o IP do código (cliente, automático, sem risco); (2 e 3) orientar o servidor a rodar o grupo de rede; (4) tratar como `0x4F8`.

### 0x00000043 (67) — "O nome de rede não foi encontrado"
- **Lado:** servidor. **Causa:** impressora não compartilhada ou nome do compartilhamento errado. `[campo]`
- **Correções:** conferir o código de conexão; orientar a compartilhar no servidor. Nada muda no cliente.

### 0x000004F8 (1272) — "Logon de convidado bloqueado"
Mensagem típica: "as políticas de segurança da sua organização bloqueiam o acesso de convidado não autenticado".
- **Lado:** cliente (modo sem senha).
- **Causa:** o 24H2 desativa o fallback de Convidado no Pro e exige assinatura, que o Convidado não faz. `[doc]`
- **Correções:** grupo único `insecure-guest-on` + `smb-signing-off` (os dois juntos; um sem o outro não funciona) `[doc]`. Oferecer também a alternativa de trocar o servidor para o modo conta.
- **A validar:** qual código exato o `AddPrinterConnection` devolve nesse caso. `[semente]`

### 0xC000A000 — STATUS_INVALID_SIGNATURE ("A assinatura criptográfica é inválida")
- **Lado:** ambos (um lado exige assinatura e o outro não assina).
- **Correção:** `smb-signing-off` no lado que exige. `[doc]`

### 0x00000040 (64) — "O nome de rede especificado não está mais disponível"
- **Lado:** ambos. **Causas:** assinatura incompatível; serviço Servidor reiniciado; queda de rede.
- **Correções:** tentar de novo uma vez; depois tratar como assinatura (modo sem senha). `[semente]`

### 0x000004C3 (1219) — "Várias conexões com o mesmo servidor usando mais de um nome de usuário"
- **Lado:** cliente.
- **Correções:** `clear-connections` (Baixo); depois `credential-save` se o modo for conta. `[campo]`

### 0x0000052E (1326) — "Nome de usuário ou senha incorretos"
- **Lado:** depende do modo.
  - **Sem senha:** servidor. Convidado desligado com "Somente Convidado" faz o logon falhar. `[doc]` Orientar o servidor (`guest-account-on`).
  - **Conta:** cliente (credencial errada). Pedir a senha de novo e aplicar `credential-save`.

### 0x00000056 (86) — "A senha de rede especificada não está correta"
- **Lado:** cliente (modo conta).
- **Correções:** limpar conexões e pedir a senha de novo. `[semente]`

### 0x00000005 (5) — "Acesso negado"
- **Lado:** primeiro servidor (permissão do compartilhamento ou Convidado), depois cliente.
- **Correções:** orientar o servidor. No cliente, só no modo sem senha: o grupo do Convidado. `[campo]`

### 0x0000011B (283) — "As credenciais fornecidas são insuficientes"
- **Lado:** servidor. **Causa:** reforço de privacidade do RPC de impressão.
- **Correções:** `rpc-privacy-off` **no servidor** + restart do spooler do servidor. `[doc]` para o lado, `[campo]` para o efeito.
- No cliente, só como última tentativa: há relato de efeito nulo. `[campo]`

### 0x00000709 (1801) — "Não foi possível concluir a operação"
- **Lado:** ambos.
- **Causas:** RPC por TCP sem as portas abertas no servidor (135 e 49152–65535); ou cliente usando pipes nomeados com um servidor que não aceita.
- **Correções:**
  1. Servidor: grupo de rede. As regras de impressão do firewall cobrem a 135 e as portas do spooler. `[semente]`
  2. Servidor preparado com `rpc-protocols=7` + `rpc-privacy-off` → cliente `rpc-named-pipe` + restart. `[doc]`

### 0x00000BCB (3019) — PRINTER_DRIVER_DOWNLOAD_NEEDED
- **Lado:** cliente.
- **Causas:**
  1. O driver não pode ser baixado sem administrador. `[doc]` Com o nosso exe elevado, é improvável.
  2. Driver sem catálogo válido ou não assinado, comum em impressoras térmicas. `[campo]`
  3. O servidor não tem driver para a arquitetura do cliente (x64/x86). `[campo]`
- **Correções:** `driver-manual` (futuro "Instalar drivers"). `point-and-print-off` fica só documentado, fora dos pacotes.

### 0x000006BA (1722) — "O servidor RPC não está disponível"
- **Lado:** servidor. **Causas:** spooler parado no servidor; firewall bloqueando o RPC.
- **Correções:** orientar o servidor (spooler + grupo de rede). `[semente]`

### 0x0000007E (126)
Anotar quando aparecer. Sem correção automática. `[semente]`

## Comandos

Ids existentes mantidos; **[NOVO]** = id novo. Colunas: lado · modo · risco · effect · direção segura (para onde o "Desfazer" pode levar, nunca o contrário) · confiança.

| id | lado | modo | risco | effect | direção segura | confiança |
|---|---|---|---|---|---|---|
| `printing.share.enable` | servidor | ambos | Baixo | immediate | desligado | [doc] |
| `printing.share.network-discovery-all` | servidor/cliente | ambos | Alto | immediate | perfis anteriores | [campo] |
| `printing.share.file-printer-sharing-all` | servidor/cliente | ambos | Alto | immediate | perfis anteriores | [campo] |
| `printing.share.guest-account-on` | servidor | sem senha | Médio | immediate | desativada | [doc] |
| `printing.share.password-protection-off` | servidor | sem senha | Alto | server-service-restart [semente] | Classic (0) | [doc] semântica · [semente] se é só isso que o botão faz |
| `printing.share.password-protection-on` **[NOVO]** | servidor | conta | Baixo | server-service-restart [semente] | já é a segura | [doc] |
| `printing.share.support-account` | servidor | conta | Médio | immediate | sem conta | [doc] |
| `printing.share.server-smb-signing-off` **[NOVO]** | servidor | sem senha (servidor 24H2 Pro/Ent/Edu) | Alto | server-service-restart [semente] | exigir (1) | [doc] comportamento · [semente] chave |
| `printing.share.rpc-protocols` | servidor | ambos | Médio | spooler-restart | remover valor | [doc] |
| `printing.share.rpc-privacy-off` | servidor (cliente só como última tentativa) | ambos | Médio | spooler-restart | 1 | [doc] lado servidor |
| `printing.share.rpc-named-pipe` | cliente | ambos | Médio | spooler-restart | remover valor | [doc] |
| `printing.share.insecure-guest-on` | cliente | sem senha | Alto | immediate [semente] | 0 | [doc] |
| `printing.share.smb-signing-off` | cliente | sem senha (ou servidor sem assinatura) | Alto | immediate [semente] | exigir (1) | [doc] |
| `printing.share.credential-save` | cliente | conta | Baixo | immediate | sem credencial | [doc] |
| `printing.share.clear-connections` | cliente | ambos | Baixo | immediate | (não desfaz) | [doc] |
| `printing.share.network-private` | ambos | ambos | Médio | immediate | Pública | [doc] |
| `printing.share.point-and-print-off` | cliente | — | Alto | spooler-restart | 1 | [doc] |
| `printing.share.driver-manual` | cliente | — | Baixo | immediate | — | futuro |
| `printing.share.local-token-filter` | servidor | — | Alto | — | 0 | só documentado |
| `printing.spooler.restart` | ambos | ambos | Baixo | — | — | [doc] |

### Detalhe de cada comando (equivalente para o "Ver mais", API real e como conferir)

| id | equivalente (o que aparece no "Ver mais") | API usada | como conferir |
|---|---|---|---|
| `enable` | `Set-Printer -Name '<impressora>' -Shared $true -ShareName '<nome>'` | WMI `Win32_Printer.Shared`/`ShareName` | `Win32_Printer` + `NetShareEnum` local lista o nome |
| `network-discovery-all` | `Enable-NetFirewallRule -DisplayGroup "Descoberta de Rede"` + serviços FDResPub, SSDPSRV, upnphost, fdPHost | `HNetCfg.FwPolicy2.EnableRuleGroup` + WMI `Win32_Service` | `IsRuleGroupEnabled` nos 3 perfis; serviços automáticos e ligados |
| `file-printer-sharing-all` | `Enable-NetFirewallRule -DisplayGroup "Compartilhamento de Arquivo e Impressora"` + LanmanServer | idem | idem + porta 445 escutando |
| `guest-account-on` | `net user Convidado /active:yes` | WMI `Win32_UserAccount` (RID 501) | `Disabled = false` |
| `password-protection-off` | `reg add "HKLM\SYSTEM\CurrentControlSet\Control\Lsa" /v forceguest /t REG_DWORD /d 1 /f` | Registro | ler `forceguest` |
| `password-protection-on` | `reg add "HKLM\SYSTEM\CurrentControlSet\Control\Lsa" /v forceguest /t REG_DWORD /d 0 /f` | Registro | ler `forceguest` |
| `support-account` | `net user automaxion-print <senha-gerada> /add` | `NetUserAdd` (ou `NetUserSetInfo` nível 1003 se já existe: redefine a senha) | `NetUserGetInfo` |
| `server-smb-signing-off` | `Set-SmbServerConfiguration -RequireSecuritySignature $false -Force` | Registro `HKLM\SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters\RequireSecuritySignature` | ler o valor |
| `rpc-protocols` | `reg add "HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC" /v RpcProtocols /t REG_DWORD /d 0x7 /f` | Registro | ler o valor |
| `rpc-privacy-off` | `reg add "HKLM\SYSTEM\CurrentControlSet\Control\Print" /v RpcAuthnLevelPrivacyEnabled /t REG_DWORD /d 0 /f` | Registro | ler o valor |
| `rpc-named-pipe` | `reg add "HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC" /v RpcUseNamedPipeProtocol /t REG_DWORD /d 1 /f` | Registro | ler o valor. **Requer** servidor com `rpc-protocols` + `rpc-privacy-off` |
| `insecure-guest-on` | `Set-SmbClientConfiguration -EnableInsecureGuestLogons $true -Force` | Registro `LanmanWorkstation\Parameters\AllowInsecureGuestAuth` | ler o valor. No 24H2 Pro/Ent/Edu, sempre em grupo com `smb-signing-off` |
| `smb-signing-off` | `Set-SmbClientConfiguration -RequireSecuritySignature $false -Force` | Registro `LanmanWorkstation\Parameters\RequireSecuritySignature` | ler o valor |
| `credential-save` | `cmdkey /add:<servidor> /user:<servidor>\automaxion-print /pass:<senha>` | `CredWrite` | `CredRead` |
| `clear-connections` | `net use \\<servidor> /delete` | `WNetCancelConnection2` em `\\srv\IPC$` e `\\srv` (ignorar 2250 = não conectado) | — |
| `network-private` | `Set-NetConnectionProfile -NetworkCategory Private` | WMI `MSFT_NetConnectionProfile` (`root/StandardCimv2`) | ler `NetworkCategory`. Com "todos os perfis" ligado, fica fora dos pacotes |
| `point-and-print-off` | `reg add "HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\PointAndPrint" /v RestrictDriverInstallationToAdministrators /t REG_DWORD /d 0 /f` | Registro | ler o valor. **Fora dos pacotes** |
| `driver-manual` | `pnputil /add-driver <driver>.inf /install` e `Add-PrinterDriver -Name '<driver>'` | — | — |
| `local-token-filter` | `LocalAccountTokenFilterPolicy=1` | — | só documentado (a conta é comum, não precisa) |
| `spooler.restart` | `Restart-Service spooler` | WMI `Win32_Service` | estado `Running`. Aplicado automaticamente pelo `effect`, fora das listas |

## Pacotes

Sempre em grupos, do menor para o maior risco. Um restart por grupo quando algum passo do grupo tiver `effect` de restart **e tiver mudado algo de fato**.

**Servidor, comum aos dois modos**
- **G1** compartilhar
- **G2** rede: `network-discovery-all` + `file-printer-sharing-all`
- **G4** spooler: `rpc-protocols` + `rpc-privacy-off` → restart do spooler

**Servidor, modo sem senha**
- **G3** `guest-account-on` + `password-protection-off` (+ `server-smb-signing-off` se o servidor for 24H2 Pro/Ent/Edu)

**Servidor, modo conta**
- **G3** `password-protection-on` + `support-account` (cria a conta ou redefine a senha)

**Cliente, sempre** (decisão de 2026-12-18: a rede é conferida e ligada nas duas máquinas, em todos os perfis)
- **K0** `network-discovery-all` + `file-printer-sharing-all`, depois da sondagem e antes da primeira tentativa. Já ligado: não pergunta. Desligado: uma confirmação, com aviso se for notebook. Só a ativação da rede; Convidado, senha e spooler são do servidor.

**Cliente, conforme o erro** (só para erros do lado do cliente)
- **K1** `clear-connections`
- **K2** `credential-save` (modo conta)
- **K3** `rpc-named-pipe` → restart (só se o código de conexão disser que o servidor fez o G4)
- **K4** `insecure-guest-on` + `smb-signing-off` (modo sem senha, cliente 24H2 Pro/Ent/Edu; na Home, só `insecure-guest-on`). A confirmação explica que, sem isso, o Windows barra o compartilhamento entre as máquinas.

## Para o ensaio em duas máquinas

- Exportar `secedit /export` e `reg export` antes e depois de clicar à mão em "Desativar compartilhamento protegido por senha", para confirmar exatamente o que o botão muda.
- Anotar o código que o `AddPrinterConnection` devolve em cada situação (principalmente o bloqueio de Convidado do 24H2).
- Confirmar o `effect` de cada passo: se vale na hora ou só depois de reiniciar o spooler ou o serviço Servidor.
- Confirmar se as regras do grupo "Compartilhamento de Arquivo e Impressora" cobrem o RPC do spooler (135 e portas altas).

## Fontes

- [Enable insecure guest logons in SMB2 and SMB3 (Microsoft Learn)](https://learn.microsoft.com/en-us/windows-server/storage/file-server/enable-insecure-guest-logons-smb2-and-smb3)
- [SMB security hardening (Microsoft Learn)](https://learn.microsoft.com/en-us/windows-server/storage/file-server/smb-security-hardening)
- [Control SMB signing behavior (Microsoft Learn)](https://learn.microsoft.com/en-us/windows-server/storage/file-server/smb-signing)
- [SMB Signing and Guest Authentication (Microsoft Tech Community)](https://techcommunity.microsoft.com/blog/filecab/smb-signing-and-guest-authentication/3846679)
- [Accessing a third-party NAS with SMB in Windows 11 24H2 (Microsoft Tech Community)](https://techcommunity.microsoft.com/blog/filecab/accessing-a-third-party-nas-with-smb-in-windows-11-24h2/4154300)
- [RPC connection updates for print in Windows 11 (Microsoft Learn)](https://learn.microsoft.com/en-us/troubleshoot/windows-client/printing/windows-11-rpc-connection-updates-for-print)
- [KB5005652 — Point and Print default driver installation behavior](https://support.microsoft.com/en-us/topic/kb5005652-manage-new-point-and-print-default-driver-installation-behavior-cve-2021-34481-873642bf-2634-49c5-a23b-6d8e9a302872)
- [Network access: Sharing and security model for local accounts (Microsoft Learn)](https://learn.microsoft.com/en-us/previous-versions/windows/it-pro/windows-server-2012-r2-and-2012/jj852218(v=ws.11))
- [Accounts: Guest account status (Microsoft Learn)](https://learn.microsoft.com/pt-br/previous-versions/windows/it-pro/windows-10/security/threat-protection/security-policy-settings/accounts-guest-account-status)
- Relatos de campo: [PrintNightmare e 0x11B (Microsoft Q&A)](https://learn.microsoft.com/en-us/answers/questions/573124/microsofts-printnightmare-update-is-causing-a-lot), [0xBCB com driver térmico Star (Microsoft Q&A)](https://learn.microsoft.com/en-us/answers/questions/2188785/shared-printer-issue-event-id-869-error-0xbcb)
