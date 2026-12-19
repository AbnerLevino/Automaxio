# Catálogo do compartilhamento de impressora

> **Gerado** a partir de `Diagnostics.Printing/Sharing/knowledge.json` (versão **3**). Não edite à mão: mude o JSON e rode
> `AUTOMAXION_UPDATE_DOCS=1 dotnet test Tests --filter CatalogDocTests` para regerar. Um teste confere que este arquivo está em dia.

**É semente, não verdade.** Nasceu dos comandos usados à mão (Windows 11 e 10) e cada chave e cada código precisa ser confirmado no ensaio em duas máquinas.
O banco guarda, de cada comando, **o comando, a descrição e o risco**; e de cada erro, **o que significa, o que costuma causar e as correções**, mesmo as que a automação ainda não executa.

## Como ler o risco

| Risco | Significa |
|---|---|
| **baixo** | não reduz proteção do computador |
| **médio** | reduz um pouco a proteção, ou cria algo no computador (uma conta, uma regra) |
| **alto** | reduz uma proteção importante: só quando nada mais resolve, e a pessoa confirma sabendo |

## Resumo dos comandos

| Passo | Lado | Risco | A automação executa |
|---|---|---|---|
| [`printing.share.enable`](#printingshareenable) Compartilhar a impressora | servidor | baixo | sim |
| [`printing.share.guest-account-on`](#printingshareguest-account-on) Ativar a conta Convidado | servidor | médio | sim |
| [`printing.share.support-account`](#printingsharesupport-account) Criar uma conta comum só para imprimir | servidor | médio | sim |
| [`printing.share.rpc-privacy-off`](#printingsharerpc-privacy-off) Relaxar a proteção de privacidade do RPC de impressão | ambos | médio | sim |
| [`printing.share.rpc-protocols`](#printingsharerpc-protocols) Aceitar todos os protocolos RPC de impressão | servidor | médio | sim |
| [`printing.share.rpc-named-pipe`](#printingsharerpc-named-pipe) Usar pipes nomeados no RPC de impressão | cliente | médio | sim |
| [`printing.share.point-and-print-off`](#printingsharepoint-and-print-off) Permitir instalar driver de impressora sem ser administrador (Point and Print) | cliente | alto | sim |
| [`printing.share.insecure-guest-on`](#printingshareinsecure-guest-on) Aceitar conexão de convidado (sem senha) | cliente | alto | sim |
| [`printing.share.smb-signing-off`](#printingsharesmb-signing-off) Não exigir assinatura de pacotes na rede (SMB) | cliente | alto | sim |
| [`printing.share.credential-save`](#printingsharecredential-save) Guardar a credencial do servidor no Windows | cliente | baixo | sim |
| [`printing.server.restart`](#printingserverrestart) Reiniciar o serviço Servidor | servidor | baixo | sim |
| [`printing.spooler.restart`](#printingspoolerrestart) Reiniciar o serviço de impressão | ambos | baixo | sim |
| [`printing.share.network-private`](#printingsharenetwork-private) Marcar a rede como privada | ambos | médio | não (só documentado) |
| [`printing.share.use-ip`](#printingshareuse-ip) Conectar pelo IP em vez do nome | cliente | baixo | não (só documentado) |
| [`printing.share.clear-connections`](#printingshareclear-connections) Apagar conexões antigas com o servidor | cliente | baixo | sim |
| [`printing.share.driver-manual`](#printingsharedriver-manual) Instalar o driver da impressora à mão no cliente | cliente | baixo | não (só documentado) |
| [`printing.share.local-token-filter`](#printingsharelocal-token-filter) Liberar administrador local pela rede | servidor | alto | não (só documentado) |
| [`printing.share.network-discovery-all`](#printingsharenetwork-discovery-all) Ligar a descoberta de rede em todos os tipos de rede (inclui rede pública) | ambos | alto | sim |
| [`printing.share.file-printer-sharing-all`](#printingsharefile-printer-sharing-all) Ligar o compartilhamento de arquivos e impressoras em todos os tipos de rede (inclui rede pública) | ambos | alto | sim |
| [`printing.share.password-protection-off`](#printingsharepassword-protection-off) Desligar a proteção por senha do compartilhamento | servidor | alto | sim |
| [`printing.share.password-protection-on`](#printingsharepassword-protection-on) Ligar a proteção por senha do compartilhamento | servidor | baixo | sim |
| [`printing.share.server-smb-signing-off`](#printingshareserver-smb-signing-off) Não exigir assinatura SMB nas conexões que chegam (servidor) | servidor | alto | sim |

## Como a automação decide

Rodadas dirigidas (no máximo 2): quando a conexão falha com um destes erros, os passos abaixo são aplicados, na ordem, e a conexão é tentada de novo.

- `0x0000011B` → `printing.share.rpc-privacy-off`, `printing.spooler.restart`
- `0x00000709` → `printing.share.rpc-privacy-off`, `printing.share.rpc-named-pipe`, `printing.spooler.restart`
- `0x00000BCB` → `printing.share.point-and-print-off`, `printing.spooler.restart`
- `0x0000052E` → `printing.share.credential-save`
- `0x00000005` → `printing.share.credential-save`, `printing.share.insecure-guest-on`

Se ainda falhar (ou se o erro não está acima), o **pacote completo do cliente**, um passo por vez, tentando conectar depois de cada um e parando ao conectar:

1. `printing.share.insecure-guest-on`
1. `printing.share.smb-signing-off`
1. `printing.share.credential-save`
1. `printing.share.rpc-privacy-off`
1. `printing.share.rpc-named-pipe`
1. `printing.share.point-and-print-off`
1. `printing.spooler.restart`

**Pacote do servidor** (aplicado uma vez, com uma confirmação listando tudo, na janela do computador que tem a impressora):

1. `printing.share.guest-account-on`
1. `printing.share.network-discovery-all`
1. `printing.share.file-printer-sharing-all`
1. `printing.share.password-protection-off`
1. `printing.spooler.restart`

## Grupos (versão 3 do catálogo)

**Ainda não usados pela automação**: valem as regras e os pacotes acima até a próxima fase. Cada grupo terá no máximo um reinício no fim.

| Grupo | Lado | Modo | Passos |
|---|---|---|---|
| G1 | servidor | os dois | `printing.share.enable` |
| G2 | servidor | os dois | `printing.share.network-discovery-all`, `printing.share.file-printer-sharing-all` |
| G3 | servidor | sem senha | `printing.share.guest-account-on`, `printing.share.password-protection-off`, `printing.share.server-smb-signing-off` (se o servidor exige assinatura na entrada) |
| G3 | servidor | conta de impressão | `printing.share.password-protection-on`, `printing.share.support-account` |
| G4 | servidor | os dois | `printing.share.rpc-protocols`, `printing.share.rpc-privacy-off` |
| K0 | cliente | os dois, sempre, antes da primeira tentativa | `printing.share.network-discovery-all`, `printing.share.file-printer-sharing-all` |
| K1 | cliente | os dois | `printing.share.clear-connections` |
| K2 | cliente | conta de impressão | `printing.share.credential-save` |
| K3 | cliente | os dois | `printing.share.rpc-named-pipe` |
| K4 | cliente | sem senha | `printing.share.insecure-guest-on`, `printing.share.smb-signing-off` (se o cliente exige assinatura) |

## Comandos

### `printing.share.enable`

**Compartilhar a impressora**

- **Lado:** servidor (o computador que tem a impressora)
- **Risco:** baixo
- **A automação executa:** sim
- **Modo do servidor:** os dois
- **Comando equivalente:** `Set-Printer -Name '<impressora>' -Shared $true -ShareName '<nome>'`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** desligado
- **Confiança:** documentação da Microsoft
- **O que faz:** Liga o compartilhamento da impressora escolhida, com um nome curto, para outros computadores da rede poderem se conectar a ela.
- **Por que:** Sem compartilhamento ligado o outro computador não encontra a impressora (erro 0x00000043).
- **O que reduz:** Nada além de permitir que a impressora apareça na rede local.
- **Como desfazer:** Desmarcar "Compartilhar esta impressora" nas propriedades da impressora.

### `printing.share.guest-account-on`

**Ativar a conta Convidado**

- **Lado:** servidor (o computador que tem a impressora)
- **Risco:** médio
- **A automação executa:** sim
- **Modo do servidor:** sem senha
- **Comando equivalente:** `net user Convidado /active:yes`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** desligado
- **Confiança:** documentação da Microsoft
- **O que faz:** Liga a conta interna Convidado do Windows (vem desligada), usada para acesso sem senha.
- **Por que:** Mesmo com o compartilhamento protegido por senha desligado, o Windows 11 recusa conexões sem senha se a conta Convidado estiver desativada.
- **O que reduz:** Qualquer computador da rede local passa a poder entrar nesta máquina como Convidado.
- **Como desfazer:** Botão Restaurar proteções (a conta volta a ficar desativada).

### `printing.share.support-account`

**Criar uma conta comum só para imprimir**

- **Lado:** servidor (o computador que tem a impressora)
- **Risco:** médio
- **A automação executa:** sim
- **Modo do servidor:** conta de impressão
- **Comando equivalente:** `net user automaxion-print <senha-gerada> /add   (conta comum, sem administrador)`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** removido
- **Confiança:** documentação da Microsoft
- **O que faz:** Cria uma conta local comum, com senha forte gerada na hora, para os outros computadores se autenticarem e imprimirem.
- **Por que:** O servidor usa conta Microsoft com PIN, que não serve para autenticar pela rede. Para só imprimir, não é preciso administrador.
- **O que reduz:** Existe uma conta nova neste computador (sem poder de administrador). A senha é mostrada uma vez e nunca é guardada pelo programa.
- **Como desfazer:** Botão Restaurar proteções (a conta é apagada).

### `printing.share.rpc-privacy-off`

**Relaxar a proteção de privacidade do RPC de impressão**

- **Lado:** os dois
- **Risco:** médio
- **A automação executa:** sim
- **Modo do servidor:** os dois
- **Comando equivalente:** `reg add "HKLM\SYSTEM\CurrentControlSet\Control\Print" /v RpcAuthnLevelPrivacyEnabled /t REG_DWORD /d 0 /f`
- **Passa a valer:** depois de reiniciar o serviço de impressão
- **Desfazer só pode levar a:** valor 1
- **Confiança:** documentação da Microsoft (documentação para o lado do servidor; no cliente há relato de efeito nulo (relato de técnicos). A necessidade de reiniciar o spooler falta confirmar no ensaio)
- **O que faz:** Desliga o reforço de segurança que o Windows passou a exigir na conversa entre computadores sobre impressão (RPC).
- **Por que:** Quando um lado exige o reforço e o outro não, a conexão falha com 0x0000011B ("credenciais insuficientes").
- **O que reduz:** A conversa de impressão com outros computadores deixa de exigir criptografia e autenticação reforçadas.
- **Como desfazer:** Botão Restaurar proteções (o valor anterior volta).

### `printing.share.rpc-protocols`

**Aceitar todos os protocolos RPC de impressão**

- **Lado:** servidor (o computador que tem a impressora)
- **Risco:** médio
- **A automação executa:** sim
- **Modo do servidor:** os dois
- **Comando equivalente:** `reg add "HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC" /v RpcProtocols /t REG_DWORD /d 0x7 /f`
- **Passa a valer:** depois de reiniciar o serviço de impressão
- **Desfazer só pode levar a:** removido
- **Confiança:** documentação da Microsoft (documentação para o lado e o valor; a necessidade de reiniciar o spooler falta confirmar no ensaio)
- **O que faz:** Faz o servidor aceitar todos os protocolos de RPC para impressão (pipes nomeados e TCP).
- **Por que:** O servidor pode estar recusando o protocolo que o cliente usa, e a conexão falha.
- **O que reduz:** O servidor aceita mais de uma forma de conexão de impressão, o que amplia a superfície de acesso.
- **Como desfazer:** Botão Restaurar proteções (o valor anterior volta).

### `printing.share.rpc-named-pipe`

**Usar pipes nomeados no RPC de impressão**

- **Lado:** cliente (o computador que vai imprimir)
- **Risco:** médio
- **A automação executa:** sim
- **Modo do servidor:** os dois
- **Comando equivalente:** `reg add "HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC" /v RpcUseNamedPipeProtocol /t REG_DWORD /d 1 /f`
- **Passa a valer:** depois de reiniciar o serviço de impressão
- **Desfazer só pode levar a:** removido
- **Exige no servidor:** `printing.share.rpc-protocols`, `printing.share.rpc-privacy-off`
- **Confiança:** documentação da Microsoft (documentação para o lado e o valor; a necessidade de reiniciar o spooler falta confirmar no ensaio)
- **O que faz:** Faz este computador falar com o servidor de impressão por pipes nomeados, o protocolo mais compatível.
- **Por que:** Erros como 0x00000709 costumam sumir quando o cliente usa o protocolo que o servidor aceita.
- **O que reduz:** Muda a forma de conexão de impressão deste computador; o ganho é compatibilidade, e o risco é pequeno.
- **Como desfazer:** Botão Restaurar proteções (o valor anterior volta).

### `printing.share.point-and-print-off`

**Permitir instalar driver de impressora sem ser administrador (Point and Print)**

- **Lado:** cliente (o computador que vai imprimir)
- **Risco:** alto
- **A automação executa:** sim
- **Modo do servidor:** os dois
- **Comando equivalente:** `reg add "HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\PointAndPrint" /v RestrictDriverInstallationToAdministrators /t REG_DWORD /d 0 /f`
- **Passa a valer:** depois de reiniciar o serviço de impressão
- **Desfazer só pode levar a:** valor 1
- **Confiança:** documentação da Microsoft
- **O que faz:** Deixa qualquer usuário instalar o driver de uma impressora vinda da rede, sem pedir administrador.
- **Por que:** Desde as atualizações de 2021 (PrintNightmare) o Windows só deixa o administrador instalar esse driver; sem isso a conexão falha (0x00000BCB).
- **O que reduz:** Reabre a brecha PrintNightmare: um usuário comum pode instalar um driver vindo de um servidor qualquer da rede. Preferir instalar o driver à mão (passo printing.share.driver-manual).
- **Como desfazer:** Botão Restaurar proteções (o valor anterior volta).

### `printing.share.insecure-guest-on`

**Aceitar conexão de convidado (sem senha)**

- **Lado:** cliente (o computador que vai imprimir)
- **Risco:** alto
- **A automação executa:** sim
- **Modo do servidor:** sem senha
- **Comando equivalente:** `Set-SmbClientConfiguration -EnableInsecureGuestLogons $true -Force`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** valor 0
- **Confiança:** documentação da Microsoft (semente: se vale na hora)
- **O que faz:** Permite que este computador se conecte a compartilhamentos que não pedem senha.
- **Por que:** Versões recentes do Windows 11 bloqueiam esse tipo de acesso por padrão, e a conexão é recusada.
- **O que reduz:** Este computador passa a aceitar, de outros computadores da rede, acesso sem senha e sem verificar quem é, o que facilita acesso indevido.
- **Como desfazer:** Botão Restaurar proteções (o valor anterior volta).

### `printing.share.smb-signing-off`

**Não exigir assinatura de pacotes na rede (SMB)**

- **Lado:** cliente (o computador que vai imprimir)
- **Risco:** alto
- **A automação executa:** sim
- **Modo do servidor:** sem senha
- **Comando equivalente:** `Set-SmbClientConfiguration -RequireSecuritySignature $false -Force`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** valor 1
- **Confiança:** documentação da Microsoft (semente: se vale na hora)
- **O que faz:** Deixa este computador conversar com servidores que não assinam os pacotes da rede.
- **Por que:** Builds recentes do Windows 11 exigem a assinatura, e um servidor sem ela é recusado.
- **O que reduz:** Pacotes da rede podem ser adulterados no caminho sem que este computador perceba.
- **Como desfazer:** Botão Restaurar proteções (o valor anterior volta).

### `printing.share.credential-save`

**Guardar a credencial do servidor no Windows**

- **Lado:** cliente (o computador que vai imprimir)
- **Risco:** baixo
- **A automação executa:** sim
- **Modo do servidor:** conta de impressão
- **Comando equivalente:** `cmdkey /add:<servidor> /user:<servidor>\<conta> /pass:<senha>`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** removido
- **Confiança:** documentação da Microsoft
- **O que faz:** Guarda a conta e a senha do servidor no Gerenciador de Credenciais, para o Windows não pedir de novo.
- **Por que:** Sem credencial salva o Windows pede usuário e senha a cada conexão, e erros como 0x0000052E (senha inválida) aparecem.
- **O que reduz:** Fica uma credencial guardada neste usuário do Windows (a senha fica com o Windows; o programa não a registra).
- **Como desfazer:** Botão Restaurar proteções (a credencial é apagada).

### `printing.server.restart`

**Reiniciar o serviço Servidor**

- **Lado:** servidor (o computador que tem a impressora)
- **Risco:** baixo
- **A automação executa:** sim
- **Modo do servidor:** os dois
- **Comando equivalente:** `Restart-Service LanmanServer`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** não se desfaz
- **Confiança:** semente (a validar no ensaio)
- **O que faz:** Reinicia o serviço que atende as conexões de rede deste computador, para ele ler as mudanças de compartilhamento.
- **Por que:** Algumas configurações de compartilhamento só valem depois que o serviço Servidor é reiniciado.
- **O que reduz:** Nada, mas derruba por um instante as conexões que outros computadores têm abertas com este (inclusive pastas compartilhadas).
- **Como desfazer:** Não precisa desfazer.

### `printing.spooler.restart`

**Reiniciar o serviço de impressão**

- **Lado:** os dois
- **Risco:** baixo
- **A automação executa:** sim
- **Modo do servidor:** os dois
- **Comando equivalente:** `Restart-Service spooler`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** não se desfaz
- **Confiança:** documentação da Microsoft
- **O que faz:** Reinicia o serviço que cuida das impressões, para ele ler as mudanças de configuração na hora.
- **Por que:** As chaves de registro de impressão só valem depois que o serviço de impressão é reiniciado.
- **O que reduz:** Nada. Os documentos que estão na fila são mantidos.
- **Como desfazer:** Não precisa desfazer.

### `printing.share.network-private`

**Marcar a rede como privada**

- **Lado:** os dois
- **Risco:** médio
- **A automação executa:** não, só documentado (o técnico faz à mão)
- **Modo do servidor:** os dois
- **Comando equivalente:** `Set-NetConnectionProfile -NetworkCategory Private`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** desligado
- **Confiança:** documentação da Microsoft
- **O que faz:** Muda o perfil da rede de Pública para Privada, que libera a descoberta de computadores e o compartilhamento.
- **Por que:** Em rede pública o Windows esconde o computador e bloqueia compartilhamento (erro 0x00000035, caminho não encontrado).
- **O que reduz:** O computador passa a ser visível para os outros da rede local.
- **Como desfazer:** Set-NetConnectionProfile -NetworkCategory Public

### `printing.share.use-ip`

**Conectar pelo IP em vez do nome**

- **Lado:** cliente (o computador que vai imprimir)
- **Risco:** baixo
- **A automação executa:** não, só documentado (o técnico faz à mão)
- **Modo do servidor:** os dois
- **Comando equivalente:** `\\192.168.0.10\<impressora>`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** não se desfaz
- **Confiança:** semente (a validar no ensaio)
- **O que faz:** Usa o endereço IP do servidor no lugar do nome do computador.
- **Por que:** Quando o nome não resolve, o IP contorna a resolução de nomes.
- **O que reduz:** Nada.
- **Como desfazer:** Não precisa desfazer.

### `printing.share.clear-connections`

**Apagar conexões antigas com o servidor**

- **Lado:** cliente (o computador que vai imprimir)
- **Risco:** baixo
- **A automação executa:** sim
- **Modo do servidor:** os dois
- **Comando equivalente:** `net use \\<servidor> /delete`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** não se desfaz
- **Confiança:** documentação da Microsoft
- **O que faz:** Fecha conexões que este computador já tem com o servidor, feitas com outra conta.
- **Por que:** O Windows não aceita duas contas diferentes para o mesmo servidor na mesma sessão (erro 0x000004C3).
- **O que reduz:** Nada: a conexão é refeita na hora.
- **Como desfazer:** Não precisa desfazer.

### `printing.share.driver-manual`

**Instalar o driver da impressora à mão no cliente**

- **Lado:** cliente (o computador que vai imprimir)
- **Risco:** baixo
- **A automação executa:** não, só documentado (o técnico faz à mão)
- **Modo do servidor:** os dois
- **Comando equivalente:** `pnputil /add-driver <driver>.inf /install   e   Add-PrinterDriver -Name '<nome do driver>'`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** não se desfaz
- **Confiança:** semente (a validar no ensaio) (Passo futuro (Instalar drivers))
- **O que faz:** O técnico instala o driver da impressora neste computador (como administrador), antes de conectar à impressora compartilhada.
- **Por que:** É a alternativa segura ao Point and Print aberto: com o driver já instalado, o Windows não precisa baixá-lo do servidor (erro 0x00000BCB).
- **O que reduz:** Nada.
- **Como desfazer:** Remove-PrinterDriver -Name '<nome do driver>'

### `printing.share.local-token-filter`

**Liberar administrador local pela rede**

- **Lado:** servidor (o computador que tem a impressora)
- **Risco:** alto
- **A automação executa:** não, só documentado (o técnico faz à mão)
- **Modo do servidor:** os dois
- **Comando equivalente:** `reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System" /v LocalAccountTokenFilterPolicy /t REG_DWORD /d 1 /f`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** valor 0
- **Confiança:** semente (a validar no ensaio)
- **O que faz:** Deixa contas locais de administrador usarem todos os privilégios quando entram pela rede.
- **Por que:** Só é necessário se a conta usada para conectar for administrador local. Com a conta comum que o programa cria, não é preciso.
- **O que reduz:** Contas de administrador local ganham poder total pela rede: facilita movimentação de um ataque entre computadores.
- **Como desfazer:** Voltar o valor para 0 (ou apagar a chave).

### `printing.share.network-discovery-all`

**Ligar a descoberta de rede em todos os tipos de rede (inclui rede pública)**

- **Lado:** os dois
- **Risco:** alto
- **A automação executa:** sim
- **Modo do servidor:** os dois
- **Comando equivalente:** `Enable-NetFirewallRule -DisplayGroup "Descoberta de Rede"; Set-Service FDResPub,SSDPSRV,upnphost,fdPHost -StartupType Automatic; Start-Service FDResPub,SSDPSRV,upnphost,fdPHost`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** o estado de antes
- **Confiança:** relato de técnicos
- **O que faz:** Liga a descoberta de rede (as regras do firewall do grupo Descoberta de Rede e os serviços que ela usa) nas redes privadas, públicas e de domínio, como em Configurações de compartilhamento avançadas.
- **Por que:** Sem ela o computador não aparece para os outros e o nome dele pode não resolver (erro 0x00000035, caminho de rede não encontrado).
- **O que reduz:** Em rede pública o computador passa a ser visível e a responder a outros: em um Wi-Fi aberto isso o expõe.
- **Como desfazer:** Botão Restaurar proteções (as regras e o tipo de inicialização dos serviços voltam ao que eram).

### `printing.share.file-printer-sharing-all`

**Ligar o compartilhamento de arquivos e impressoras em todos os tipos de rede (inclui rede pública)**

- **Lado:** os dois
- **Risco:** alto
- **A automação executa:** sim
- **Modo do servidor:** os dois
- **Comando equivalente:** `Enable-NetFirewallRule -DisplayGroup "Compartilhamento de Arquivo e Impressora"; Set-Service LanmanServer -StartupType Automatic; Start-Service LanmanServer`
- **Passa a valer:** na hora
- **Desfazer só pode levar a:** o estado de antes
- **Confiança:** relato de técnicos
- **O que faz:** Liga as regras do firewall do compartilhamento de arquivos e impressoras nas redes privadas, públicas e de domínio, e garante que o serviço Servidor esteja ligado.
- **Por que:** Sem essas regras a porta 445 não responde e a conexão não chega ao servidor (erros 0x00000035 e 0x00000040).
- **O que reduz:** As portas de compartilhamento (SMB) ficam abertas em todas as redes, inclusive as públicas.
- **Como desfazer:** Botão Restaurar proteções (as regras e o serviço voltam ao que eram).

### `printing.share.password-protection-off`

**Desligar a proteção por senha do compartilhamento**

- **Lado:** servidor (o computador que tem a impressora)
- **Risco:** alto
- **A automação executa:** sim
- **Modo do servidor:** sem senha
- **Comando equivalente:** `reg add "HKLM\SYSTEM\CurrentControlSet\Control\Lsa" /v forceguest /t REG_DWORD /d 1 /f   (equivale a Desativar compartilhamento protegido por senha, nas Configurações de compartilhamento avançadas)`
- **Passa a valer:** depois de reiniciar o serviço Servidor
- **Desfazer só pode levar a:** valor 0
- **Confiança:** documentação da Microsoft (documentação para o que o valor faz; semente: se é só isso que o botão do Windows muda, e se precisa reiniciar o serviço Servidor)
- **O que faz:** Faz o acesso pela rede a este computador ser feito como Convidado, sem pedir usuário e senha.
- **Por que:** É a opção que o técnico desliga à mão para o outro computador conectar sem credencial.
- **O que reduz:** Qualquer computador da rede passa a acessar o que está compartilhado aqui sem senha.
- **Como desfazer:** Botão Restaurar proteções (o valor anterior volta).

### `printing.share.password-protection-on`

**Ligar a proteção por senha do compartilhamento**

- **Lado:** servidor (o computador que tem a impressora)
- **Risco:** baixo
- **A automação executa:** sim
- **Modo do servidor:** conta de impressão
- **Comando equivalente:** `reg add "HKLM\SYSTEM\CurrentControlSet\Control\Lsa" /v forceguest /t REG_DWORD /d 0 /f`
- **Passa a valer:** depois de reiniciar o serviço Servidor
- **Desfazer só pode levar a:** não se desfaz
- **Confiança:** documentação da Microsoft (semente: se precisa reiniciar o serviço Servidor)
- **O que faz:** Faz o acesso pela rede a este computador exigir usuário e senha de uma conta local, em vez de tratar todos como Convidado.
- **Por que:** No modo conta de impressão a conta criada só é respeitada se o Windows não transformar todo acesso em Convidado.
- **O que reduz:** Nada: aumenta a proteção. Quem entrava sem senha passa a precisar de credencial.
- **Como desfazer:** Não é desfeito pelo programa: voltar ao acesso sem senha reduziria a proteção (é a troca de modo, com confirmação própria).

### `printing.share.server-smb-signing-off`

**Não exigir assinatura SMB nas conexões que chegam (servidor)**

- **Lado:** servidor (o computador que tem a impressora)
- **Risco:** alto
- **A automação executa:** sim
- **Modo do servidor:** sem senha
- **Comando equivalente:** `Set-SmbServerConfiguration -RequireSecuritySignature $false -Force`
- **Passa a valer:** depois de reiniciar o serviço Servidor
- **Desfazer só pode levar a:** valor 1
- **Confiança:** documentação da Microsoft (documentação para o comportamento; semente para a chave do registro e para o reinício do serviço)
- **O que faz:** Deixa este computador aceitar conexões de rede sem assinatura dos pacotes.
- **Por que:** O Windows 11 24H2 Pro, Enterprise e Education exige assinatura também na entrada, e o acesso como Convidado não assina.
- **O que reduz:** Pacotes da rede podem ser adulterados no caminho sem que este computador perceba.
- **Como desfazer:** Voltar a exigir a assinatura (RequireSecuritySignature = 1).

## Erros conhecidos e correções

### `0x00000035` Caminho de rede não encontrado

- **Significado:** "O caminho de rede não foi encontrado" (53, ou 0x80070035).
- **Lado:** servidor (o computador que tem a impressora)
- **Grupos do cliente:** K4
- **Causas comuns:**
  - O nome do servidor não resolve.
  - A porta 445 está fechada no servidor (firewall ou serviço Servidor parado).
  - O servidor está desligado ou em outra rede.
  - Caso especial: o nome resolve e a 445 responde, mas o cliente 24H2 barra o Convidado por exigir assinatura SMB.
- **Correções (independente do risco):**
  - [`printing.share.use-ip`](#printingshareuse-ip) Conectar pelo IP em vez do nome: risco **baixo**, só documentado. `\\192.168.0.10\<impressora>`
  - [`printing.share.network-discovery-all`](#printingsharenetwork-discovery-all) Ligar a descoberta de rede em todos os tipos de rede (inclui rede pública): risco **alto**, a automação executa. `Enable-NetFirewallRule -DisplayGroup "Descoberta de Rede"; Set-Service FDResPub,SSDPSRV,upnphost,fdPHost -StartupType Automatic; Start-Service FDResPub,SSDPSRV,upnphost,fdPHost`
  - [`printing.share.file-printer-sharing-all`](#printingsharefile-printer-sharing-all) Ligar o compartilhamento de arquivos e impressoras em todos os tipos de rede (inclui rede pública): risco **alto**, a automação executa. `Enable-NetFirewallRule -DisplayGroup "Compartilhamento de Arquivo e Impressora"; Set-Service LanmanServer -StartupType Automatic; Start-Service LanmanServer`
  - [`printing.share.insecure-guest-on`](#printingshareinsecure-guest-on) Aceitar conexão de convidado (sem senha): risco **alto**, a automação executa. `Set-SmbClientConfiguration -EnableInsecureGuestLogons $true -Force`
  - [`printing.share.smb-signing-off`](#printingsharesmb-signing-off) Não exigir assinatura de pacotes na rede (SMB): risco **alto**, a automação executa. `Set-SmbClientConfiguration -RequireSecuritySignature $false -Force`
- **Confiança:** relato de técnicos (documentação para o caso especial do Convidado. K4 só vale nesse caso)

### `0x00000043` Nome de rede não encontrado

- **Significado:** O servidor existe, mas não há compartilhamento com esse nome.
- **Lado:** servidor (o computador que tem a impressora)
- **Causas comuns:**
  - A impressora não está compartilhada ou o nome do compartilhamento está errado.
- **Correções (independente do risco):**
  - [`printing.share.enable`](#printingshareenable) Compartilhar a impressora: risco **baixo**, a automação executa. `Set-Printer -Name '<impressora>' -Shared $true -ShareName '<nome>'`
- **Confiança:** relato de técnicos

### `0x000004F8` Logon de convidado bloqueado

- **Significado:** "As políticas de segurança da sua organização bloqueiam o acesso de convidado não autenticado" (1272).
- **Lado:** cliente (o computador que vai imprimir)
- **Grupos do cliente:** K4
- **Causas comuns:**
  - O Windows do cliente desativa o acesso de Convidado e, no 24H2 Pro/Enterprise/Education, exige a assinatura SMB, que o Convidado não faz.
- **Correções (independente do risco):**
  - [`printing.share.insecure-guest-on`](#printingshareinsecure-guest-on) Aceitar conexão de convidado (sem senha): risco **alto**, a automação executa. `Set-SmbClientConfiguration -EnableInsecureGuestLogons $true -Force`
  - [`printing.share.smb-signing-off`](#printingsharesmb-signing-off) Não exigir assinatura de pacotes na rede (SMB): risco **alto**, a automação executa. `Set-SmbClientConfiguration -RequireSecuritySignature $false -Force`
- **Confiança:** documentação da Microsoft (semente: qual código o AddPrinterConnection devolve nesse caso)

### `0xC000A000` Assinatura criptográfica inválida

- **Significado:** STATUS_INVALID_SIGNATURE: "A assinatura criptográfica é inválida".
- **Lado:** os dois
- **Grupos do cliente:** K4
- **Causas comuns:**
  - Um lado exige a assinatura SMB e o outro não assina.
- **Correções (independente do risco):**
  - [`printing.share.smb-signing-off`](#printingsharesmb-signing-off) Não exigir assinatura de pacotes na rede (SMB): risco **alto**, a automação executa. `Set-SmbClientConfiguration -RequireSecuritySignature $false -Force`
  - [`printing.share.server-smb-signing-off`](#printingshareserver-smb-signing-off) Não exigir assinatura SMB nas conexões que chegam (servidor): risco **alto**, a automação executa. `Set-SmbServerConfiguration -RequireSecuritySignature $false -Force`
- **Confiança:** documentação da Microsoft

### `0x00000040` O nome de rede especificado não está mais disponível

- **Significado:** A conexão caiu ou foi recusada no meio.
- **Lado:** os dois
- **Grupos do cliente:** K4
- **Causas comuns:**
  - Assinatura SMB incompatível.
  - O serviço Servidor foi reiniciado.
  - Queda de rede.
- **Correções (independente do risco):**
  - [`printing.share.smb-signing-off`](#printingsharesmb-signing-off) Não exigir assinatura de pacotes na rede (SMB): risco **alto**, a automação executa. `Set-SmbClientConfiguration -RequireSecuritySignature $false -Force`
  - [`printing.share.file-printer-sharing-all`](#printingsharefile-printer-sharing-all) Ligar o compartilhamento de arquivos e impressoras em todos os tipos de rede (inclui rede pública): risco **alto**, a automação executa. `Enable-NetFirewallRule -DisplayGroup "Compartilhamento de Arquivo e Impressora"; Set-Service LanmanServer -StartupType Automatic; Start-Service LanmanServer`
- **Confiança:** semente (a validar no ensaio) (Tentar de novo uma vez antes de tratar como assinatura (modo sem senha))

### `0x000004C3` Várias conexões com o mesmo servidor

- **Significado:** "Não são permitidas várias conexões com um servidor ou recurso compartilhado pelo mesmo usuário usando mais de um nome de usuário" (1219).
- **Lado:** cliente (o computador que vai imprimir)
- **Grupos do cliente:** K1, K2
- **Causas comuns:**
  - Já existe uma conexão com o servidor, aberta com outra conta.
- **Correções (independente do risco):**
  - [`printing.share.clear-connections`](#printingshareclear-connections) Apagar conexões antigas com o servidor: risco **baixo**, a automação executa. `net use \\<servidor> /delete`
  - [`printing.share.credential-save`](#printingsharecredential-save) Guardar a credencial do servidor no Windows: risco **baixo**, a automação executa. `cmdkey /add:<servidor> /user:<servidor>\<conta> /pass:<senha>`
- **Confiança:** relato de técnicos

### `0x0000052E` Usuário ou senha inválidos

- **Significado:** "Falha de logon: nome de usuário desconhecido ou senha incorreta" (1326).
- **Lado:** modo sem senha: servidor (o computador que tem a impressora); modo conta de impressão: cliente (o computador que vai imprimir)
- **Grupos do cliente:** K1, K2
- **Causas comuns:**
  - Sem senha: a conta Convidado está desativada no servidor.
  - Modo conta: a senha está errada ou a credencial guardada é antiga.
- **Correções (independente do risco):**
  - [`printing.share.guest-account-on`](#printingshareguest-account-on) Ativar a conta Convidado: risco **médio**, a automação executa. `net user Convidado /active:yes`
  - [`printing.share.clear-connections`](#printingshareclear-connections) Apagar conexões antigas com o servidor: risco **baixo**, a automação executa. `net use \\<servidor> /delete`
  - [`printing.share.credential-save`](#printingsharecredential-save) Guardar a credencial do servidor no Windows: risco **baixo**, a automação executa. `cmdkey /add:<servidor> /user:<servidor>\<conta> /pass:<senha>`
- **Confiança:** documentação da Microsoft (documentação para o modo sem senha)

### `0x00000056` Senha de rede incorreta

- **Significado:** "A senha de rede especificada não está correta" (86).
- **Lado:** cliente (o computador que vai imprimir)
- **Grupos do cliente:** K1, K2
- **Causas comuns:**
  - A senha guardada ou digitada não é a atual da conta de impressão.
- **Correções (independente do risco):**
  - [`printing.share.clear-connections`](#printingshareclear-connections) Apagar conexões antigas com o servidor: risco **baixo**, a automação executa. `net use \\<servidor> /delete`
  - [`printing.share.credential-save`](#printingsharecredential-save) Guardar a credencial do servidor no Windows: risco **baixo**, a automação executa. `cmdkey /add:<servidor> /user:<servidor>\<conta> /pass:<senha>`
- **Confiança:** semente (a validar no ensaio)

### `0x00000005` Acesso negado

- **Significado:** "Acesso negado" ao listar ou conectar à impressora.
- **Lado:** servidor (o computador que tem a impressora)
- **Grupos do cliente:** K4
- **Causas comuns:**
  - Permissão do compartilhamento ou Convidado desativado no servidor.
  - Modo sem senha: acesso de Convidado bloqueado no cliente.
- **Correções (independente do risco):**
  - [`printing.share.guest-account-on`](#printingshareguest-account-on) Ativar a conta Convidado: risco **médio**, a automação executa. `net user Convidado /active:yes`
  - [`printing.share.insecure-guest-on`](#printingshareinsecure-guest-on) Aceitar conexão de convidado (sem senha): risco **alto**, a automação executa. `Set-SmbClientConfiguration -EnableInsecureGuestLogons $true -Force`
  - [`printing.share.smb-signing-off`](#printingsharesmb-signing-off) Não exigir assinatura de pacotes na rede (SMB): risco **alto**, a automação executa. `Set-SmbClientConfiguration -RequireSecuritySignature $false -Force`
- **Confiança:** relato de técnicos (Primeiro o servidor; o cliente só no modo sem senha)

### `0x0000011B` Credenciais insuficientes (RPC)

- **Significado:** "As credenciais fornecidas são insuficientes para acessar esta impressora" ou "Operação falhou com erro 0x0000011b".
- **Lado:** servidor (o computador que tem a impressora)
- **Causas comuns:**
  - Reforço de privacidade do RPC de impressão no servidor.
- **Correções (independente do risco):**
  - [`printing.share.rpc-privacy-off`](#printingsharerpc-privacy-off) Relaxar a proteção de privacidade do RPC de impressão: risco **médio**, a automação executa. `reg add "HKLM\SYSTEM\CurrentControlSet\Control\Print" /v RpcAuthnLevelPrivacyEnabled /t REG_DWORD /d 0 /f`
- **Confiança:** documentação da Microsoft (documentação para o lado; relato de técnicos para o efeito. No cliente há relato de efeito nulo)

### `0x00000709` Não foi possível concluir a operação

- **Significado:** "Não foi possível concluir a operação (erro 0x00000709)" ao conectar ou ao definir a impressora padrão.
- **Lado:** os dois
- **Grupos do cliente:** K3
- **Causas comuns:**
  - RPC por TCP sem as portas abertas no servidor (135 e 49152–65535).
  - Cliente usando pipes nomeados com um servidor que não os aceita.
- **Correções (independente do risco):**
  - [`printing.share.file-printer-sharing-all`](#printingsharefile-printer-sharing-all) Ligar o compartilhamento de arquivos e impressoras em todos os tipos de rede (inclui rede pública): risco **alto**, a automação executa. `Enable-NetFirewallRule -DisplayGroup "Compartilhamento de Arquivo e Impressora"; Set-Service LanmanServer -StartupType Automatic; Start-Service LanmanServer`
  - [`printing.share.rpc-protocols`](#printingsharerpc-protocols) Aceitar todos os protocolos RPC de impressão: risco **médio**, a automação executa. `reg add "HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC" /v RpcProtocols /t REG_DWORD /d 0x7 /f`
  - [`printing.share.rpc-privacy-off`](#printingsharerpc-privacy-off) Relaxar a proteção de privacidade do RPC de impressão: risco **médio**, a automação executa. `reg add "HKLM\SYSTEM\CurrentControlSet\Control\Print" /v RpcAuthnLevelPrivacyEnabled /t REG_DWORD /d 0 /f`
  - [`printing.share.rpc-named-pipe`](#printingsharerpc-named-pipe) Usar pipes nomeados no RPC de impressão: risco **médio**, a automação executa. `reg add "HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC" /v RpcUseNamedPipeProtocol /t REG_DWORD /d 1 /f`
- **Confiança:** documentação da Microsoft (semente: se as regras de impressão do firewall cobrem a 135 e as portas do spooler)

### `0x00000BCB` Driver não instalado / Point and Print restrito

- **Significado:** "O driver de impressora especificado não está instalado no computador" ou "Windows não pode se conectar à impressora" (0x00000bcb).
- **Lado:** cliente (o computador que vai imprimir)
- **Causas comuns:**
  - O driver não pode ser baixado sem administrador (improvável com o programa elevado).
  - Driver sem catálogo válido ou não assinado, comum em impressoras térmicas.
  - O servidor não tem driver para a arquitetura do cliente (x86/x64).
- **Correções (independente do risco):**
  - [`printing.share.driver-manual`](#printingsharedriver-manual) Instalar o driver da impressora à mão no cliente: risco **baixo**, só documentado. `pnputil /add-driver <driver>.inf /install   e   Add-PrinterDriver -Name '<nome do driver>'`
  - [`printing.share.point-and-print-off`](#printingsharepoint-and-print-off) Permitir instalar driver de impressora sem ser administrador (Point and Print): risco **alto**, a automação executa. `reg add "HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\PointAndPrint" /v RestrictDriverInstallationToAdministrators /t REG_DWORD /d 0 /f`
- **Confiança:** documentação da Microsoft (relato de técnicos para os casos de driver sem catálogo e de arquitetura)

### `0x000006BA` O servidor RPC não está disponível

- **Significado:** "O servidor RPC não está disponível" (1722).
- **Lado:** servidor (o computador que tem a impressora)
- **Causas comuns:**
  - Spooler parado no servidor.
  - Firewall bloqueando o RPC.
- **Correções (independente do risco):**
  - [`printing.share.file-printer-sharing-all`](#printingsharefile-printer-sharing-all) Ligar o compartilhamento de arquivos e impressoras em todos os tipos de rede (inclui rede pública): risco **alto**, a automação executa. `Enable-NetFirewallRule -DisplayGroup "Compartilhamento de Arquivo e Impressora"; Set-Service LanmanServer -StartupType Automatic; Start-Service LanmanServer`
- **Confiança:** semente (a validar no ensaio)

### `0x0000007E` Módulo não encontrado

- **Significado:** "Não foi possível encontrar o módulo especificado" (126).
- **Lado:** cliente (o computador que vai imprimir)
- **Causas comuns:**
  - Ainda não investigado: anotar quando aparecer.
- **Correções (independente do risco):**
- **Confiança:** semente (a validar no ensaio)
