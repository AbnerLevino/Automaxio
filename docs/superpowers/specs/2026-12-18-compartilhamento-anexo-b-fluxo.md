# Anexo B — Fluxo do compartilhamento entre servidor e cliente

Data: 2026-12-18 · Estado: **especificação** (ainda não implementado) · Usa o [Anexo A — catálogo](2026-12-18-compartilhamento-anexo-a-catalogo.md) para os erros, os comandos e os grupos (G1–G4 no servidor, K1–K4 no cliente).

**Servidor** é o PC com a impressora conectada fisicamente. **Cliente** é o PC que vai imprimir pela rede. O técnico atende os dois por duas sessões de AnyDesk.

Convenção: **[tela]** o que a pessoa vê · **[baixo]** o que roda · **[confere]** verificação · **[hist]** histórico · **[rel]** relatório.

## Visão geral

```mermaid
sequenceDiagram
    actor T as Técnico
    participant S as Janela do servidor
    participant C as Janela do cliente
    T->>S: Sessão 1: abrir, escolher impressora e modo
    S->>S: G1 compartilhar, G2 rede, G3 modo, G4 spooler (+ restart)
    S->>S: Verificação de fora (lista, 445, página de teste)
    S-->>T: Cartão: código de conexão (+ senha à parte no modo conta)
    T->>C: Sessão 2: colar o código
    C->>C: Sondagem (nome, 445, domínio, edição/build)
    C->>S: Tentativa de conexão (SMB/RPC)
    alt Conectou
        C-->>T: Página de teste e fechamento
    else Erro do lado do servidor
        C-->>T: "Resolva no computador da impressora: ..."
        T->>S: Reaplicar preparo
        T->>C: Tentar de novo
    else Erro do lado do cliente
        C->>C: Confirmação, grupo K, restart se preciso, nova tentativa
    end
```

## Sessão 1 — servidor

| Etapa | O que acontece |
|---|---|
| **S0** | Abrir o exe → UAC uma vez. **[rel]** versão, edição e build do Windows. |
| **S1** | Domínio? **[baixo]** `NetGetJoinInformation` + `NetGetAadJoinInformation`. Se for domínio: **[tela]** "rede gerenciada por política; os ajustes podem ser desfeitos" → **para**. O técnico pode escolher "continuar mesmo assim". |
| **S2** | Escolher a impressora (lista sempre, virtuais marcadas). |
| **S3** | **G1** compartilhar → **[confere]** `Win32_Printer.Shared` + `NetShareEnum` local lista o nome. **[hist]** 1 linha. |
| **S4** | Escolher o modo. **[tela]** explica: **"Sem senha"** é rápido, mas clientes Windows 11 24H2 Pro vão precisar desligar 2 proteções. **"Conta de impressão"**: o cliente só guarda a senha, nada é desligado nele. Se o servidor já estava preparado no outro modo, avisa o que muda para os clientes já conectados. |
| **S5** | Confirmação única listando G2, G3 e G4 com o risco de cada um ("Ver mais" estilo terminal em cada passo). Se for notebook: aviso de portas abertas também em rede pública. |
| **S6** | **G2** rede → serviços automáticos e ligados, regras nos 3 perfis. **[confere]** `IsRuleGroupEnabled`; porta 445 escutando. |
| **S7** | **G3** do modo. Sem senha: Convidado + `forceguest` (+ assinatura de entrada se o servidor for 24H2 Pro/Ent/Edu). Conta: `forceguest=0` + criar a conta, ou redefinir a senha se ela já existe. Restart do LanmanServer se algum passo pedir. **[confere]** cada valor lido de volta. |
| **S8** | **G4** spooler → `RpcProtocols=7` + `RpcAuthnLevelPrivacyEnabled=0` → **um** restart. **[confere]** valores + spooler `Running`. |
| **S9** | Verificação de fora: compartilhamento listado, 445 escutando, spooler rodando, página de teste ("saiu?"). Se falhar aqui, **para**: não adianta ir ao cliente com o servidor quebrado. |
| **S10** | Cartão: **código de conexão** (nome, IPs, compartilhamento, modo, edição/build do servidor, grupos aplicados, momento do preparo) + **senha em campo separado** (modo conta). **[rel]** nome do servidor, modo, passos; nunca IP nem senha. |

## Sessão 2 — cliente

