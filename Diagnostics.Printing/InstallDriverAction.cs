using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing.Drivers;
using AutomationPlatform.Diagnostics.Printing.Identification;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>
/// Instala o driver de um modelo do catálogo (<see cref="DriverCatalog"/>) numa impressora USB que o Windows reconhece,
/// mas para a qual não existe fila (N2: exige administrador; não apaga nada). Uma instância por pacote; o id é o do pacote
/// (hoje só <see cref="PrinterActionIds.InstallArgoxDriver"/>).
/// <para>Quem instala de fato é o executor elevado: ele monta o caminho do pacote sozinho (pasta protegida do Automaxion),
/// confere a assinatura do .cat e roda o pnputil. Esta ação só confere a condição antes, pede ao executor e depois LÊ de
/// novo. Antes e depois é a mesma conferência (<see cref="QueueConference"/>): a porta do equipamento, pelo que ele mesmo
/// envia, e as filas que apontam para ela. "Resolvido" só sai com a conferência "pronta".</para>
/// </summary>
public sealed class InstallDriverAction(
    DriverModel model, IPrintSystemProvider system, IPrinterConnectionProvider connection, IElevatedExecutor executor,
    UsbIdentityTable? table = null) : IRemediationAction
{
    private readonly DriverPackage _package = model.Package
        ?? throw new ArgumentException($"O modelo '{model.Id}' não tem pacote de driver no catálogo.", nameof(model));

    public string Id => _package.ActionId;
    public string DisplayName => $"Instalar o driver da {model.DisplayName}";
    public ActionLevel Level => ActionLevel.N2;

    public string DescribeForConfirmation(ActionTarget target) =>
        $"A impressora {model.DisplayName} está conectada, mas o Windows não tem o driver dela, então não existe fila para imprimir. " +
        $"Posso instalar o driver oficial ({_package.Provider}, versão {_package.Version})? Vou pedir a aprovação de um administrador " +
        "e conferir a assinatura do pacote antes de instalar. Se o Windows não criar a impressora sozinho em alguns segundos, " +
        "eu a crio com esse driver na porta da impressora, na mesma aprovação. Nada será apagado.";

    public async Task<PreconditionResult> CheckPreconditionAsync(ActionTarget target, CancellationToken cancellationToken)
    {
        var conference = await QueueConference.ReadAsync(system, connection, model, cancellationToken, table);
        return conference.Outcome switch
        {
            ConferenceOutcome.NotFound => PreconditionResult.Ok,
            ConferenceOutcome.Ready => PreconditionResult.Not($"a {model.DisplayName} já tem fila instalada ('{conference.Queue!.Name}')."),
            ConferenceOutcome.Unreadable when conference.Device?.Status == DevicePortStatus.NotConnected =>
                PreconditionResult.Not($"não encontrei a {model.DisplayName} conectada."),
            _ => PreconditionResult.Not(conference.Detail)
        };
    }

    public Task<ExecutionResult> ExecuteAsync(ActionTarget target, CancellationToken cancellationToken) =>
        executor.RunAsync(Id, target, cancellationToken);

    public async Task<VerificationResult> VerifyAsync(ActionTarget target, CancellationToken cancellationToken)
    {
        var conference = await QueueConference.ReadAsync(system, connection, model, cancellationToken, table);
        return conference.Outcome switch
        {
            ConferenceOutcome.Ready => new VerificationResult(VerificationOutcome.Resolved,
                $"a fila '{conference.Queue!.Name}' foi criada na porta {conference.Port} com o driver '{conference.Queue.DriverName}'."),
            ConferenceOutcome.NotFound => new VerificationResult(VerificationOutcome.NotResolved,
                $"a {model.DisplayName} continua sem fila instalada: nenhuma fila aponta para a porta {conference.Port}."),
            ConferenceOutcome.DifferentDriver => new VerificationResult(VerificationOutcome.NotResolved,
                $"existe a fila '{conference.Queue!.Name}', mas ela usa o driver '{conference.Queue.DriverName ?? "não informado"}', não o '{_package.QueueDriver}'."),
            ConferenceOutcome.Duplicated => new VerificationResult(VerificationOutcome.Inconclusive,
                $"{conference.Detail} Não escolho uma delas, então não confirmo a instalação."),
            _ when conference.Device?.Status == DevicePortStatus.NotConnected => new VerificationResult(VerificationOutcome.Inconclusive,
                $"a {model.DisplayName} não aparece mais conectada, então não dá para conferir se a fila foi criada."),
            _ => new VerificationResult(VerificationOutcome.Inconclusive, conference.Detail)
        };
    }
}
