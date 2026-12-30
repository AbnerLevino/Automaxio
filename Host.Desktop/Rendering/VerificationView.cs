using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Host.Desktop.Guided;

namespace AutomationPlatform.Host.Desktop.Rendering;

/// <summary>Onde uma pergunta aparece no quadro.</summary>
public enum QuestionSlot
{
    /// <summary>Dentro do cartão da causa ativa (confirmar a correção, pedir a uma pessoa).</summary>
    Cause,
    /// <summary>No fechamento: "Voltou a imprimir?" depois de corrigir, ou "Não encontrei problema" (página de teste e "a página saiu?").</summary>
    Closing,
    /// <summary>Num cartão próprio (quais impressoras analisar), quando ainda não há causa onde pendurar a pergunta.</summary>
    Standalone
}

/// <summary>
/// O quadro de verificação do "Impressora não imprime": duas colunas. À esquerda, as sete verificações com o resultado de cada
/// uma e o "Ver mais" estilo terminal; à direita, as causas em ordem, e as perguntas viram botões DENTRO dos cartões. Só desenha
/// o que o <see cref="GuidedBoard"/> diz; as regras ficam no fluxo e no quadro. Em janela estreita as colunas ficam uma sobre a outra.
/// </summary>
public sealed class VerificationView
{
    private const double StackBelow = 900;
    private const string OkGlyph = "✓";
    private const string ProblemGlyph = "✗";
    private const string UnknownGlyph = "—";
    private const string RunningGlyph = "…";

    private readonly ScrollViewer _root;
    private readonly Grid _grid = new();
    private readonly StackPanel _left = new();
    private readonly StackPanel _right = new();
    private readonly Border _leftHost;
    private readonly StackPanel _rightHost;

    private readonly HashSet<string> _open = [];
    private readonly Dictionary<QuestionSlot, string> _answered = [];
    private Pending? _pending;
    private GuidedBoard? _board;

    private sealed record Pending(QuestionSlot Slot, FrameworkElement Content);