| Etapa | O que acontece |
|---|---|
| **C0** | Abrir o exe → UAC. |
| **C1** | Domínio? (igual ao S1). |
| **C2** | Colar o código (ou digitar nome/IP). Código inválido ou de versão desconhecida → pede de novo. |
| **C3** | **Sondagem, sem alterar nada.** O nome resolve? Se não, usa o IP do código em silêncio e registra. A 445 responde (3 s)? Se não: **[tela]** "o computador da impressora não está aceitando conexões: confira se a janela dele terminou o preparo" → [Verificar de novo] [Tentar mesmo assim] [Cancelar]. Lê também a edição/build do cliente e se é notebook. **[rel]** `TechnicalNote` "connect-probe", sem IP. |
| **C3b** | **Rede do cliente (K0).** **[confere]** descoberta de rede e compartilhamento de arquivos e impressoras nos 3 perfis, com os serviços. Já ligado → segue. Desligado → **[tela]** confirmação com o risco (rede pública; aviso se notebook) → liga e lê de volta. **[hist]** 1 linha por mudança. Recusou → segue para a tentativa sem mudar nada. |
| **C4** | **Tentativa 1** em `\\servidor\compartilhamento` (`AddPrinterConnection`, limite de 90 s). Conectou → C9. |
| **C5** | **Primeiro erro** → classificar pelo catálogo (lado + modo + sondagem). Ver os ramos abaixo. |
| **C6** | **Segundo erro** → mesma classificação (rodada 2). Passo já aplicado não se repete. |
| **C7** | **Terceiro erro do lado do cliente** → pacote: os grupos K restantes, do menor para o maior risco, com uma confirmação listando tudo, tentativa após cada grupo, para ao conectar. Erros do lado do servidor **nunca** disparam o pacote. |
| **C8** | **Desistência:** **[tela]** último erro com nome, o que já foi aplicado (com "Desfazer" no histórico) e o que fazer agora. |
| **C9** | **Conectou** → página de teste → "saiu?" → fechamento. **[rel]** cada tentativa: fase, código, grupo, restart, resultado. |

### Ramos a partir do primeiro erro (C5)

**Lado servidor** — `0x43`, `0x6BA`, `0x11B`, `0x52E`/`0x5` em modo sem senha, `0x35` com a 445 fechada:
- **[tela]** "Isso se resolve no computador da impressora: *o que fazer lá*". Nada muda no cliente.
- O técnico volta à sessão 1, corrige (a janela do servidor tem "Reaplicar preparo"), volta e clica em [Tentar de novo].

**Lado cliente** — confirmação com o erro, os passos do grupo e o risco → aplica o grupo → restart se o `effect` pedir → nova tentativa:
- `0x4C3` → K1.
- `0x52E` (modo conta) → K1 + K2.
- `0x709` → K3, só se o código diz que o servidor fez o G4. Se não fez, orienta reaplicar o G4 no servidor.
- `0x4F8`, ou `0x35` no caso especial (nome resolve, 445 aberta, modo sem senha, cliente 24H2 Pro) → K4, com o texto *"sem desativar estas proteções o Windows vai barrar o compartilhamento entre as máquinas"* e a alternativa de trocar o servidor para o modo conta.

**Lado cliente sem correção automática** — `0xBCB`, `0x7E`: para e orienta (instalar o driver à mão).

## Histórico (nas duas máquinas)

- Cada **mudança** é uma linha: data, passo, comando equivalente, antes → depois, situação (ativo/desfeito), com botão **[Desfazer]**.
- **[Desfazer tudo]** desfaz na ordem inversa. **[Copiar]** gera texto para colar no chamado.
- **Desfazer nunca reduz proteção**: uma linha que peça para "voltar" a um estado menos seguro é recusada e registrada.
- Aviso ao desfazer algo que a conexão usa: "a impressora conectada pode parar de funcionar".
- Arquivo em `%ProgramData%\Automaxion\historico-compartilhamento.json`, gravação atômica, nunca senha.

## Casos de borda

- **Cancelar no meio:** nada mais muda; o que já mudou fica no histórico; relatório parcial.
- **Recusar uma confirmação:** encerra como "não aplicado", com a orientação manual equivalente. Exceção: recusar o K0 não encerra; a tentativa de conexão acontece assim mesmo.
- **Troca de modo do servidor com clientes já conectados:** aviso de quem passa a precisar de credencial; o histórico registra.
- **Conta já existente:** redefinir a senha, avisando que os clientes antigos precisam da nova.
- **Servidor reiniciado entre a sessão 1 e a 2:** a sondagem pega (445), ou o `0x40`/`0x6BA` leva de volta ao servidor.
- **Cliente Windows 11 24H2 Home:** não exige assinatura, então o K4 vira só `insecure-guest-on`.
