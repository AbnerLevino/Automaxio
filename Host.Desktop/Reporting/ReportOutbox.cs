using System.IO;
using AutomationPlatform.Contracts;

namespace AutomationPlatform.Host.Desktop.Reporting;

/// <summary>Um relatório pronto, esperando envio.</summary>
public sealed record PendingReport(Guid ReportId, string Path);

/// <summary>
/// A caixa de saída: uma pasta no perfil do usuário com um arquivo JSON por relatório. Todo relatório passa por aqui
/// ANTES de qualquer envio, então nem internet fora, nem servidor desligado, nem o computador desligando perde um
/// atendimento.
/// <list type="bullet">
/// <item><c>{id}.rascunho.json</c>: o atendimento em andamento, regravado a cada passo;</item>
/// <item><c>{id}.json</c>: pronto para enviar;</item>
/// <item><c>recusados/</c>: o servidor recusou de vez (formato inválido). Fica guardado para conferência, sem reenviar.</item>
/// </list>
/// Gravação atômica (arquivo temporário e troca), para um desligamento no meio da escrita não deixar JSON pela metade.
/// </summary>
public sealed class ReportOutbox(string folder, TimeProvider? clock = null)
{
    private const string DraftSuffix = ".rascunho.json";
    private const string ReadySuffix = ".json";
    private const string RejectedFolder = "recusados";

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();

    public static string DefaultFolder =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Automaxion", "caixa-de-saida");

    public string Folder => folder;

    /// <summary>Guarda (ou atualiza) o rascunho do atendimento em andamento.</summary>
    public void SaveDraft(DiagnosticReport report)
    {
        lock (_gate)
        {
            // Se o atendimento já foi entregue, um rascunho atrasado não pode voltar a existir.
            if (File.Exists(ReadyPath(Id(report)))) return;
            WriteAtomic(DraftPath(Id(report)), report);
        }
    }

    /// <summary>O atendimento terminou: o relatório fica pronto para envio e o rascunho some.</summary>
    public void Enqueue(DiagnosticReport report)
    {
        lock (_gate)
        {
            var id = Id(report);
            WriteAtomic(ReadyPath(id), report);
            File.Delete(DraftPath(id));
        }
    }

    /// <summary>
    /// Rascunhos parados há mais de <paramref name="olderThan"/> são de atendimentos que morreram no meio (computador
    /// desligado, programa encerrado): viram relatório pronto. O rascunho já está no formato de abandono.
    /// </summary>
    public int PromoteStaleDrafts(TimeSpan olderThan)
    {
        lock (_gate)
        {
            if (!Directory.Exists(folder)) return 0;
            var limit = _clock.GetUtcNow().UtcDateTime - olderThan;
            var promoted = 0;
            foreach (var draft in Directory.EnumerateFiles(folder, "*" + DraftSuffix))
            {
                if (File.GetLastWriteTimeUtc(draft) > limit) continue;
                var ready = draft[..^DraftSuffix.Length] + ReadySuffix;
                if (File.Exists(ready)) File.Delete(draft);
                else File.Move(draft, ready);
                promoted++;
            }
            return promoted;
        }
    }

    /// <summary>Os relatórios prontos, do mais antigo para o mais novo.</summary>
    public IReadOnlyList<PendingReport> Pending()
    {
        lock (_gate)
        {
            if (!Directory.Exists(folder)) return [];
            return Directory.EnumerateFiles(folder, "*" + ReadySuffix)
                .Where(f => !f.EndsWith(DraftSuffix, StringComparison.OrdinalIgnoreCase))
                .Select(f => (File: f, Id: Guid.TryParse(System.IO.Path.GetFileNameWithoutExtension(f), out var g) ? g : (Guid?)null))
                .Where(x => x.Id is not null)
                .OrderBy(x => File.GetLastWriteTimeUtc(x.File))
                .Select(x => new PendingReport(x.Id!.Value, x.File))
                .ToList();
        }
    }

    public DiagnosticReport Read(PendingReport pending) => ReportSerializer.Deserialize(File.ReadAllText(pending.Path));

    public void MarkDelivered(PendingReport pending)
    {
        lock (_gate) File.Delete(pending.Path);
    }

    /// <summary>O servidor recusou de vez (ou o arquivo está corrompido): guarda à parte, sem reenviar.</summary>
    public void Reject(PendingReport pending)
    {
        lock (_gate)
        {
            if (!File.Exists(pending.Path)) return;
            var rejected = System.IO.Path.Combine(folder, RejectedFolder);
            Directory.CreateDirectory(rejected);
            File.Move(pending.Path, System.IO.Path.Combine(rejected, System.IO.Path.GetFileName(pending.Path)), overwrite: true);
        }
    }

    public bool HasDraft(Guid reportId) => File.Exists(DraftPath(reportId));

    private string DraftPath(Guid id) => System.IO.Path.Combine(folder, id.ToString("D") + DraftSuffix);
    private string ReadyPath(Guid id) => System.IO.Path.Combine(folder, id.ToString("D") + ReadySuffix);

    private static Guid Id(DiagnosticReport report) =>
        report.ReportId ?? throw new ArgumentException("Só relatórios com reportId (1.4) entram na caixa de saída.", nameof(report));

    private void WriteAtomic(string path, DiagnosticReport report)
    {
        Directory.CreateDirectory(folder);
        var temp = path + ".tmp";
        File.WriteAllText(temp, ReportSerializer.Serialize(report));
        File.Move(temp, path, overwrite: true);
        File.SetLastWriteTimeUtc(path, _clock.GetUtcNow().UtcDateTime);
    }
}
