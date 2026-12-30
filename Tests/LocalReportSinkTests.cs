using AutomationPlatform.Contracts;
using AutomationPlatform.Host.Desktop;
using AutomationPlatform.Host.Desktop.Reporting;

namespace AutomationPlatform.Tests;

/// <summary>Relatório sem envio configurado (exe único sozinho no cliente): gravado na pasta do perfil, nunca enviado.</summary>
public sealed class LocalReportSinkTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "automaxion-testes", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static DiagnosticReport Report(Guid id) => new()
    {
        ReportId = id,
        DiagnosticId = "printing.not-printing",
        ExecutionStatus = ExecutionStatus.Completed,
        OverallStatus = OverallStatus.ProblemConfirmed,
        StartedAtUtc = DateTimeOffset.UnixEpoch,
        CompletedAtUtc = DateTimeOffset.UnixEpoch,
        Summary = "ok",
        Closing = new FlowClosing(FlowResult.NotResolved, ClosingBasis.None, "fim")
    };

    [Fact]
    public async Task O_relatorio_encerrado_fica_gravado_sem_origem_e_o_rascunho_some()
    {
        var sink = new LocalReportSink(new ReportOutbox(_dir));
        var id = Guid.NewGuid();
        sink.SaveDraft(Report(id));

        await sink.SubmitAsync(Report(id), default);

        var path = sink.PathOf(id);
        Assert.Equal(Path.Combine(_dir, id + ".json"), path);
        var saved = ReportSerializer.Deserialize(File.ReadAllText(path!));
        Assert.Equal(id, saved.ReportId);
        Assert.Null(saved.Origin);   // nem cliente nem nome da máquina
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Sem_relatorio_gravado_nao_ha_caminho()
    {
        Assert.Null(new LocalReportSink(new ReportOutbox(_dir)).PathOf(Guid.NewGuid()));
    }

    [Fact]
    public async Task Disco_que_recusa_nao_derruba_o_atendimento()
    {
        Directory.CreateDirectory(_dir);
        var blocked = Path.Combine(_dir, "arquivo-no-lugar-da-pasta");
        File.WriteAllText(blocked, "x");
        var sink = new LocalReportSink(new ReportOutbox(blocked));
        var id = Guid.NewGuid();

        await sink.SubmitAsync(Report(id), default);

        Assert.Null(sink.PathOf(id));
    }

    [Fact]
    public async Task Ao_abrir_relatorios_com_mais_de_30_dias_saem_e_os_novos_ficam()
    {
        var sink = new LocalReportSink(new ReportOutbox(_dir));
        Guid old = Guid.NewGuid(), recent = Guid.NewGuid();
        await sink.SubmitAsync(Report(old), default);
        await sink.SubmitAsync(Report(recent), default);
        var now = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(sink.PathOf(old)!, now - TimeSpan.FromDays(31));

        sink.Tidy(TimeSpan.FromMinutes(20), now);

        Assert.Null(sink.PathOf(old));
        Assert.NotNull(sink.PathOf(recent));
    }

    [Fact]
    public void A_tela_diz_onde_o_relatorio_ficou()
    {
        Assert.Contains(@"C:\x\relatorios\a.json", MainWindow.SavedLocally(@"C:\x\relatorios\a.json"));
    }
}
