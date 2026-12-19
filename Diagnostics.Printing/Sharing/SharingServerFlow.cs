using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>
/// O fluxo do COMPUTADOR QUE TEM A IMPRESSORA: escolhe a impressora e o modo de acesso, compartilha, aplica os grupos G2 a G4
/// (com uma confirmação só), confere de fora e só então entrega o código de conexão ao técnico.
/// </summary>
public sealed class GuidedShareServerFlow(
    IPrintSystemProvider system, IPrinterSharing sharing, INetworkInfo network, KnowledgeTable table,
    ISharingStepRunner stepRunner, IActionRunner actionRunner, IActionCatalog catalog, INetworkProbe probe,
    ISharingSystem windows, IUndoJournal journal, ISharedPrinterNetwork net, IUserInteraction user, TimeProvider? clock = null,
    Func<bool>? isAdministrator = null)
    : SharingFlowBase("printing.share-server", user, clock)
{
    private const string UseSuggestedName = "use", TypeOtherName = "other";
    private const string Finish = "done", Redo = "redo";
    private const string LsaKey = @"HKLM\SYSTEM\CurrentControlSet\Control\Lsa";
    private const string SupportAccount = "printing.share.support-account";
    private const int SmbPort = 445;

    protected override async Task<FlowOutcome> RunCoreAsync(IProgress<GuidedEvent> events, CancellationToken ct)
    {
        Say(events, "Vou preparar este computador para compartilhar a impressora com os outros da rede.");
        if (isAdministrator is not null && !isAdministrator())
            return AdministratorRequired("compartilhar a impressora e liberar a rede (firewall, serviços e a proteção por senha)");
        await StopIfDomainAsync(probe, ct);

        var printer = await ChoosePrinterAsync(ct);
        var shareName = await ShareAsync(printer, events, ct);
        var mode = await ChooseModeAsync(events, ct);
        var server = probe.Windows();
        var steps = await PlanAsync(mode, server, ct);

        var prompt = new ConfirmationPrompt("share-server-pack", "Liberar o compartilhamento na rede",
            "Quer que eu libere o compartilhamento na rede deste computador? Vou fazer:\n"
            + string.Join("\n", steps.SelectMany(g => g).Select(id => Bullet(table.Step(id))))
            + "\nEstes ajustes valem para todos os tipos de rede, inclusive a pública."
            + (probe.IsNotebook() ? " ATENÇÃO: este é um notebook, e as portas continuam abertas quando ele estiver em outra rede." : "")
            + " Se for preciso reiniciar o serviço Servidor, pastas abertas por outros computadores caem por um instante."
            + " Cada passo tem um \"Ver mais\", e dá para desfazer depois em \"Restaurar proteções\".", ActionLevel.N1);
        if (!await User.ConfirmAsync(prompt, ct))
            return Done(FlowResult.NotResolved, ClosingBasis.None,
                $"A impressora \"{printer}\" está compartilhada como \"{shareName}\", mas o preparo da rede NÃO foi aplicado. "
                + "Para fazer à mão: Configurações de compartilhamento avançadas → ligar descoberta de rede e compartilhamento de arquivos e impressoras.",
                "Preparo do servidor não aplicado.", OverallStatus.ProblemConfirmed);

        var applied = new List<string>();
        var password = await ApplyAsync(steps, applied, events, ct);

        if (await VerifyAsync(shareName, ct) is { } broken)
            return Done(FlowResult.NotResolved, ClosingBasis.None,
                $"O preparo terminou, mas {broken}. Não vá ao outro computador ainda: corrija aqui e rode de novo.",
                "A verificação do servidor falhou.", OverallStatus.ProblemConfirmed);

        var (answer, pageSent) = await TestPrintAsync(printer, events, ct);
        if (answer == ResolutionAnswer.StillNotWorking)
            return Done(FlowResult.NotResolved, ClosingBasis.UserAnswer,
                $"A impressora \"{printer}\" está compartilhada, mas o teste de impressão aqui não saiu: confira a impressora antes de ir ao outro computador.",
                "O teste no servidor não saiu.", OverallStatus.ProblemConfirmed);

        ShowCards(shareName, mode, server, applied, password, events);
        Timeline.Add(TimelineKind.TechnicalNote, $"Servidor preparado: {network.ComputerName}, compartilhamento \"{shareName}\".",
            GuidedTimeline.D("type", "share-server", "computer", network.ComputerName, "share", shareName, "windows", network.WindowsVersion,
                "mode", ServerModes.Id(mode), "build", server.Build.ToString(), "edition", server.Edition));

        await OfferReapplyAsync(steps, applied, shareName, events, ct);

        var shared = $"A impressora \"{printer}\" está compartilhada como \"{shareName}\".";
        const string next = " Abra a janela do outro computador e escolha \"Conectar a uma impressora compartilhada\".";
        var summary = $"Servidor de impressão preparado: \"{printer}\" compartilhada como \"{shareName}\".";
        return answer == ResolutionAnswer.Worked
            ? Done(FlowResult.Resolved, ClosingBasis.UserAnswer,
                shared + (pageSent ? " Você confirmou que a página de teste saiu." : " Você confirmou que a impressão de teste saiu.") + next,
                summary, OverallStatus.NoProblemDetected)
            : Done(FlowResult.Resolved, ClosingBasis.ObjectiveVerification, shared + " Você não conseguiu verificar a impressão." + next,
                summary, OverallStatus.NoProblemDetected);
    }

    private static FlowOutcome Cancelled() =>
        Done(FlowResult.Cancelled, ClosingBasis.None, "Você cancelou. Nada mais foi alterado.", "Atendimento cancelado.", OverallStatus.NotEvaluated);

    private async Task<string> ChoosePrinterAsync(CancellationToken ct)
    {
        // SEMPRE a lista, mesmo com uma só; as virtuais aparecem marcadas. Conexões (\\servidor\nome) não se compartilham.
        var states = await system.GetPrinterStatesAsync(ct);
        if (!states.IsConsulted)
            throw new StopFlow(Done(FlowResult.Inconclusive, ClosingBasis.None, "Não consegui listar as impressoras deste computador.",
                "Não foi possível listar as impressoras.", OverallStatus.Inconclusive));
        var queues = states.Items.Where(p => !p.Name.StartsWith(@"\\", StringComparison.Ordinal)).ToList();
        if (queues.Count == 0)
            throw new StopFlow(Done(FlowResult.Inconclusive, ClosingBasis.None,
                "Não encontrei nenhuma impressora instalada neste computador. Ligue a impressora, espere o Windows instalá-la e comece de novo.",
                "Nenhuma impressora encontrada.", OverallStatus.Inconclusive));

        var options = queues.Select(q => new Choice(q.Name, PrinterClassifier.IsVirtualPort(q.PortName) ? $"{q.Name} (virtual)" : q.Name)).ToList();
        return (await User.ChooseAsync("Qual impressora você quer compartilhar?", options, ct))?.Id ?? throw new StopFlow(Cancelled());
    }

    /// <summary>Grupo G1. O nome do compartilhamento é sugerido e pode ser trocado; a mudança entra no histórico.</summary>
    private async Task<string> ShareAsync(string printer, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        var state = await sharing.GetAsync(printer, ct)
            ?? throw new StopFlow(Done(FlowResult.Inconclusive, ClosingBasis.None, $"Não encontrei a impressora \"{printer}\".",
                "Impressora não encontrada.", OverallStatus.Inconclusive));
        var shareName = state.ShareName is { Length: > 0 } existing ? existing : SharingAddress.SuggestShareName(printer);
        if (state.Shared)
        {
            Say(events, $"A impressora \"{printer}\" já está compartilhada como \"{shareName}\".");
            return shareName;
        }

        shareName = await AskShareNameAsync(shareName, events, ct);
        var record = await actionRunner.RunAsync(new SharePrinterAction(sharing, shareName), new ActionTarget(printer), User, ct);
        AddAction(record);
        events.Report(new ActionFinished(record));
        if (record.Status == ActionStatus.Resolved)
        {
            journal.Add(new JournalEntry("printing.share.enable", "share", null, printer, 0, null, Clock.GetUtcNow()));
            return shareName;
        }
        throw new StopFlow(record.Status == ActionStatus.NotConfirmed
            ? Done(FlowResult.Cancelled, ClosingBasis.None, "Você preferiu não compartilhar agora. Nada foi alterado.", "Compartilhamento não confirmado.", OverallStatus.NotEvaluated)
            : Done(FlowResult.NotResolved, ClosingBasis.None, record.Summary, "Não consegui ligar o compartilhamento.", OverallStatus.ProblemConfirmed));
    }

    private async Task<string> AskShareNameAsync(string suggested, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        var choice = await User.ChooseAsync($"Vou compartilhar com o nome \"{suggested}\". Quer usar esse nome?",
            [new Choice(UseSuggestedName, "Usar esse nome"), new Choice(TypeOtherName, "Digitar outro nome")], ct)
            ?? throw new StopFlow(Cancelled());
        if (choice.Id == UseSuggestedName) return suggested;

        for (var tries = 0; tries < 3; tries++)
        {
            var typed = await User.AskTextAsync(new TextPrompt(
                "Digite o nome do compartilhamento (letras, números, espaço, ponto e hífen; até 80 caracteres):", suggested), ct)
                ?? throw new StopFlow(Cancelled());
            if (SharingAddress.TryShareName(typed, out var name)) return name;
            Say(events, "Esse nome não vale: o Windows não aceita \\ / : * ? \" < > | [ ] ; = , + nem nome terminado em ponto.");
        }
        Say(events, $"Vou usar o nome sugerido: {suggested}.");
        return suggested;
    }

    private async Task<ServerMode> ChooseModeAsync(IProgress<GuidedEvent> events, CancellationToken ct)
    {
        var choice = await User.ChooseAsync("Como os outros computadores vão entrar neste?",
        [
            new Choice(ServerModes.Id(ServerMode.Account), "Conta de impressão (recomendado): o outro computador só guarda a senha, nada é desligado nele"),
            new Choice(ServerModes.Id(ServerMode.NoPassword), "Sem senha: rápido, mas Windows 11 24H2 Pro vai precisar desligar duas proteções")
        ], ct) ?? throw new StopFlow(Cancelled());
        var mode = ServerModes.Parse(choice.Id);

        // Trocar de modo muda o que os computadores já conectados precisam ter.
        var wasGuest = windows.GetDword(LsaKey, "forceguest") == 1;
        if (mode == ServerMode.Account && wasGuest)
            Say(events, "Este computador estava sem senha: quem já se conecta por ele vai passar a precisar da conta de impressão.");
        if (mode == ServerMode.NoPassword && windows.UserExists(SharingStepRunner.SupportAccountName))
            Say(events, "Este computador já teve a conta de impressão: sem senha, a conta deixa de valer (todo acesso vira Convidado).");
        return mode;
    }

    /// <summary>Os passos de G2, G3 (do modo) e G4, um grupo por lista.</summary>
    private async Task<List<List<string>>> PlanAsync(ServerMode mode, WindowsInfo server, CancellationToken ct)
    {
        var keepPassword = false;
        if (mode == ServerMode.Account && windows.UserExists(SharingStepRunner.SupportAccountName))
            keepPassword = !await User.ConfirmAsync(new ConfirmationPrompt("share-reset-password", "Gerar uma senha nova",
                $"A conta {SharingStepRunner.SupportAccountName} já existe. Quer que eu gere uma senha nova? "
                + "Os computadores que já se conectam vão precisar dela. Se responder não, a senha atual continua valendo.", ActionLevel.N1), ct);

        return table.Groups
            .Where(g => g.Side == "server" && g.Id != "G1" && ErrorClassifier.AppliesTo(g, mode))
            .Select(g => g.Steps
                .Where(id => !g.When.TryGetValue(id, out var when) || when != "server-requires-inbound-signing" || server.RequiresInboundSigning)
                .Where(id => !(keepPassword && id == SupportAccount))
                .ToList())
            .ToList();
    }

    private async Task<string?> ApplyAsync(List<List<string>> groups, List<string> applied, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        string? password = null;
        var runner = new ExplainingRunner(this, stepRunner, table, events, ActionStatus.Resolved);
        foreach (var group in groups)
        {
            var result = await GroupRunner.ApplyAsync(runner, table, group, ct);
            applied.AddRange(result.Applied.Where(id => !applied.Contains(id)));
            foreach (var id in result.Applied) Say(events, $"Feito: {table.Step(id).Name}.");
            password = result.Secret ?? password;
        }
        return password;
    }

    /// <summary>A conferência "de fora". Null = tudo certo; texto = o que está quebrado.</summary>
    private async Task<string?> VerifyAsync(string shareName, CancellationToken ct)
    {
        var list = await net.ListPrintersAsync(network.ComputerName, ct);
        if (!list.Printers.Contains(shareName, StringComparer.OrdinalIgnoreCase))
            return $"o compartilhamento \"{shareName}\" não aparece na lista deste computador";
        if (!await probe.PortOpenAsync("127.0.0.1", SmbPort, ct)) return "a porta de compartilhamento (445) não está respondendo";
        return windows.IsSpoolerRunning() ? null : "o serviço de impressão não está rodando";
    }

    private async Task<(ResolutionAnswer Answer, bool PageSent)> TestPrintAsync(string printer, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        var pageSent = false;
        if (catalog.Find(PrinterActionIds.PrintTestPage) is { } testPage)
        {
            var record = await actionRunner.RunAsync(testPage, new ActionTarget(printer), User, ct);
            AddAction(record);
            if (record.Status != ActionStatus.NotConfirmed) events.Report(new ActionFinished(record));
            pageSent = record.Status is ActionStatus.Resolved or ActionStatus.Inconclusive;
        }
        var answer = await User.AskIfResolvedAsync(pageSent
            ? "A página de teste saiu na impressora?"
            : "Faça um teste de impressão aqui (imprima um documento qualquer nessa impressora). Saiu na impressora?", ct);
        return (answer, pageSent);
    }

    /// <summary>O código, o endereço e a senha só aparecem na tela: o relatório não os guarda.</summary>
    private void ShowCards(string shareName, ServerMode mode, WindowsInfo server, List<string> applied, string? password, IProgress<GuidedEvent> events)
    {
        var computer = network.ComputerName;
        var code = new ConnectionCode(computer, [.. network.Addresses.Take(8)], shareName, mode, server.Build, server.Edition,
            applied, Clock.GetUtcNow()).Encode();
        var lines = new List<string> { $"Computador: {computer}" };
        if (network.Addresses.Count > 0) lines.Add($"Endereço (IP): {string.Join(" ou ", network.Addresses)}");
        lines.Add($@"Compartilhamento: \\{computer}\{shareName}");
        lines.Add("Código de conexão (copie e cole no outro computador):");
        lines.Add(code);
        events.Report(new InfoCard("Dados para conectar o outro computador", lines, code));

        if (password is not null)
            events.Report(new InfoCard("Senha da conta de impressão",
                [$"Usuário: {SharingStepRunner.SupportAccountName}", $"Senha: {password}", "Aparece só agora: anote ou copie."], password));
    }

    private async Task OfferReapplyAsync(List<List<string>> groups, List<string> applied, string shareName, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        // Reaplicar não troca a senha que o técnico acabou de anotar.
        var again = groups.Select(g => g.Where(id => id != SupportAccount).ToList()).ToList();
        for (var tries = 0; tries < 3; tries++)
        {
            var choice = await User.ChooseAsync("Quando o outro computador conectar, pode encerrar.",
                [new Choice(Finish, "Encerrar"), new Choice(Redo, "Deu erro lá: reaplicar o preparo aqui")], ct);
            if (choice?.Id != Redo) return;
            await ApplyAsync(again, applied, events, ct);
            // Quem reaplica está com erro lá: reinicia o spooler mesmo que nada tenha mudado (ele pode estar parado ou travado).
            await new ExplainingRunner(this, stepRunner, table, events, ActionStatus.Resolved).ApplyAsync(GroupRunner.SpoolerRestart, ct);
            var broken = await VerifyAsync(shareName, ct);
            Say(events, broken is null ? "Preparo reaplicado e conferido. Tente conectar de novo lá." : $"Reapliquei, mas {broken}.");
        }
    }
}
