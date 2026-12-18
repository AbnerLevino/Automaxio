using AutomationPlatform.Contracts;
using AutomationPlatform.Host.Desktop.Chat;

namespace AutomationPlatform.Tests;

public class GuidedConclusionTests
{
    private static DiagnosticReport Report(FlowClosing? closing, ExecutionStatus status = ExecutionStatus.Completed) => new()
    {
        DiagnosticId = "printing.not-printing",
        ExecutionStatus = status,
        OverallStatus = OverallStatus.ProblemConfirmed,
        StartedAtUtc = DateTimeOffset.UtcNow,
        CompletedAtUtc = DateTimeOffset.UtcNow,
        Summary = "Resumo.",
        Findings = [new Finding { Id = "f-1", Title = "Causa provável: fila pausada", Description = "d", Severity = Severity.High, Confidence = Confidence.Confirmed }],
        Recommendations = [new Recommendation { Text = "Retome a fila." }],
        Closing = closing
    };

    [Theory]
    [InlineData(FlowResult.Resolved, "Resolvido", ChatTone.Good)]
    [InlineData(FlowResult.NotResolved, "Ainda não está resolvido", ChatTone.Problem)]
    [InlineData(FlowResult.Cancelled, "Cancelado: nada foi alterado", ChatTone.Neutral)]
    [InlineData(FlowResult.Inconclusive, "Não consegui concluir", ChatTone.Neutral)]
    public void Titulo_e_tom_seguem_o_resultado_do_fluxo(FlowResult result, string title, ChatTone tone)
    {
        var message = ReportToChat.GuidedConclusion(Report(new FlowClosing(result, ClosingBasis.None, "texto")));

        Assert.Equal(title, message.Text);
        Assert.Equal(tone, message.Tone);
        Assert.Equal("texto", message.Detail);
    }

    [Fact]
    public void Conclusao_diz_em_que_se_baseia()
    {
        var user = ReportToChat.GuidedConclusion(Report(new FlowClosing(FlowResult.Resolved, ClosingBasis.UserAnswer, "x")));
        var objective = ReportToChat.GuidedConclusion(Report(new FlowClosing(FlowResult.Resolved, ClosingBasis.ObjectiveVerification, "x")));

        Assert.Contains(user.Lines!, l => l.Contains("sua resposta"));
        Assert.Contains(objective.Lines!, l => l.Contains("só o que o computador mostrou"));
    }

    [Fact]
    public void O_cartao_nao_traz_detalhe_tecnico_nem_orientacao_de_correcao_manual()
    {
        var report = Report(new FlowClosing(FlowResult.NotResolved, ClosingBasis.None, "x"));

        var message = ReportToChat.GuidedConclusion(report);

        // O relatório tem achados e recomendações; o cartão do usuário não repete nada disso.
        Assert.DoesNotContain(message.Lines!, l => l.StartsWith("→") || l.Contains("Causa provável") || l.Contains("Retome a fila"));
    }

    [Fact]
    public void Quando_resolvido_nao_manda_procurar_o_suporte()
    {
        var message = ReportToChat.GuidedConclusion(Report(new FlowClosing(FlowResult.Resolved, ClosingBasis.UserAnswer, "x")));

        Assert.DoesNotContain(message.Lines!, l => l.Contains("suporte"));
    }

    [Theory]
    [InlineData(FlowResult.NotResolved)]
    [InlineData(FlowResult.Inconclusive)]
    public void Quando_nao_resolveu_diz_para_onde_ir(FlowResult result)
    {
        var message = ReportToChat.GuidedConclusion(Report(new FlowClosing(result, ClosingBasis.None, "x")));

        Assert.Contains(message.Lines!, l => l.Contains("procure o suporte"));
    }

    [Fact]
    public void Execucao_que_falhou_cai_na_conclusao_comum_de_erro()
    {
        var message = ReportToChat.GuidedConclusion(Report(null, ExecutionStatus.TimedOut));

        Assert.Equal("A verificação não terminou", message.Text);
        Assert.Equal(ChatTone.Error, message.Tone);
    }

    private static readonly Guid Id = Guid.Parse("a1b2c3d4-0000-0000-0000-000000000000");

    [Fact]
    public void Protocolo_sao_os_oito_primeiros_caracteres_do_relatorio_em_maiusculas()
    {
        Assert.Equal("A1B2C3D4", ReportToChat.Protocol(Report(null) with { ReportId = Id }));
        Assert.Null(ReportToChat.Protocol(Report(null)));
    }

    [Theory]
    [InlineData(FlowResult.NotResolved)]
    [InlineData(FlowResult.Inconclusive)]
    public void Quem_vai_ao_suporte_recebe_o_protocolo_e_o_resumo_para_copiar(FlowResult result)
    {
        var message = ReportToChat.GuidedConclusion(Report(new FlowClosing(result, ClosingBasis.None, "x")) with { ReportId = Id });

        Assert.Contains("Protocolo: A1B2C3D4", message.Lines!);
        Assert.Contains("Protocolo: A1B2C3D4", message.CopyText);
        Assert.Contains("Problema encontrado: Causa provável: fila pausada", message.CopyText);
    }

    [Theory]
    [InlineData(FlowResult.Resolved)]
    [InlineData(FlowResult.Cancelled)]
    public void Quem_nao_vai_ao_suporte_nao_ganha_botao_de_copiar(FlowResult result)
    {
        var message = ReportToChat.GuidedConclusion(Report(new FlowClosing(result, ClosingBasis.None, "x")) with { ReportId = Id });

        Assert.Null(message.CopyText);
        Assert.DoesNotContain(message.Lines!, l => l.StartsWith("Protocolo"));
    }

    [Fact]
    public void Atendimento_abandonado_tambem_leva_protocolo_e_resumo()
    {
        var message = ReportToChat.GuidedConclusion(Report(new FlowClosing(FlowResult.Abandoned, ClosingBasis.None, "Sem resposta.")) with { ReportId = Id });

        Assert.Contains("Protocolo: A1B2C3D4", message.Lines!);
        Assert.Contains("Encerrado por falta de resposta", message.CopyText);
    }

    [Fact]
    public void O_resumo_copiado_lista_o_que_foi_tentado_e_nao_traz_nome_de_maquina()
    {
        var action = new ActionRecord
        {
            ActionId = "printing.printer.resume", DisplayName = "Retomar a impressora", Level = ActionLevel.N1,
            StartedAtUtc = DateTimeOffset.UtcNow, CompletedAtUtc = DateTimeOffset.UtcNow, Status = ActionStatus.NotResolved,
            Confirmed = true, Summary = "não funcionou"
        };
        var report = Report(new FlowClosing(FlowResult.NotResolved, ClosingBasis.None, "x")) with
        {
            ReportId = Id, Actions = [action], Origin = new ReportOrigin("LOJA", "PC-DO-JOAO", "1.0.0", false)
        };

        var note = ReportToChat.SupportNote(report, "Ainda não está resolvido");

        Assert.Contains("Tentado: Retomar a impressora (não funcionou)", note);
        Assert.DoesNotContain("PC-DO-JOAO", note);
    }

    [Fact]
    public void O_aviso_de_configuracao_explica_que_o_suporte_nao_recebera_o_relatorio()
    {
        var text = AutomationPlatform.Host.Desktop.MainWindow.ConfigWarningMessage("Endereço do servidor inválido: xyz");

        Assert.Contains("Endereço do servidor inválido: xyz.", text);
        Assert.Contains("o suporte não receberá o relatório", text);
    }
}
