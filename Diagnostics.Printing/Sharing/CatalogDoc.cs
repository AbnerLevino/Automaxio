using System.Text;
using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>
/// Gera o documento <c>docs/CATALOGO-COMPARTILHAMENTO.md</c> a partir do catálogo (<c>knowledge.json</c>): todos os comandos
/// (com descrição e risco) e todos os erros conhecidos com as correções, independente do risco. Um teste confere que o arquivo
/// do repositório é exatamente este texto, então o documento nunca fica diferente do dado.
/// </summary>
public static class CatalogDoc
{
    public static string RiskText(StepRisk risk) => risk switch { StepRisk.Low => "baixo", StepRisk.Medium => "médio", _ => "alto" };

    private static string SideText(string side) => side switch { "client" => "cliente (o computador que vai imprimir)", "server" => "servidor (o computador que tem a impressora)", _ => "os dois" };

    private static string ModeText(string mode) => mode switch { "no-password" => "sem senha", "account" => "conta de impressão", _ => "os dois" };

    private static string EffectText(string effect) => effect switch
    {
        "spooler-restart" => "depois de reiniciar o serviço de impressão",
        "server-service-restart" => "depois de reiniciar o serviço Servidor",
        _ => "na hora"
    };

    private static string SafeText(string direction) => direction switch
    {
        "off" => "desligado",
        "absent" => "removido",
        "previous" => "o estado de antes",
        "none" => "não se desfaz",
        _ => $"valor {direction["value:".Length..]}"
    };

    private static string ConfidenceText(string confidence, string? note)
    {
        var text = confidence switch { "doc" => "documentação da Microsoft", "field" => "relato de técnicos", _ => "semente (a validar no ensaio)" };
        return note is null ? text : $"{text} ({note.Replace("seed", "semente").Replace("field", "relato de técnicos").Replace("doc ", "documentação ").TrimEnd('.')})";
    }

