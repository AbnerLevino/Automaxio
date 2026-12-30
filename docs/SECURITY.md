# Segurança

## Diagnóstico: somente leitura

- Toda investigação só lê o computador (consultas WMI `SELECT`, leitura de estado de serviços e, na conexão da impressora, a lista de dispositivos e chaves de registro; ver a seção "Conexão da impressora").
- Não exige administrador. Se faltar permissão, a fonte é marcada `PermissionDenied` e o resultado vira `Inconclusive`; o programa não trava.
- Não executa comandos arbitrários: a única entrada é o id de um diagnóstico já registrado.
- Não coleta nomes de documentos da fila, conteúdo de arquivos, credenciais ou senhas.
- Não chama serviços externos nem IA. O único envio pela rede é o do relatório ao painel do suporte, e só quando a instalação está configurada para isso (seção abaixo).

## Envio do relatório ao painel do suporte

Até a versão 1.3 do relatório, nada saía da máquina. Agora, **por decisão explícita do projeto**, o relatório de cada atendimento pode ser enviado ao servidor do painel (`Server.Api`), para o suporte ver o que a automação fez sem entrar na máquina do cliente.

- **Desligado por padrão.** Só envia se existir `automaxion.config.json` ao lado do programa (ou as variáveis `AUTOMAXION_SERVIDOR`, `AUTOMAXION_CLIENTE`, `AUTOMAXION_CHAVE`). Sem isso, o relatório fica só em memória, como antes.
- **O que sai:** o relatório JSON (seção "Dados que aparecem no relatório") mais a origem: código do cliente, nome do computador, versão do programa e se é demonstração. **Não sai:** usuário do Windows, nomes de documentos, conteúdo de arquivos, credenciais.
- **Como sai:** `POST /api/relatorios` com a chave da instalação no cabeçalho `X-Installation-Key`. O servidor aceita só se a chave for a **do cliente que o relatório declara**: uma máquina não envia em nome de outro cliente. No servidor, a chave é guardada como hash SHA-256 e comparada em tempo constante.
- **Criptografia:** HTTP sem criptografia só é aceito para o próprio computador (`localhost`). Para a rede, o programa exige `https://`, salvo a opção de desenvolvimento `permitirHttpNaRede` / `AUTOMAXION_DEV_HTTP=1`. Do lado do servidor, escutar na rede é opção explícita (`Painel:ListenOnNetwork`), e HTTP vindo da rede exige `Painel:AllowHttpOnNetwork`, que aparece como aviso no log e no painel. Nunca use essas opções fora de uma rede de teste sua.
- **Caixa de saída:** antes de qualquer envio, o relatório é gravado em `%LOCALAPPDATA%\Automaxion\caixa-de-saida` (gravação atômica). Sem conexão, ele espera e é reenviado ao abrir o programa e a cada 5 minutos. O servidor ignora reenvios do mesmo `reportId`. O que o servidor recusa por formato vai para `recusados\` e não é reenviado. A pasta é do perfil do usuário: quem usa a máquina pode ler os relatórios dela (eles contêm o mesmo que a tela mostrou).
- **A tela diz a verdade:** "serão enviados" até o servidor confirmar, e só então "foram enviados".
- **Painel sem login, por enquanto:** nesta etapa o servidor roda só na máquina do autor, com dados de demonstração e máquinas de teste próprias. Dados de clientes reais **não** devem ser enviados a um servidor pessoal. O login dos técnicos vem antes de qualquer uso fora disso.

## Atendimento aberto, inatividade e abandono

- Com um atendimento aberto, o X **esconde** a janela (ícone na área de notificação) em vez de encerrar. Abrir o programa de novo traz a mesma janela (instância única por sessão do Windows).
- Uma pergunta sem resposta por 15 minutos (configurável) encerra o atendimento como **abandonado**. Nada mais é alterado no computador, e o relatório parcial vai para o suporte.
- **Sem envio configurado (2026-12-30):** o exe único levado ao cliente sem `automaxion.config.json` guardava o relatório só na memória (perdido ao fechar). Agora ele é gravado em `%LOCALAPPDATA%\Automaxion\relatorios` (mesma gravação atômica e mesmos rascunhos da caixa de saída), **sem origem** (sem cliente nem nome da máquina) e **nunca enviado**: é para o técnico copiar no fim do acesso remoto. A tela mostra o caminho. Relatórios com mais de 30 dias são apagados ao abrir. No modo demonstração nada é gravado. Atenção: no exe "sempre administrador", se o UAC foi aprovado com **outra conta**, a pasta é a do perfil dessa conta (por isso o caminho aparece na tela).
- A cada passo, um rascunho do atendimento fica na caixa de saída. Se o computador desligar no meio, o rascunho vira relatório de abandono na próxima abertura (depois do limite de inatividade mais 5 minutos).
- Uma correção cuja confirmação demorou 1 minuto ou mais **confere a condição de novo** antes de executar: o computador pode ter mudado enquanto a pergunta esperava.

## Correções: só com confirmação, uma ação nomeada por vez

- Nenhuma alteração acontece sem uma confirmação explícita do usuário, em linguagem simples, e sem a pré-condição ainda valer.
- Cada ação tem nível: **N1** (usuário comum, reversível), **N2** (exige administrador, reversível), **N3** (exige administrador e pode apagar dados do usuário, com aviso destacado).
- Depois de executar, o programa **lê o estado de novo** de forma independente. "Resolvido" só sai dessa leitura ou da resposta do usuário, e o relatório diz qual das duas foi usada.
- Toda tentativa, inclusive a recusada, vai para a auditoria (hoje em memória) e para o relatório (`actions`).
- Ações hoje: retomar impressora pausada (N1), imprimir página de teste (N1; documento comum pelo `PrintDocument`, como o usuário, no papel padrão da fila), reiniciar o serviço de impressão (N2, pelo executor elevado), instalar o driver da Argox OS-214 plus (N2, pelo executor elevado).

## Executor elevado (fase E)

O app roda como **usuário comum**. Só um programa separado e pequeno, `Host.Elevated`, ganha poder de administrador.

- **Quem aprova:** o Windows. O aviso do UAC é mostrado pelo sistema (verbo `runas`) e a senha do administrador é digitada nele; este programa **nunca vê nem guarda a senha**. Cada ação aprovada gera um aviso novo, e o executor termina ao acabar.
- **Lista fixa:** o executor só aceita ids de `ElevatedProtocol.AllowedActions`, com parâmetros validados (ids só com letras minúsculas, dígitos, ponto e hífen; nomes de impressora sem aspas, sem caracteres de controle). Não interpreta comando livre. O serviço mexido (`Spooler`) é fixo no código e nunca vem do pedido.
- **Não confia no chamador:** valida o pedido inteiro, confere por conta própria que está elevado e revalida a condição de agir antes de tocar em qualquer coisa. Pedido inválido tem sempre o mesmo código (20), elevado ou não.
- **Resultado só pelo código de saída** (0 feito, 10 falhou, 20 recusou, 21 condição não existe mais, 22 sem elevação, 23 pacote ausente, 24 pacote não confiável). Nada fora do código decide o que a janela diz: o efeito é confirmado relendo o Windows.
- **Evidência por arquivo, só na pasta do executor (2026-12-23):** a instalação de driver devolve também a saída do `pnputil`, se o driver ficou no spooler e o motivo de um 3010 lido do `setupapi.dev.log`. Isso vai para `resultados\<pedido>.json` **dentro da pasta do próprio executor**, que já é obrigatoriamente protegida. O nome do arquivo é o `--pedido` que a janela manda: exatamente 32 dígitos hexadecimais minúsculos, senão o pedido inteiro é recusado. Antes de gravar, o executor confere de novo que a pasta não pode ser alterada por usuário comum (`ExecutableTrust.CheckFolder`); se puder (modo de desenvolvimento), não grava. Nunca há escrita em caminho escolhido ou alterável por usuário comum, que é o risco clássico de um processo elevado. A janela só lê (até 64 KB) e põe o texto em `actions[].executionOutput`; arquivo ausente ou estragado = sem evidência, e a ação vale igual. Arquivos com mais de 1 dia são apagados pelo executor.
- **Local protegido:** antes de lançar, o app confere que o executor existe e que **nem o arquivo, nem a pasta, nem as pastas acima** podem ser alterados por quem não é administrador (`ExecutableTrust`). Senão, recusa **sem mostrar o aviso do Windows**: aprovar o aviso para um executável que um usuário comum possa trocar entregaria poder de administrador a ele. Pastas acima só contam se permitirem apagar/renomear, mudar permissões ou tomar posse (criar itens em `C:\` todo usuário pode, e isso não troca uma pasta que já existe).
- **Pacote de driver embutido no exe único (2026-12-30):** quando não existe `drivers\` ao lado do executor, o exe "sempre administrador" publicado com `-p:AutomaxionDrivers=<pasta>` extrai **só o pacote da ação pedida** para `%ProgramData%\Automaxion-driver-<guid>`. A pasta é criada com nome aleatório e **permissão explícita** (Sistema e Administradores, herança desligada, porque o `ProgramData` dá escrita a Usuários nas subpastas); se já existir, ou se o dono não for Administradores/Sistema, recusa. Arquivos gravados com "criar novo", só com caminho relativo simples. Depois vale tudo o que já vale para a pasta ao lado (`ExecutableTrust`, assinatura do `.cat` com o signatário exato, `pnputil`), e a pasta é apagada no fim, dando certo ou não. Desenho: `docs/superpowers/specs/2026-12-30-driver-embutido-no-exe-design.md`.
- **Modo de desenvolvimento:** `AUTOMAXION_DEV_ELEVATED=1` libera uma pasta comum (como `bin\Debug`), e o resultado da ação leva o aviso "executor em pasta sem proteção". Nunca use em máquinas dos usuários.
- **Aprovação recusada:** o app mostra "Para continuar é preciso a aprovação de um administrador. Nada foi alterado." e oferece tentar de novo sem repetir a primeira pergunta.

## Compartilhamento de impressora e modo administrador permanente (2026-12-18)

Três ajudas: "Compartilhar impressora" (no computador que tem a impressora), "Conectar a uma impressora compartilhada" (no que vai imprimir) e "Restaurar proteções" (o histórico). Especificação: anexos A (catálogo) e B (fluxo) em `docs/superpowers/specs/2026-12-18-*`. Todos os comandos, com descrição, risco e confiança: **`docs/CATALOGO-COMPARTILHAMENTO.md`** (gerado do `knowledge.json`).

**Muda uma regra anterior.** O app deixa de rodar sempre como usuário comum: o exe **publicado com `-p:AutomaxionAdmin=true`** leva o manifesto `requireAdministrator` e pede o aviso do Windows (UAC) **uma vez, ao abrir**. Nesse exe o programa inteiro é administrador, e as ações da lista fixa do executor rodam dentro do próprio processo (`InProcessElevatedExecutor`, mesma lista, mesmos parâmetros validados, mesma revalidação). O `dotnet run` e a compilação comum continuam como usuário comum. Motivo: o compartilhamento muda várias coisas em sequência (registro, contas, serviço) e um aviso por mudança não é viável. Consequência: **quem não tem credencial de administrador não consegue abrir esse exe.**

**Compensações (o que continua valendo):**
- Nenhuma porta é aberta por este programa para escutar, nenhum comando em texto livre, nenhum PowerShell como motor. A decisão só escolhe a sequência entre passos NOMEADOS do catálogo, validado ao carregar.
- Entrada da pessoa validada: endereço, nome de compartilhamento e **cada campo do código de conexão** (vem de fora: é recusado se algo não bate).
- **Código de conexão** (`AMX1:…`): nome, IPs, compartilhamento, modo, edição e build do servidor, passos aplicados e horário. **Nunca a senha.** Não é cifrado nem assinado: é só texto codificado. Quem o alterar pode, no máximo, apontar o cliente para outro computador, onde o Windows ainda exigirá as confirmações e credenciais.
- Antes de qualquer mudança que reduz proteção, **uma confirmação lista tudo** com o risco. Cada passo é **lido de volta** antes de dizer que foi aplicado.
- Se o computador está em um **domínio**, o programa avisa e para; só continua se o técnico mandar.
- Erro que é do servidor **nunca** muda nada no cliente. No cliente, a única ativação sem depender de erro é a da rede (descoberta e compartilhamento de arquivos e impressoras, em todos os perfis, **inclusive pública**), com confirmação própria e aviso em notebook.
- **Histórico de alterações** (`%ProgramData%\Automaxion\historico-compartilhamento.json`): antes e depois de cada mudança, nunca senha. **Desfazer nunca reduz a proteção:** o firewall só pode ser desligado, um serviço só pode ficar mais restrito, o registro só volta ao valor seguro do catálogo, e linha que peça o contrário é recusada e fica registrada. Não há permissão especial no arquivo; é essa conferência que impede um arquivo adulterado de virar ataque. Arquivo corrompido é guardado à parte.
- **Senhas:** a conta `automaxion-print` é **comum** (sem administrador), com **senha gerada** (16 caracteres, aleatório criptográfico), mostrada uma vez no servidor. No cliente, a senha digitada vai direto ao Gerenciador de Credenciais.
- **O relatório guarda:** código de cada erro, passos e grupos, versão do catálogo, modo, edição e build dos dois lados, resultado da sondagem e o **nome** do servidor (só quando foi usado um nome). **Não guarda:** IP, senha, nem o que a pessoa digitou.

**O que os passos fazem (detalhe e risco no catálogo):** os de risco **alto** reabrem brechas conhecidas (Convidado sem senha, assinatura SMB não exigida, firewall aberto em rede pública). O **modo conta de impressão** é o que menos reduz proteção e é o recomendado na janela. Instalar driver sem ser administrador (`point-and-print-off`, PrintNightmare) ficou só documentado, fora de todos os grupos.

**Limites conhecidos (não verificados em máquina real):**
- Chaves de registro e códigos de erro são **semente** a confirmar no ensaio (`docs/ENSAIO-COMPARTILHAMENTO.md`). `Platform.Windows/Sharing` só foi testado com o computador falso.
- Um antivírus/EDR pode bloquear ou apagar o exe: ele não é assinado e mexe em registro, contas e SMB.
- Impressora conectada e credencial salva são **por usuário do Windows**: se o administrador do UAC for outra conta que a do cliente, a conexão aparece para o administrador.
- Passos de risco alto deixam o computador menos protegido **depois** que o técnico sai: use o histórico quando o motivo acabar.
- Trocar o servidor para o modo conta não desativa sozinho a conta Convidado que o modo sem senha ligou.
- Se o processo do Windows para conectar travar, o programa para de esperar em 90 s, mas a chamada segue por trás.

## Conexão da impressora (2026-12-21)

Desenho: `docs/superpowers/specs/2026-12-21-conexao-da-impressora-design.md`. A verificação de conexão passa a olhar se a impressora **está conectada**, e não só o que o Windows diz da fila.

- **Fatia USB (leitura local):** lê a lista de dispositivos USB de impressão **inclusive os que não estão presentes** (API de dispositivos do Windows, só consulta) e as chaves `HKLM\SYSTEM\CurrentControlSet\Enum\USBPRINT\...\Device Parameters` (só leitura) para ligar a fila (porta `USB00x`) ao dispositivo. Não escreve nada, não liga log do Windows, não para serviço. Esperado funcionar sem administrador; **a confirmar no ensaio**.
- **O relatório guarda** o nome da fila, se o dispositivo está presente ou ausente e as datas da última chegada e da última remoção. **Não guarda** o identificador da instância do dispositivo (pode conter o número de série do USB).
- **Identificação do modelo (2026-12-22, leitura local):** além do acima, lê **IDs de hardware e IDs compatíveis** dos dispositivos USB de impressão, o **VID/PID** do dispositivo USB "pai" (tirados do identificador da instância; o número de série, que vem depois, nunca é lido) e os **dispositivos USB presentes com código de erro** (a impressora conectada sem driver aparece aí, não como impressora). Só consulta, sem administrador esperado. Script de coleta só leitura: `tools/ensaio/coletar-impressoras.ps1` (troca o número de série por `<serie>` e não grava usuário nem nome da máquina; o nome da fila vai como o Windows mostra). O que se identifica é guardado como observação técnica da linha do tempo (`type = connection-check`: nome da fila, porta, modelo, de onde veio, VID/PID, código de erro); **nem o identificador da instância nem o nome de outros dispositivos USB (mouse, teclado) vão ao relatório**: só entra USB da classe impressora com erro. O relatório continua **1.4**.
- **Fatia compartilhada (ainda não construída):** vai fazer tráfego de rede a partir do computador do cliente (o servidor responde? o compartilhamento existe?). Esta seção será atualizada **antes** de ela ser escrita.
- **Limite:** nada disso foi verificado em máquina real além da sonda de leitura de 2026-12-21; ver o ensaio com a impressora conectada e desconectada.

## Cinto de utilidades no header (2026-12-30)

Decisão do autor: o header da janela do cliente tem atalhos para ferramentas do Windows, **inclusive de administrador**
(Gerenciador de Dispositivos, Serviços, Gerenciamento de Impressão, Visualizador de Eventos). No exe "sempre administrador"
elas abrem **elevadas**: se o UAC foi aprovado por um técnico, quem estiver na frente do computador passa a ter essas
ferramentas com poder de administrador enquanto a janela estiver aberta. O risco foi aceito pelo autor; as compensações:
- **Lista fixa** (`QuickTools`): cada atalho é um executável com caminho completo em `System32` e argumentos fixos, passados
  um a um (`ArgumentList`), nunca texto colado nem comando livre. Nenhum atalho abre prompt de comando, PowerShell ou regedit.
- O único parâmetro variável é o **nome da fila**, validado por `ElevatedProtocol.IsValidPrinterName`.
- Cada atalho aberto **vai para o relatório** (nota técnica na linha do tempo, com horário e nome do atalho).
- O menu marca com um escudo os que abrem como administrador e diz que tudo fica registrado.
Desenho: `docs/superpowers/specs/2026-12-30-redesenho-macos-design.md`.

## Dados que aparecem no relatório

Nome e identificador de dispositivos de impressão e nomes de filas instaladas. O identificador pode conter o número de série de um dispositivo USB. O relatório inclui ainda as ações tentadas e, se o usuário avaliar, a nota e o **comentário livre** (até 500 letras), que pode conter dado pessoal. Trate o JSON como informação interna ao compartilhá-lo.

## Limitações conhecidas

- O relatório não é assinado nem criptografado em repouso (caixa de saída e banco do painel).
- A chave da instalação fica em texto no `automaxion.config.json`: quem lê o arquivo pode enviar relatórios em nome daquele cliente. Na implantação real, o arquivo deve ficar numa pasta protegida, como o executor elevado.
- As chaves de `Server.Api/appsettings.Development.json` são públicas (estão no repositório) e servem só para desenvolvimento.
- Se o WMI estiver comprometido ou adulterado, os dados refletirão isso.
- A confiabilidade do resultado depende do que o Windows reporta; ver `limitations` em cada relatório.
- O executor não é assinado digitalmente, e a distribuição (instalador em pasta protegida, assinatura) ainda não foi desenhada: depende de como será implantado. O exe único "sempre administrador" (seção do compartilhamento) também não é assinado.
- A aprovação real do UAC não é automatizável; ela é validada pelo roteiro manual `tools/Test-Elevacao.ps1`.