    public VerificationView()
    {
        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star), MinWidth = 300 });
        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4, GridUnitType.Star), MinWidth = 260 });
        _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _leftHost = new Border { Style = Theme.BoardCard, Padding = new Thickness(18, 16, 18, 14), VerticalAlignment = VerticalAlignment.Top, Child = _left };
        AutomationProperties.SetName(_leftHost, "Verificações");
        AutomationProperties.SetAutomationId(_leftHost, "verification-left");

        _rightHost = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        _rightHost.Children.Add(_right);
        AutomationProperties.SetName(_rightHost, "O que encontrei");
        AutomationProperties.SetAutomationId(_rightHost, "verification-right");
        // Quando uma pergunta ou um resultado novo aparece, o leitor de tela anuncia.
        AutomationProperties.SetLiveSetting(_right, AutomationLiveSetting.Polite);

        _grid.Children.Add(_leftHost);
        _grid.Children.Add(_rightHost);

        _root = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(18, 14, 18, 18),
            Content = new Grid { Children = { _grid }, MaxWidth = 1180 }
        };
        _root.SizeChanged += (_, e) => Arrange(e.NewSize.Width);
        Arrange(StackBelow + 1);
        Render();
    }

    public FrameworkElement Root => _root;

    /// <summary>O quadro mudou: redesenha as duas colunas.</summary>
    public void Update(GuidedBoard board)
    {
        _board = board;
        // A causa ativa mudou (ex.: depois de instalar o driver, a nova é "a padrão é virtual"): a resposta dada à anterior não é
        // dela. Só se compara com a ordem pronta; enquanto a conferência roda, a lista some por instantes e a resposta fica.
        if (board.HasRanking && _answered.ContainsKey(QuestionSlot.Cause) && ActiveCause(board) != _answeredCause)
            _answered.Remove(QuestionSlot.Cause);
        Render();
    }

    // ---------- layout ----------

    /// <summary>Duas colunas quando cabe; uma sobre a outra em janela estreita (nada fica cortado nem exige rolar para os lados).</summary>
    private void Arrange(double width)
    {
        var stacked = width < StackBelow;
        _grid.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(4, GridUnitType.Star);
        _grid.ColumnDefinitions[1].MinWidth = stacked ? 0 : 260;
        _grid.ColumnDefinitions[0].MinWidth = stacked ? 0 : 300;

        Grid.SetRow(_leftHost, 0);
        Grid.SetColumn(_leftHost, 0);
        Grid.SetRow(_rightHost, stacked ? 1 : 0);
        Grid.SetColumn(_rightHost, stacked ? 0 : 1);
        _rightHost.Margin = stacked ? new Thickness(0, 14, 0, 0) : new Thickness(16, 0, 0, 0);
    }

    private void Render()
    {
        // As perguntas vivem fora do desenho (são criadas uma vez); antes de refazer a coluna, soltam-se do cartão antigo.
        if (_pending is { } p) Detach(p.Content);

        RenderLeft();
        RenderRight();
        Changed?.Invoke();
    }

    // ---------- o que a janela mostra fora do quadro (trilha de etapas e cinto de utilidades) ----------

    /// <summary>O quadro mudou ou uma pergunta abriu/fechou: a janela atualiza a trilha e o cinto.</summary>
    public event Action? Changed;

    /// <summary>A página de teste já foi oferecida (no fechamento ou no cartão da impressora): a trilha fica em "Testar".</summary>
    private bool _testing;

    /// <param name="finished">A conversa do fim já abriu.</param>
    public JourneyStage Stage(bool finished) => JourneyStages.Of(_board, _testing, finished);

    /// <summary>A impressora física escolhida que já é fila no Windows (os atalhos da impressora abrem nela); null = nenhuma.</summary>
    public string? ChosenPrinter => _board?.Printers.FirstOrDefault(p => !p.IsVirtual)?.Name;

    // ---------- coluna da esquerda: as verificações ----------

    private void RenderLeft()
    {
        _left.Children.Clear();
        var board = _board;
        var counts = board?.Counts ?? new StepCounts(0, 0, 0, 0);
        var recheck = board?.IsRecheck == true;
        var verifying = board is null || board.IsVerifying || board.Steps.Count == 0;

        // Enquanto roda, diz quantas já foram ("3 de 7"); quando termina, diz quantas foram.
        var progress = board is { ExpectedSteps: > 0 } ? $" {counts.Healthy + counts.Problem + counts.NotEvaluable} de {board.ExpectedSteps}" : "";
        // Antes da primeira verificação a pessoa escolhe a impressora: ainda não há o que dizer sobre "verificando".
        var choosing = board is { Steps.Count: 0 } && _pending is not null;
        var title = choosing ? "Escolha a impressora"
            : verifying
            ? (recheck ? "Conferindo de novo…" : "Verificando…") + progress
            : recheck ? $"Conferi de novo os {counts.Total} pontos" : $"Verifiquei {counts.Total} pontos";
        _left.Children.Add(Text(title, 17, Theme.Text, FontWeights.SemiBold));

        // "Nada foi mudado" só vale até a primeira correção: depois dela, a leitura é a conferência.
        var support = choosing ? "Ainda não verifiquei nada: primeiro você marca o que eu devo analisar."
            : board?.HasApplied == true || recheck
            ? "Li o computador de novo para ver o que a correção mudou."
            : "Só observei até aqui: nada foi mudado no seu computador.";
        _left.Children.Add(Text(support, 12.5, Theme.TextMuted, margin: new Thickness(0, 3, 0, 0)));

        if (counts.Healthy + counts.Problem + counts.NotEvaluable > 0)
        {
            var pills = new WrapPanel { Margin = new Thickness(0, 10, 0, 4) };
            if (counts.Healthy > 0) pills.Children.Add(Pill($"{counts.Healthy} ok", Theme.StatusOk, Theme.StatusOkSoft));
            if (counts.Problem > 0) pills.Children.Add(Pill($"{counts.Problem} com problema", Theme.StatusProblem, Theme.StatusProblemSoft));
            if (counts.NotEvaluable > 0) pills.Children.Add(Pill($"{counts.NotEvaluable} não deu para ver", Theme.StatusUnknown, Theme.StatusUnknownSoft));
            _left.Children.Add(pills);
        }

        var steps = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        AutomationProperties.SetName(steps, "Lista das verificações");
        foreach (var step in board?.Steps ?? []) steps.Children.Add(StepLine(step));
        _left.Children.Add(steps);
    }

    private FrameworkElement StepLine(StepRow step)
    {
        var running = step.Status == StepStatus.Running;
        var (glyph, fg, bg, spoken) = Look(step.Status);

        var icon = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = bg, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 12, 0),
            Child = new TextBlock
            {
                Text = glyph, Foreground = fg, FontWeight = FontWeights.Bold, FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        AutomationProperties.SetName(icon, $"{step.Label}: {spoken}");
        if (running) Motion.Pulse(icon);

        var name = new StackPanel { Orientation = Orientation.Horizontal };
        name.Children.Add(new TextBlock { Text = step.Label, FontWeight = FontWeights.SemiBold, FontSize = 13.5, Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center });
        if (step.Change != StepChange.None)
        {
            var tag = Pill(step.Change == StepChange.Corrected ? "corrigido agora" : "resolvido agora", Theme.StatusOk, Theme.StatusOkSoft);
            tag.Margin = new Thickness(8, 0, 0, 0);
            name.Children.Add(tag);
        }

        var sentence = new TextBlock
        {
            Text = SentenceOf(step), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0),
            Foreground = step.Status switch
            {
                StepStatus.Problem => Theme.StatusProblem,
                StepStatus.NotEvaluable => Theme.StatusUnknown,
                _ => Theme.TextMuted
            }
        };
        if (running) Motion.Pulse(sentence);

        var text = new StackPanel();
        text.Children.Add(name);
        text.Children.Add(sentence);

        var line = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(text, 1);
        line.Children.Add(icon);
        line.Children.Add(text);

        if (!running && step.Detail is { } detail)
        {
            var open = _open.Contains(step.Key);
            var more = new Button
            {
                Content = open ? GuidedSpeech.SeeLess : GuidedSpeech.SeeMore, Style = Theme.LinkButton, VerticalAlignment = VerticalAlignment.Top,
                Tag = step.Key, Margin = new Thickness(6, 0, 0, 0)
            };
            AutomationProperties.SetAutomationId(more, $"btn-see-more-{step.Key}");
            AutomationProperties.SetName(more, $"{(open ? "Ver menos" : "Ver mais")}: {step.Label}");
            more.Click += (_, _) =>
            {
                if (!_open.Add(step.Key)) _open.Remove(step.Key);
                RenderLeft();   // o botão é refeito: o foco volta para o novo, para o teclado não se perder
                _leftHost.Dispatcher.BeginInvoke(() => FindTagged(_left, step.Key)?.Focus(), DispatcherPriority.Loaded);
            };
            Grid.SetColumn(more, 2);
            line.Children.Add(more);

            if (open)
            {
                var terminal = Terminal(step, detail).Root;
                Grid.SetRow(terminal, 1);
                Grid.SetColumn(terminal, 1);
                Grid.SetColumnSpan(terminal, 2);
                line.Children.Add(terminal);
            }
        }

        // Uma linha fina separa cada verificação da próxima.
        return new Border
        {
            BorderBrush = Theme.Border, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 8, 0, 8), Child = line
        };
    }

    private static string SentenceOf(StepRow step) => step.Status switch
    {
        StepStatus.Running => "verificando…",
        // "Não deu para ver" nunca vira "ok": o texto diz isso com todas as letras.
        StepStatus.NotEvaluable => "Não deu para ver. Isso não quer dizer que está ok.",
        _ => string.IsNullOrWhiteSpace(step.Summary) ? "—" : step.Summary
    };

    private static TerminalBlock Terminal(StepRow step, StepDetail detail)
    {
        var terminal = new TerminalBlock().Command(detail.EquivalentCommand);
        if (string.IsNullOrWhiteSpace(detail.ValueRead))
            terminal.Line(step.Status == StepStatus.NotEvaluable ? "(nada foi lido: o Windows não respondeu a esta consulta)" : "(sem valor lido)");
        else
            foreach (var line in detail.ValueRead.Split('\n')) terminal.Line(line);
        return terminal.Note("equivalente · lido agora pelo Windows");
    }

    private static (string Glyph, Brush Fg, Brush Bg, string Spoken) Look(StepStatus status) => status switch
    {
        StepStatus.Healthy => (OkGlyph, Theme.StatusOk, Theme.StatusOkSoft, "ok"),
        StepStatus.Problem => (ProblemGlyph, Theme.StatusProblem, Theme.StatusProblemSoft, "com problema"),
        StepStatus.NotEvaluable => (UnknownGlyph, Theme.StatusUnknown, Theme.StatusUnknownSoft, "não verificado"),
        _ => (RunningGlyph, Theme.PrimaryText, Theme.PrimarySoft, "verificando")
    };

    // ---------- coluna da direita: o que foi encontrado ----------

    private void RenderRight()
    {
        _right.Children.Clear();
        var board = _board;
        var placed = false;

        if (board is null || !board.HasRanking)
        {
            var choosing = board is { Steps.Count: 0 } && _pending is not null;
            _right.Children.Add(choosing
                ? Heading("Qual impressora?", "Veja o que o computador mostra de cada uma e marque as que você quer que eu analise.")
                : Heading(
                    board?.IsRecheck == true ? "Conferindo de novo" : "O que encontrei",
                    board?.IsRecheck == true ? "Estou lendo o computador de novo para ver o que a correção mudou." : "Ainda estou verificando. Mostro aqui o que eu encontrar."));
            AddConnections(board);
            if (board is { IsRecheck: true, Actions.Count: > 0 }) _right.Children.Add(ActionsCard(board));
            Standalone(ref placed);
            return;
        }

        if (board.ResolvedByReading)
            _right.Children.Add(Heading("Pelo que o computador mostra, está resolvido",
                "Esta é a leitura do computador. Falta você confirmar que voltou a imprimir."));
        else if (board.IsRecheck)
            _right.Children.Add(Heading("Ainda não está resolvido", "Veja o que sobrou depois da correção."));
        else if (board.NoCauseFound)
            _right.Children.Add(Heading("O que encontrei", board.Counts.Healthy == 0 ? "Não deu para verificar nada."
                : board.Counts.NotEvaluable > 0 ? "Nenhum problema nos pontos que deu para ver." : "Nenhum problema nos pontos verificados."));
        else
            _right.Children.Add(Heading("O que encontrei", "Em ordem: primeiro o que impede de imprimir"));

        AddConnections(board);
        if (board.Actions.Count > 0) _right.Children.Add(ActionsCard(board));

        var number = 0;
        foreach (var cause in board.Causes) _right.Children.Add(CauseCard(++number, cause, ref placed));

        if (board.NoCauseFound) _right.Children.Add(NoCauseCard(ref placed));
        else if (board.IsRecheck && (_pending is { Slot: QuestionSlot.Closing } || _answered.ContainsKey(QuestionSlot.Closing)))
            _right.Children.Add(ClosingCard(ref placed));

        Standalone(ref placed);

        if (board.Causes.Any(c => c.IsBlocking))
            _right.Children.Add(Text("Se nada disso resolver, o atendimento vai ao suporte com tudo o que foi verificado.",
                12.5, Theme.TextMuted, margin: new Thickness(2, 2, 0, 0)));
    }

    /// <summary>
    /// O modelo de cada impressora USB, à vista (não só no "Ver mais"): o modelo em destaque, de onde veio e, se houver, o
    /// cuidado a ter. "Não identificado" também aparece, com o motivo: calar sobre isso pareceria que está tudo certo.
    /// </summary>
    private void AddConnections(GuidedBoard? board)
    {
        if (board is null || board.Connections.Count == 0) return;

        var body = new StackPanel();
        body.Children.Add(Text("Impressora ligada por USB", 12.5, Theme.TextMuted, FontWeights.SemiBold));
        for (var i = 0; i < board.Connections.Count; i++)
        {
            var card = board.Connections[i];
            var (fg, bg) = card.Tone switch
            {
                ConnectionTone.Confirmed => (Theme.StatusOk, Theme.StatusOkSoft),
                ConnectionTone.Warning => (Theme.Warning, Theme.WarningSoft),
                _ => (Theme.StatusUnknown, Theme.StatusUnknownSoft)
            };

            var item = new StackPanel { Margin = new Thickness(0, i == 0 ? 8 : 14, 0, 0) };
            item.Children.Add(Pill(card.Tag, fg, bg));
            item.Children.Add(Text(card.Headline, 16, Theme.Text, FontWeights.SemiBold, new Thickness(0, 2, 0, 0)));
            item.Children.Add(Text($"Fila \"{card.PrinterName}\"" + (card.Port is null ? "" : $" · porta {card.Port}"), 12.5, Theme.TextMuted, margin: new Thickness(0, 2, 0, 0)));
            item.Children.Add(Text(card.Source, 13, Theme.TextMuted, margin: new Thickness(0, 4, 0, 0)));
            if (card.Note is not null)
                item.Children.Add(Text(card.Note, 13, card.Tone == ConnectionTone.Warning ? Theme.Warning : Theme.TextMuted, FontWeights.Normal, new Thickness(0, 4, 0, 0)));
            AutomationProperties.SetName(item, $"{card.Tag}: {card.Headline}, fila {card.PrinterName}");
            body.Children.Add(item);
        }
        _right.Children.Add(new Border { Style = Theme.BoardCard, Margin = new Thickness(0, 0, 0, 12), Child = body });
    }

    /// <summary>Pergunta que não achou onde se pendurar (ex.: "quais impressoras?") ganha um cartão próprio.</summary>
    private void Standalone(ref bool placed)
    {
        if (placed || _pending is null) return;
        var card = new Border { Style = Theme.BoardCard, Margin = new Thickness(0, 0, 0, 12), BorderBrush = Theme.Primary, BorderThickness = new Thickness(2) };
        card.Child = _pending.Content;
        _right.Children.Add(card);
        placed = true;
    }

    private static FrameworkElement Heading(string title, string subtitle)
    {
        var panel = new StackPanel { Margin = new Thickness(2, 2, 0, 12) };
        var heading = Text(title, 17, Theme.Text, FontWeights.SemiBold);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        panel.Children.Add(heading);
        panel.Children.Add(Text(subtitle, 12.5, Theme.TextMuted, margin: new Thickness(0, 3, 0, 0)));
        return panel;
    }

    private FrameworkElement CauseCard(int number, RankedCause cause, ref bool placed)
    {
        var (tagText, tagFg, tagBg) = !cause.IsBlocking ? ("Aviso", Theme.StatusUnknown, Theme.StatusUnknownSoft)
            : cause.Treatment switch
            {
                CauseTreatment.Fix => ("Corrijo com o seu ok", Theme.PrimaryText, Theme.PrimarySoft),
                CauseTreatment.Person => ("Precisa de alguém na impressora", Theme.Person, Theme.PersonSoft),
                _ => ("Vai ao suporte", Theme.StatusUnknown, Theme.StatusUnknownSoft)
            };

        var body = new StackPanel();
        body.Children.Add(Pill(tagText, tagFg, tagBg));
        body.Children.Add(Text(cause.Title, 14.5, Theme.Text, FontWeights.SemiBold, new Thickness(0, 8, 0, 0)));
        // A pergunta já repete a explicação ("... está pausada. Posso liberar?"): com ela na tela, a explicação sozinha seria texto dobrado.
        if (!(cause.IsActive && _pending is { Slot: QuestionSlot.Cause }))
            body.Children.Add(Text(CauseWording.Plain(cause.Code, cause.PrinterName, cause.Description), 13, Theme.TextMuted, margin: new Thickness(0, 3, 0, 0)));

        FrameworkElement? slot = null;
        if (cause.IsActive)
        {
            if (_pending is { Slot: QuestionSlot.Cause } pending) { slot = pending.Content; placed = true; }
            else if (_answered.TryGetValue(QuestionSlot.Cause, out var answer)) slot = Text(answer, 13, Theme.TextMuted, margin: new Thickness(0, 10, 0, 0));
            else if (cause.Treatment == CauseTreatment.Support)
                slot = Text("Não consigo resolver isso por aqui. O atendimento vai ao suporte com tudo o que foi verificado.", 13, Theme.Text, margin: new Thickness(0, 10, 0, 0));
        }
        else if (cause.IsBlocking)
            slot = Text("depois desta", 12.5, Theme.TextMuted, margin: new Thickness(0, 10, 0, 0));
        else
            slot = Text("Só um aviso: não impede de imprimir.", 12.5, Theme.TextMuted, margin: new Thickness(0, 10, 0, 0));
        if (slot is not null) body.Children.Add(slot);

        var circle = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = cause.IsActive ? Theme.Primary : Theme.StatusUnknownSoft,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0),
            Child = new TextBlock
            {
                Text = number.ToString(), FontWeight = FontWeights.Bold, FontSize = 13, Foreground = cause.IsActive ? Theme.OnPrimary : Theme.StatusUnknown,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        AutomationProperties.SetName(circle, $"Causa {number}");

        var row = new DockPanel();
        DockPanel.SetDock(circle, Dock.Left);
        row.Children.Add(circle);
        row.Children.Add(body);

        return new Border
        {
            Style = Theme.BoardCard, Margin = new Thickness(0, 0, 0, 12), Child = row,
            BorderBrush = cause.IsActive ? Theme.Primary : Theme.Border, BorderThickness = new Thickness(cause.IsActive ? 2 : 1)
        };
    }

    private FrameworkElement NoCauseCard(ref bool placed)
    {
        var body = new StackPanel();
        body.Children.Add(Text("Não encontrei problema", 15, Theme.Text, FontWeights.SemiBold));
        body.Children.Add(Text(
            "Não achei nada que impeça de imprimir no que eu verifiquei. Isso não garante que a impressão esteja funcionando: se continuar sem imprimir, procure o suporte.",
            13, Theme.TextMuted, margin: new Thickness(0, 3, 0, 0)));
        // O que o computador não deixou ver nunca conta como "está ok".
        if (_board is { Counts.NotEvaluable: > 0 } board)
            body.Children.Add(Text($"{(board.Counts.NotEvaluable == 1 ? "1 ponto" : $"{board.Counts.NotEvaluable} pontos")} não deu para ver. Isso não quer dizer que está ok.",
                13, Theme.StatusUnknown, FontWeights.SemiBold, new Thickness(0, 6, 0, 0)));
        AddClosingSlot(body, ref placed);
        return new Border { Style = Theme.BoardCard, Margin = new Thickness(0, 0, 0, 12), Child = body };
    }

    private FrameworkElement ClosingCard(ref bool placed)
    {
        var body = new StackPanel();
        body.Children.Add(Text("Voltou a imprimir?", 15, Theme.Text, FontWeights.SemiBold));
        AddClosingSlot(body, ref placed);
        return new Border
        {
            Style = Theme.BoardCard, Margin = new Thickness(0, 0, 0, 12), Child = body,
            BorderBrush = _pending is { Slot: QuestionSlot.Closing } ? Theme.Primary : Theme.Border,
            BorderThickness = new Thickness(_pending is { Slot: QuestionSlot.Closing } ? 2 : 1)
        };
    }

    private void AddClosingSlot(Panel body, ref bool placed)
    {
        if (_pending is { Slot: QuestionSlot.Closing } pending) { body.Children.Add(pending.Content); placed = true; }
        else if (_answered.TryGetValue(QuestionSlot.Closing, out var answer))
            body.Children.Add(Text(answer, 13, Theme.TextMuted, margin: new Thickness(0, 10, 0, 0)));
    }

    /// <summary>O cartão "O que eu fiz": o comando equivalente de cada correção, o antes e o depois e, só quando o computador leu de novo e confirmou, o "conferido".</summary>
    private static FrameworkElement ActionsCard(GuidedBoard board)
    {
        var body = new StackPanel();
        body.Children.Add(Text("O que eu fiz", 15, Theme.Text, FontWeights.SemiBold));

        foreach (var record in board.Actions)
        {
            body.Children.Add(Text(record.DisplayName, 13, Theme.Text, FontWeights.SemiBold, new Thickness(0, 10, 0, 0)));
            var terminal = new TerminalBlock();
            if (EquivalentCommands.For(record.ActionId, record.PrinterName) is { } command) terminal.Command(command);

            var step = board.StepFor(record);
            if (step is { Change: StepChange.Corrected })
            {
                terminal.Line($"antes: {step.PreviousSummary ?? "problema"} → depois: {step.Summary}");
                terminal.Checked();
            }
            else
                terminal.Line(record.Status == ActionStatus.Resolved ? record.Summary : record.VerificationDetail ?? record.Summary);
            body.Children.Add(terminal.Root);
        }
        return new Border { Style = Theme.BoardCard, Margin = new Thickness(0, 0, 0, 12), Child = body };
    }

    // ---------- perguntas ----------

    /// <summary>Pergunta com botões dentro do cartão do <paramref name="slot"/>. O primeiro botão já nasce com o foco.</summary>
    public Task<T> AskAsync<T>(QuestionSlot slot, string text, IReadOnlyList<ChatButton<T>> options, CancellationToken cancellationToken)
    {
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var content = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        content.Children.Add(Text(text, 13.5, Theme.Text));

        var row = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var option in options)
        {
            var button = new Button
            {
                Content = option.Label, Style = option.Primary ? Theme.AnswerButton : Theme.AnswerSecondaryButton,
                Margin = new Thickness(0, 0, 8, 8)
            };
            AutomationProperties.SetName(button, option.Label);
            button.Click += (_, _) =>
            {
                foreach (var b in row.Children.OfType<Button>()) b.IsEnabled = false;
                Finish(slot, content, $"Você respondeu: {option.Label}");
                answer.TrySetResult(option.Value);
            };
            row.Children.Add(button);
        }
        content.Children.Add(row);

        Begin(slot, content, () => row.Children.OfType<Button>().FirstOrDefault(b => b.IsEnabled));
        cancellationToken.Register(() =>
        {
            OnUi(() => Withdraw(content));
            answer.TrySetCanceled(cancellationToken);
        });
        return answer.Task;
    }

    /// <summary>Pergunta "quais?": caixas de seleção, "Marcar todas" e "Continuar" (só com ao menos uma marcada), num cartão próprio.</summary>
    public Task<IReadOnlyList<Choice>?> AskManyAsync(string text, IReadOnlyList<Choice> options, CancellationToken cancellationToken)
    {
        var answer = new TaskCompletionSource<IReadOnlyList<Choice>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var content = new StackPanel();
        content.Children.Add(Text(text, 14, Theme.Text, FontWeights.SemiBold));

        var boxes = new List<(CheckBox Box, Choice Option)>();
        var list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var option in options)
        {
            var box = new CheckBox { Content = option.Label, Foreground = Theme.Text, FontSize = 13.5, Margin = new Thickness(0, 4, 0, 4), MinHeight = 24 };
            AutomationProperties.SetName(box, option.Label);
            boxes.Add((box, option));
            list.Children.Add(box);
        }
        content.Children.Add(list);

        var ok = new Button { Content = GuidedSpeech.Continue, Style = Theme.AnswerButton, IsEnabled = false };
        var all = new Button { Content = GuidedSpeech.SelectAll, Style = Theme.AnswerSecondaryButton };
        var cancel = new Button { Content = GuidedSpeech.Cancel, Style = Theme.AnswerSecondaryButton };
        AutomationProperties.SetAutomationId(ok, "btn-many-ok");
        AutomationProperties.SetAutomationId(all, "btn-many-all");
        void Refresh() => ok.IsEnabled = boxes.Any(b => b.Box.IsChecked == true);
        foreach (var (box, _) in boxes) { box.Checked += (_, _) => Refresh(); box.Unchecked += (_, _) => Refresh(); }
        all.Click += (_, _) => { foreach (var (box, _) in boxes) box.IsChecked = true; };

        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var button in new[] { ok, all, cancel }) { button.Margin = new Thickness(0, 0, 8, 8); buttons.Children.Add(button); }
        content.Children.Add(buttons);

        ok.Click += (_, _) =>
        {
            var chosen = boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Option).ToList();
            Finish(QuestionSlot.Standalone, content, null);
            answer.TrySetResult(chosen);
        };
        cancel.Click += (_, _) =>
        {
            Finish(QuestionSlot.Standalone, content, null);
            answer.TrySetResult(null);
        };

        Begin(QuestionSlot.Standalone, content, () => boxes.FirstOrDefault().Box);
        cancellationToken.Register(() =>
        {
            OnUi(() => Withdraw(content));
            answer.TrySetCanceled(cancellationToken);
        });
        return answer.Task;
    }

    /// <summary>
    /// O cartão "Sua impressora está no Windows": nome e "usar como padrão" editáveis; modelo, porta e driver só leitura (vêm da
    /// leitura do Windows). "Salvar alterações" só fica ativo quando algo mudou; se renomear pede administrador, o aviso está no
    /// cartão ANTES de salvar. Embaixo, a página de teste com o nome atual. Quem valida e aplica é o fluxo.
    /// </summary>
    public Task<PrinterCardReply> AskPrinterCardAsync(InstalledPrinterCard card, CancellationToken cancellationToken)
    {
        var answer = new TaskCompletionSource<PrinterCardReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        var content = new StackPanel();
        var heading = Text(GuidedSpeech.PrinterInWindows, 15, Theme.Text, FontWeights.SemiBold);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level3);
        content.Children.Add(heading);

        if (card.Message is { } message)
        {
            var note = Text(message, 13, card.MessageIsError ? Theme.StatusProblem : Theme.StatusOk, FontWeights.SemiBold, new Thickness(0, 6, 0, 0));
            AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Assertive);
            content.Children.Add(note);
        }

        content.Children.Add(Text(GuidedSpeech.PrinterName, 12.5, Theme.TextMuted, FontWeights.SemiBold, new Thickness(0, 12, 0, 4)));
        var name = new TextBox { Style = Theme.CommentBox, Text = card.Name, MaxLength = PrinterNameRules.MaxLength, FontSize = 14, MinHeight = 0, AcceptsReturn = false };
        AutomationProperties.SetName(name, GuidedSpeech.PrinterName);
        AutomationProperties.SetAutomationId(name, "printer-card-name");
        content.Children.Add(name);
        if (card.RenameNeedsAdministrator)
            content.Children.Add(Text(GuidedSpeech.RenameNeedsAdministrator, 12.5, Theme.Warning, FontWeights.SemiBold, new Thickness(0, 4, 0, 0)));

        var makeDefault = new CheckBox
        {
            Content = GuidedSpeech.MakeDefault, IsChecked = card.IsDefault, IsEnabled = !card.IsDefault,
            Foreground = Theme.Text, FontSize = 13.5, Margin = new Thickness(0, 10, 0, 0), MinHeight = 24
        };
        AutomationProperties.SetAutomationId(makeDefault, "printer-card-default");
        content.Children.Add(makeDefault);
        if (card.IsDefault) content.Children.Add(Text(GuidedSpeech.AlreadyDefault, 12.5, Theme.TextMuted, margin: new Thickness(0, 2, 0, 0)));
        if (card.WindowsManagesDefault) content.Children.Add(Text(GuidedSpeech.WindowsManagesDefault, 12.5, Theme.TextMuted, margin: new Thickness(0, 2, 0, 0)));

        // Só leitura: o que o Windows mostra, sem caixa de edição.
        var facts = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var (label, value) in new[] { ("Modelo", card.Model ?? "não identificado"), ("Porta", card.Port), ("Driver", card.Driver) })
        {
            var line = Text($"{label}: {value}", 13, Theme.TextMuted, margin: new Thickness(0, 1, 0, 1));
            AutomationProperties.SetName(line, $"{label}: {value}");
            facts.Children.Add(line);
        }
        content.Children.Add(facts);

        var save = new Button { Content = GuidedSpeech.SaveChanges, Style = Theme.AnswerButton, IsEnabled = false, Margin = new Thickness(0, 0, 8, 8) };
        var testPage = new Button { Content = GuidedSpeech.PrintTestPageOn(card.Name), Style = Theme.AnswerSecondaryButton, Margin = new Thickness(0, 0, 8, 8) };
        var close = new Button { Content = GuidedSpeech.Continue, Style = Theme.AnswerSecondaryButton, Margin = new Thickness(0, 0, 8, 8) };
        AutomationProperties.SetAutomationId(save, "printer-card-save");
        AutomationProperties.SetAutomationId(testPage, "printer-card-testpage");
        AutomationProperties.SetAutomationId(close, "printer-card-continue");

        void Refresh() => save.IsEnabled = PrinterCardForm.HasChanges(card, name.Text, makeDefault.IsChecked == true);
        name.TextChanged += (_, _) => Refresh();
        makeDefault.Checked += (_, _) => Refresh();
        makeDefault.Unchecked += (_, _) => Refresh();

        void Reply(PrinterCardReply reply)
        {
            foreach (var b in new[] { save, testPage, close }) b.IsEnabled = false;
            Finish(QuestionSlot.Standalone, content, null);
            answer.TrySetResult(reply);
        }
        save.Click += (_, _) => Reply(new PrinterCardReply(PrinterCardCommand.Save, name.Text, makeDefault.IsChecked == true && !card.IsDefault));
        testPage.Click += (_, _) => Reply(new PrinterCardReply(PrinterCardCommand.PrintTestPage));
        close.Click += (_, _) => Reply(PrinterCardReply.Close);

        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        foreach (var button in new[] { save, testPage, close }) buttons.Children.Add(button);
        content.Children.Add(buttons);

        _testing = true;
        Begin(QuestionSlot.Standalone, content, () => name);
        cancellationToken.Register(() =>
        {
            OnUi(() => Withdraw(content));
            answer.TrySetCanceled(cancellationToken);
        });
        return answer.Task;
    }

    private void Begin(QuestionSlot slot, FrameworkElement content, Func<Control?> first)
    {
        _answered.Remove(slot);
        _pending = new Pending(slot, content);
        if (slot == QuestionSlot.Closing) _testing = true;
        Render();
        // Teclado e leitor de tela: o foco vai para o primeiro botão e o cartão entra na área visível.
        content.Dispatcher.BeginInvoke(() =>
        {
            first()?.Focus();
            content.BringIntoView();
        }, DispatcherPriority.Loaded);
    }

    private void Finish(QuestionSlot slot, FrameworkElement content, string? answered)
    {
        if (_pending?.Content != content) return;
        _pending = null;
        if (answered is not null)
        {
            _answered[slot] = answered;
            if (slot == QuestionSlot.Cause) _answeredCause = ActiveCause(_board);
        }
        Render();
    }

    /// <summary>De qual causa é a resposta guardada no lugar da causa: só ela mostra "Você respondeu: …".</summary>
    private string? _answeredCause;

    private static string? ActiveCause(GuidedBoard? board) =>
        board?.Causes.FirstOrDefault(c => c.IsActive) is { } c ? $"{c.Code}|{c.PrinterName}" : null;

    /// <summary>A pergunta foi retirada (tempo esgotado, janela fechando): sai do cartão sem registrar resposta.</summary>
    private void Withdraw(FrameworkElement content)
    {
        if (_pending?.Content != content) return;
        _pending = null;
        Render();
    }

    private void OnUi(Action action)
    {
        if (_root.Dispatcher.CheckAccess()) action();
        else _root.Dispatcher.BeginInvoke(action);
    }

    // ---------- pequenos desenhos ----------

    private static TextBlock Text(string text, double size, Brush color, FontWeight? weight = null, Thickness? margin = null) => new()
    {
        Text = text, FontSize = size, Foreground = color, FontWeight = weight ?? FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap, Margin = margin ?? new Thickness(0)
    };

    private static Border Pill(string text, Brush fg, Brush bg) => new()
    {
        Background = bg, CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2, 9, 3), Margin = new Thickness(0, 0, 6, 4),
        HorizontalAlignment = HorizontalAlignment.Left,
        Child = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = fg }
    };

    /// <summary>Solta um elemento do pai atual (um elemento só pode ter um pai).</summary>
    private static void Detach(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case Panel panel: panel.Children.Remove(element); break;
            case Decorator decorator: decorator.Child = null; break;
            case ContentControl control: control.Content = null; break;
        }
    }

    private static Button? FindTagged(DependencyObject root, string key)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button { Tag: string tag } button && tag == key) return button;
            if (FindTagged(child, key) is { } found) return found;
        }
        return null;
    }
}
