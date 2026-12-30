using System.IO;
using AutomationPlatform.Contracts;

namespace AutomationPlatform.Host.Desktop.Reporting;

/// <summary>
/// O destino do relatório quando o envio NÃO está configurado (o exe único levado ao cliente sozinho): grava numa pasta do
/// perfil, com a mesma gravação atômica e os mesmos rascunhos da caixa de saída, e nunca envia. Sem origem: nem cliente nem
/// nome da máquina. Serve para o técnico copiar o JSON no fim do acesso remoto; antes disso o relatório se perdia ao fechar.
/// </summary>
public sealed class LocalReportSink(ReportOutbox archive) : IReportSink
{
    /// <summary>Quanto tempo um relatório local fica guardado; os mais velhos são apagados ao abrir.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Automaxion", "relatorios");

    public string Folder => archive.Folder;

    /// <summary>Onde o relatório do atendimento ficou; null = não foi possível gravar (o atendimento termina igual).</summary>
    public string? PathOf(Guid reportId) => File.Exists(FileOf(reportId)) ? FileOf(reportId) : null;

    public Task SubmitAsync(DiagnosticReport report, CancellationToken cancellationToken)
    {
        try { archive.Enqueue(report); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return Task.CompletedTask;
    }

    public void SaveDraft(DiagnosticReport partial) => archive.SaveDraft(partial);

    /// <summary>Ao abrir: rascunhos parados viram relatório de abandono, e os relatórios com mais de 30 dias saem.</summary>
    public void Tidy(TimeSpan staleDraftsAfter, DateTime nowUtc)
    {
        try
        {
            archive.PromoteStaleDrafts(staleDraftsAfter);
            if (!Directory.Exists(Folder)) return;
            foreach (var file in Directory.EnumerateFiles(Folder, "*.json"))
                if (nowUtc - File.GetLastWriteTimeUtc(file) > Retention) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private string FileOf(Guid reportId) => Path.Combine(Folder, reportId + ".json");
}