    public static string Render(KnowledgeTable table)
    {
        var md = new StringBuilder();
        void Line(string text = "") => md.Append(text).Append('\n');

        Line("# Catálogo do compartilhamento de impressora");
        Line();
        Line($"> **Gerado** a partir de `Diagnostics.Printing/Sharing/knowledge.json` (versão **{table.Version}**). Não edite à mão: mude o JSON e rode");
        Line("> `AUTOMAXION_UPDATE_DOCS=1 dotnet test Tests --filter CatalogDocTests` para regerar. Um teste confere que este arquivo está em dia.");
        Line();
        Line("**É semente, não verdade.** Nasceu dos comandos usados à mão (Windows 11 e 10) e cada chave e cada código precisa ser confirmado no ensaio em duas máquinas.");
        Line("O banco guarda, de cada comando, **o comando, a descrição e o risco**; e de cada erro, **o que significa, o que costuma causar e as correções**, mesmo as que a automação ainda não executa.");
        Line();
        Line("## Como ler o risco");
        Line();
        Line("| Risco | Significa |");
        Line("|---|---|");
        Line("| **baixo** | não reduz proteção do computador |");
        Line("| **médio** | reduz um pouco a proteção, ou cria algo no computador (uma conta, uma regra) |");
        Line("| **alto** | reduz uma proteção importante: só quando nada mais resolve, e a pessoa confirma sabendo |");
        Line();
        Line("## Resumo dos comandos");
        Line();
        Line("| Passo | Lado | Risco | A automação executa |");
        Line("|---|---|---|---|");
        foreach (var step in table.Steps.Values)
            Line($"| [`{step.Id}`](#{Anchor(step.Id)}) {step.Name} | {step.Side switch { "client" => "cliente", "server" => "servidor", _ => "ambos" }} | {RiskText(step.Risk)} | {(step.Implemented ? "sim" : "não (só documentado)")} |");
        Line();

        Line("## Como a automação decide");
        Line();
        Line("Rodadas dirigidas (no máximo " + RulesTablePolicy.MaxTargetedRounds + "): quando a conexão falha com um destes erros, os passos abaixo são aplicados, na ordem, e a conexão é tentada de novo.");
        Line();
        foreach (var rule in table.Rules)
            Line($"- `{SharingTimeline.FormatError(rule.Error)}` → {string.Join(", ", rule.Steps.Select(id => $"`{id}`"))}");
        Line();
        Line("Se ainda falhar (ou se o erro não está acima), o **pacote completo do cliente**, um passo por vez, tentando conectar depois de cada um e parando ao conectar:");
        Line();
        foreach (var id in table.ClientPackage) Line($"1. `{id}`");
        Line();
        Line("**Pacote do servidor** (aplicado uma vez, com uma confirmação listando tudo, na janela do computador que tem a impressora):");
        Line();
        foreach (var id in table.ServerPackage) Line($"1. `{id}`");
        Line();

        Line("## Grupos (versão 3 do catálogo)");
        Line();
        Line("**Ainda não usados pela automação**: valem as regras e os pacotes acima até a próxima fase. Cada grupo terá no máximo um reinício no fim.");
        Line();
        Line("| Grupo | Lado | Modo | Passos |");
        Line("|---|---|---|---|");
        foreach (var group in table.Groups)
            Line($"| {group.Id} | {(group.Side == "client" ? "cliente" : "servidor")} | {ModeText(group.Mode)}{(group.Always ? ", sempre, antes da primeira tentativa" : "")} | {string.Join(", ", group.Steps.Select(id => $"`{id}`" + (group.When.TryGetValue(id, out var w) ? w == "client-requires-signing" ? " (se o cliente exige assinatura)" : " (se o servidor exige assinatura na entrada)" : "")))} |");
        Line();

        Line("## Comandos");
        foreach (var step in table.Steps.Values)
        {
            Line();
            Line($"### `{step.Id}`");
            Line();
            Line($"**{step.Name}**");
            Line();
            Line($"- **Lado:** {SideText(step.Side)}");
            Line($"- **Risco:** {RiskText(step.Risk)}");
            Line($"- **A automação executa:** {(step.Implemented ? "sim" : "não, só documentado (o técnico faz à mão)")}");
            Line($"- **Modo do servidor:** {ModeText(step.Mode)}");
            Line($"- **Comando equivalente:** `{step.Command}`");
            Line($"- **Passa a valer:** {EffectText(step.Effect)}");
            Line($"- **Desfazer só pode levar a:** {SafeText(step.SafeDirection)}");
            if (step.Requires.Count > 0) Line($"- **Exige no servidor:** {string.Join(", ", step.Requires.Select(id => $"`{id}`"))}");
            Line($"- **Confiança:** {ConfidenceText(step.Confidence, step.ConfidenceNote)}");
            Line($"- **O que faz:** {step.Note.What}");
            Line($"- **Por que:** {step.Note.Why}");
            Line($"- **O que reduz:** {step.Note.Lowers}");
            Line($"- **Como desfazer:** {step.Note.Undo}");
        }

        Line();
        Line("## Erros conhecidos e correções");
        foreach (var error in table.Errors)
        {
            Line();
            Line($"### `{SharingTimeline.FormatError(error.Code)}` {error.Name}");
            Line();
            Line($"- **Significado:** {error.Meaning}");
            Line($"- **Lado:** {(error.SideByMode.Count == 0 ? SideText(error.Side) : string.Join("; ", error.SideByMode.Select(p => $"modo {ModeText(p.Key)}: {SideText(p.Value)}")))}");
            if (error.ClientGroups.Count > 0) Line($"- **Grupos do cliente:** {string.Join(", ", error.ClientGroups)}");
            Line("- **Causas comuns:**");
            foreach (var cause in error.Causes) Line($"  - {cause}");
            Line("- **Correções (independente do risco):**");
            foreach (var fix in error.Fixes)
            {
                var step = table.Step(fix);
                Line($"  - [`{fix}`](#{Anchor(fix)}) {step.Name}: risco **{RiskText(step.Risk)}**, {(step.Implemented ? "a automação executa" : "só documentado")}. `{step.Command}`");
            }
            Line($"- **Confiança:** {ConfidenceText(error.Confidence, error.ConfidenceNote)}");
        }
        return md.ToString();
    }

    /// <summary>O âncora que o GitHub gera para um título só com o id entre crases (sem pontos).</summary>
    private static string Anchor(string id) => id.Replace(".", "").Replace("-", "-").ToLowerInvariant();
}
