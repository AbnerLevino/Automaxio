# Redesenho do "Impressora não imprime" no estilo de app do macOS (2026-12-30)

Referência visual aprovada pelo autor: canvas "Automaxion — Impressora não imprime"
(https://claude.ai/artifact/Wfnwh1Wp5sZ1o1pHHR2MMT), seis telas: escolher, encontrei o problema, corrigindo,
impressora pronta, saiu certo?, cinto de utilidades.

## Problema da tela de hoje
Duas colunas com o mesmo peso (as 7 verificações tomam a esquerda e a ação fica espremida à direita), texto de técnico na
tela do cliente ("Nenhum dos 1 dispositivo(s)", bloco de terminal), cartão da causa com 7 linhas, cartão da impressora abaixo
da dobra depois da correção, duas identidades (aurora nas boas-vindas, cinza chapado no quadro).

## Decisões
1. **Estilo de app do macOS**, traduzido para WPF: texto de 13 px, listas agrupadas (caixa branca, cantos de 12 px, traços
   finos entre linhas), ícones em quadradinhos coloridos, botões baixos com o principal à direita, azul `#007AFF` só no que é
   clicável, verde `#34C759`, laranja `#FF9500`, vermelho `#FF3B30`, fundo `#F5F5F7`. Fonte: Segoe UI Variable (Windows).
   Os botões de janela continuam os do Windows (nada de "semáforo" do macOS).
2. **Header flutuante e arredondado** (cartão translúcido com margem), com o nome e a ajuda à esquerda, o **cinto de
   utilidades** no meio (ícone + rótulo pequeno) e o protocolo clicável para copiar à direita.
3. **Trilha de etapas compacta**, horizontal, à esquerda, sem fundo: Escolher → Verificar → Corrigir → Testar → Concluir.
4. **A ação no centro** (coluna larga à esquerda) e **as verificações compactas à direita**: o que está ok fica pequeno, só o
   problema se destaca. O técnico (comando equivalente, antes → depois) vai para "Detalhes técnicos", fechado.
5. **Progresso sem porcentagem** (o `pnputil` não informa): barra indeterminada e lista de passos.
6. "Recomeçar" fica dentro do fluxo, não no header.

## Cinto de utilidades (decisão do autor: no header do cliente, inclusive ferramentas de administrador)
Lista fixa (`QuickTools`), cada atalho com um comando fixo do Windows; nada digitado pela pessoa:

| Atalho | Comando | Precisa de impressora | Administrador |
|---|---|---|---|
| Impressoras e scanners | `ms-settings:printers` | não | não |
| Dispositivos e Impressoras | Windows 11: `explorer shell:::{A8A91A66-3A7D-4424-8D24-04E180695C7A}` (no 11 o `control printers` manda para as Configurações) · Windows 10 e anteriores: `control printers` | não | não |

O "Impressoras" à vista na barra depende do Windows (build ≥ 22000 = Windows 11): no 11 abre as Configurações, no 10 e
anteriores abre o Painel de Controle; o outro fica no menu "Mais".
| Fila de impressão | `rundll32 printui.dll,PrintUIEntry /o /n "<fila>"` | sim | herda |
| Propriedades da impressora | `… /p /n "<fila>"` | sim | herda |
| Preferências de impressão | `… /e /n "<fila>"` | sim | herda |
| Página de teste do Windows | `… /k /n "<fila>"` | sim | herda |
| Gerenciador de Dispositivos | `mmc devmgmt.msc` | não | sim |
| Serviços | `mmc services.msc` | não | sim |
| Gerenciamento de Impressão | `mmc printmanagement.msc` (só se existir; o Windows Home não tem) | não | sim |
| Eventos de impressão | `eventvwr.msc /c:Microsoft-Windows-PrintService/Operational` (e `/Admin`) | não | sim |
| Pasta dos relatórios | `explorer <pasta>` | não | não |

Regras: executável sempre pelo caminho completo em `System32`; argumentos um a um (`ProcessStartInfo.ArgumentList`), nunca
texto colado; o nome da fila passa por `ElevatedProtocol.IsValidPrinterName`; atalhos da impressora só ativos depois da
escolha; atalho cujo programa não existe não aparece. Cada atalho aberto vira uma nota técnica na linha do tempo
(relatório continua 1.4). Ao voltar para a janela, as 7 verificações são relidas (fase posterior).

## Fases (um commit por unidade)
1. Este documento + `SECURITY.md`.
2. Catálogo `QuickTools` (regra pura) + `WindowsToolLauncher` + testes.
3. Tema (`Theme.xaml`) no estilo macOS.
4. Header flutuante com o cinto + trilha de etapas.
5. Quadro reorganizado (ação à esquerda, verificações compactas à direita, detalhes técnicos fechados).
6. Registro dos atalhos no relatório e releitura ao voltar.
Conferência visual por fotos da janela em modo demonstração a cada fase de tela.
