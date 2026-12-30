using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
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
        // Estilo de app do macOS (docs/superpowers/specs/2026-12-30-redesenho-macos-design.md): a ação na coluna larga da
        // esquerda; as verificações e a impressora, compactas, na coluna estreita da direita.
        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 380 });
        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AsideWidth), MinWidth = 280 });
        _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _leftHost = new Border { VerticalAlignment = VerticalAlignment.Top, Child = _left };
        AutomationProperties.SetName(_leftHost, "Verificações");
        AutomationProperties.SetAutomationId(_leftHost, "verification-left");

        _rightHost = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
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
            Padding = new Thickness(16, 16, 16, 22),
            Content = new Grid { Children = { _grid }, MaxWidth = (double)Application.Current.FindResource("HeaderMaxWidth") }
        };
        _root.SizeChanged += (_, e) => Arrange(e.NewSize.Width);
        Arrange(StackBelow + 1);
        Render();
    }

    /// <summary>Largura da coluna das verificações (a da direita).</summary>
    private const double AsideWidth = 330;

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

    /// <summary>A ação à esquerda e as verificações à direita quando cabe; em janela estreita, as verificações descem.</summary>
    private void Arrange(double width)
    {
        var stacked = width < StackBelow;
        _grid.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(AsideWidth);
        _grid.ColumnDefinitions[1].MinWidth = stacked ? 0 : 280;
        _grid.ColumnDefinitions[0].MinWidth = stacked ? 0 : 380;

        Grid.SetRow(_rightHost, 0);
        Grid.SetColumn(_rightHost, 0);
        Grid.SetRow(_leftHost, stacked ? 1 : 0);
        Grid.SetColumn(_leftHost, stacked ? 0 : 1);
        _leftHost.Margin = stacked ? new Thickness(0, 16, 0, 0) : new Thickness(20, 0, 0, 0);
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

    // ---------- coluna da direita: as verificações (lista agrupada compacta) e a impressora ----------

    private void RenderLeft()
    {
        _left.Children.Clear();
        var board = _board;
        var counts = board?.Counts ?? new StepCounts(0, 0, 0, 0);
        var recheck = board?.IsRecheck == true;
        var verifying = board is null || board.IsVerifying || board.Steps.Count == 0;
        var choosing = (board is null || board.Steps.Count == 0) && _pending is { Slot: QuestionSlot.Standalone };

        // Tela 1 (escolher): ainda não há verificação; o lado explica como o atendimento funciona.
        if (choosing)
        {
            HowItWorks();
            return;
        }

        // Título e contagem numa linha só: "Verifiquei 7 pontos ............ 6 ok · 1 com problema".
        var header = new DockPanel { Margin = new Thickness(2, 0, 2, 7) };
        var tally = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Bottom, Foreground = Theme.TextMuted };
        DockPanel.SetDock(tally, Dock.Right);
        if (verifying && board is { ExpectedSteps: > 0 })
            tally.Text = $"{counts.Healthy + counts.Problem + counts.NotEvaluable} de {board.ExpectedSteps}";
        else
        {
            void Add(int n, string what, Brush color)
            {
                if (n == 0) return;
                if (tally.Inlines.Count > 0) tally.Inlines.Add(new Run(" · "));
                tally.Inlines.Add(new Run($"{n} {what}") { Foreground = color });
            }
            Add(counts.Healthy, "ok", Theme.StatusOk);
            Add(counts.Problem, "com problema", Theme.StatusProblem);
            Add(counts.NotEvaluable, "não deu para ver", Theme.StatusUnknown);
        }
        header.Children.Add(tally);
        var title = choosing ? "Verificações"
            : verifying ? (recheck ? "Conferindo de novo…" : "Verificando…")
            : recheck ? $"Conferi de novo os {counts.Total} pontos" : $"Verifiquei {counts.Total} pontos";
        header.Children.Add(Text(title, 12, Theme.TextMuted, FontWeights.SemiBold));
        _left.Children.Add(header);

        // O problema primeiro (depois de verificar tudo); enquanto roda, na ordem em que acontece.
        var steps = board?.Steps ?? [];
        var ordered = verifying ? steps : steps.OrderBy(s => s.Status switch { StepStatus.Problem => 0, StepStatus.NotEvaluable => 1, _ => 2 }).ToList();
        var list = new StackPanel();
        AutomationProperties.SetName(list, "Lista das verificações");
        for (var i = 0; i < ordered.Count; i++)
        {
            if (i > 0) list.Children.Add(Hairline(ordered[i - 1].Status == StepStatus.Problem ? 0 : 40));
            list.Children.Add(StepLine(ordered[i]));
        }
        if (ordered.Count == 0)
            list.Children.Add(Text(choosing ? "Ainda não verifiquei nada: primeiro você escolhe a impressora." : "Começando…",
                12.5, Theme.TextMuted, margin: new Thickness(14, 12, 14, 12)));
        _left.Children.Add(Box(list));

        // "Nada foi mudado" só vale até a primeira correção: depois dela, a leitura é a conferência.
        var support = choosing ? null
            : board?.HasApplied == true || recheck ? "Li o computador de novo para ver o que a correção mudou."
            : "Só observei até aqui: nada foi mudado no seu computador.";
        if (support is not null) _left.Children.Add(Text(support, 11.5, Theme.TextMuted, margin: new Thickness(2, -6, 2, 14)));

        AddConnections(board);
    }

    /// <summary>"Como funciona" (tela 1): só olho, só corrijo com o seu ok, no fim um teste.</summary>
    private void HowItWorks()
    {
        _left.Children.Add(SectionLabel("Como funciona"));
        var list = new StackPanel();
        (string Glyph, Brush Color, string Text)[] items =
        [
            ("", Theme.TileBlue, "Confiro 7 pontos do Windows. Só olho: nada é alterado."),
            ("", Theme.TileGreen, "Se achar algo, explico e só corrijo com o seu ok."),
            ("", Theme.TilePurple, "No fim, imprimimos um teste para confirmar.")
        ];
        for (var i = 0; i < items.Length; i++)
        {
            if (i > 0) list.Children.Add(Hairline(47));
            var row = new DockPanel { Margin = new Thickness(14, 11, 14, 11) };
            var tile = Tile(items[i].Glyph, items[i].Color, 22);
            tile.Margin = new Thickness(0, 0, 11, 0);
            tile.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(tile, Dock.Left);
            row.Children.Add(tile);
            row.Children.Add(Text(items[i].Text, 13, Theme.Text));
            list.Children.Add(row);
        }
        _left.Children.Add(Box(list));
    }

    private FrameworkElement StepLine(StepRow step)
    {
        var running = step.Status == StepStatus.Running;
        var problem = step.Status == StepStatus.Problem;
        var (_, _, _, spoken) = Look(step.Status);

        var dot = StatusDot(step.Status);
        dot.Margin = new Thickness(0, 1, 10, 0);
        dot.VerticalAlignment = VerticalAlignment.Top;
        AutomationProperties.SetName(dot, $"{step.Label}: {spoken}");
        if (running) Motion.Pulse(dot);

        var name = new WrapPanel();
        name.Children.Add(new TextBlock
        {
            Text = step.Label, FontSize = 13, Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center,
            FontWeight = problem ? FontWeights.SemiBold : FontWeights.Normal
        });
        if (step.Change != StepChange.None)
        {
            var tag = Pill(step.Change == StepChange.Corrected ? "corrigido agora" : "resolvido agora", Theme.StatusOk, Theme.StatusOkSoft);
            tag.Margin = new Thickness(6, 0, 0, 0);
            name.Children.Add(tag);
        }

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(name);
        // O que está ok fica só com o nome (compacto); o resto diz o que foi visto.
        if (step.Status != StepStatus.Healthy)
        {
            var sentence = new TextBlock
            {
                Text = SentenceOf(step), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0),
                Foreground = step.Status switch
                {
                    StepStatus.Problem => Theme.Warning,
                    StepStatus.NotEvaluable => Theme.StatusUnknown,
                    _ => Theme.TextMuted
                }
            };
            if (running) Motion.Pulse(sentence);
            text.Children.Add(sentence);
        }

        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(text, 1);
        line.Children.Add(dot);
        line.Children.Add(text);

        if (!running && step.Detail is { } detail)
        {
            var open = _open.Contains(step.Key);
            var more = new Button
            {
                Content = new TextBlock { Text = open ? "" : "", FontFamily = Theme.Icons, FontSize = 10, Foreground = Theme.TextMuted },
                Style = Theme.LinkButton, Padding = new Thickness(7, 5, 7, 5), VerticalAlignment = VerticalAlignment.Top,
                Tag = step.Key, Margin = new Thickness(6, -2, 0, 0), ToolTip = open ? "Esconder o que foi lido" : "Ver o que foi lido"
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
                terminal.Margin = new Thickness(0, 8, 0, 2);
                Grid.SetRow(terminal, 1);
                Grid.SetColumn(terminal, 0);
                Grid.SetColumnSpan(terminal, 3);
                line.Children.Add(terminal);
            }
        }

        // O problema ganha o fundo laranja-claro de destaque (como a linha selecionada de uma lista do macOS, em tom de alerta).
        return new Border { Padding = new Thickness(14, 9, 8, 9), Background = problem ? ProblemRowBackground : Brushes.Transparent, Child = line };
    }

    private static readonly Brush ProblemRowBackground = Frozen(Color.FromArgb(0x14, 0xFF, 0x95, 0x00));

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

    /// <summary>A bolinha de status: ✓ verde, ! laranja, — cinza, ou azul enquanto verifica.</summary>
    private static Border StatusDot(StepStatus status)
    {
        var (fill, glyph, icon) = status switch
        {
            StepStatus.Healthy => (Theme.TileGreen, "", true),
            StepStatus.Problem => (Theme.TileOrange, "!", false),
            StepStatus.NotEvaluable => (Theme.TileGray, "—", false),
            _ => (Theme.Primary, "", false)
        };
        return new Border
        {
            Width = 17, Height = 17, CornerRadius = new CornerRadius(8.5), Background = fill,
            Child = new TextBlock
            {
                Text = glyph, Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = icon ? 8.5 : 11,
                FontFamily = icon ? Theme.Icons : SystemFonts.MessageFontFamily,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
    }

    // ---------- coluna da esquerda: a ação (o que foi encontrado e o que fazer) ----------

    private void RenderRight()
    {
        _right.Children.Clear();
        var board = _board;
        var placed = false;

        if (board is null || !board.HasRanking)
        {
            var choosing = (board is null || board.Steps.Count == 0) && _pending is { Slot: QuestionSlot.Standalone };
            _right.Children.Add(choosing
                ? Heading("Qual impressora não está imprimindo?", "Encontrei estas impressoras neste computador. Escolha uma para eu verificar.")
                : Heading(
                    board?.IsRecheck == true ? "Conferindo de novo" : "O que encontrei",
                    board?.IsRecheck == true ? "Estou lendo o computador de novo para ver o que a correção mudou." : "Ainda estou verificando. Mostro aqui o que eu encontrar."));
            if (board is { IsRecheck: true, Actions.Count: > 0 }) _right.Children.Add(ActionsCard(board));
            Standalone(ref placed);
            return;
        }

        var active = board.Causes.FirstOrDefault(c => c.IsActive);
        if (board.ResolvedByReading)
            _right.Children.Add(Heading("Pelo que o computador mostra, está resolvido",
                "Esta é a leitura do computador. Falta você confirmar que voltou a imprimir."));
        else if (board.IsRecheck)
            _right.Children.Add(Heading("Ainda não está resolvido", "Veja o que sobrou depois da correção."));
        else if (board.NoCauseFound)
            _right.Children.Add(Heading("O que encontrei", board.Counts.Healthy == 0 ? "Não deu para verificar nada."
                : board.Counts.NotEvaluable > 0 ? "Nenhum problema nos pontos que deu para ver." : "Nenhum problema nos pontos verificados."));
        else if (active is null)
            _right.Children.Add(Heading("O que encontrei", "Em ordem: primeiro o que impede de imprimir"));

        if (board.Actions.Count > 0) _right.Children.Add(ActionsCard(board));

        // A causa ativa é o centro da tela; as outras ficam numa lista curta embaixo ("depois desta", "só um aviso").
        var number = 0;
        var others = new List<(int Number, RankedCause Cause)>();
        foreach (var cause in board.Causes)
        {
            number++;
            if (cause.IsActive) _right.Children.Add(CauseCard(number, cause, ref placed));
            else others.Add((number, cause));
        }
        if (others.Count > 0)
        {
            _right.Children.Add(SectionLabel(active is null ? "Também encontrei" : "Depois desta"));
            var list = new StackPanel();
            for (var i = 0; i < others.Count; i++)
            {
                if (i > 0) list.Children.Add(Hairline(44));
                list.Children.Add(OtherCause(others[i].Number, others[i].Cause));
            }
            _right.Children.Add(Box(list));
        }

        if (board.NoCauseFound) _right.Children.Add(NoCauseCard(ref placed));
        else if (board.IsRecheck && (_pending is { Slot: QuestionSlot.Closing } || _answered.ContainsKey(QuestionSlot.Closing)))
            _right.Children.Add(ClosingCard(ref placed));

        Standalone(ref placed);

        if (board.Causes.Any(c => c.IsBlocking))
            _right.Children.Add(Text("Se nada disso resolver, o atendimento vai ao suporte com tudo o que foi verificado.",
                12, Theme.TextMuted, margin: new Thickness(2, 0, 0, 0)));
    }

    /// <summary>
    /// O modelo de cada impressora USB, à vista (não só no "Ver mais"): o modelo em destaque, de onde veio e, se houver, o
    /// cuidado a ter. "Não identificado" também aparece, com o motivo: calar sobre isso pareceria que está tudo certo.
    /// </summary>
    private void AddConnections(GuidedBoard? board)
    {
        if (board is null || board.Connections.Count == 0) return;

        _left.Children.Add(SectionLabel("Impressora ligada por USB"));
        var list = new StackPanel();
        for (var i = 0; i < board.Connections.Count; i++)
        {
            var card = board.Connections[i];
            var (fg, bg) = card.Tone switch
            {
                ConnectionTone.Confirmed => (Theme.StatusOk, Theme.StatusOkSoft),
                ConnectionTone.Warning => (Theme.Warning, Theme.WarningSoft),
                _ => (Theme.StatusUnknown, Theme.StatusUnknownSoft)
            };

            var info = new StackPanel();
            info.Children.Add(Text(card.Headline, 13, Theme.Text, FontWeights.SemiBold));
            info.Children.Add(Text($"Fila \"{card.PrinterName}\"" + (card.Port is null ? "" : $" · porta {card.Port}"), 11.5, Theme.TextMuted, margin: new Thickness(0, 2, 0, 0)));
            info.Children.Add(Text(card.Source, 11.5, Theme.TextMuted, margin: new Thickness(0, 3, 0, 0)));
            if (card.Note is not null)
                info.Children.Add(Text(card.Note, 11.5, card.Tone == ConnectionTone.Warning ? Theme.Warning : Theme.TextMuted, margin: new Thickness(0, 3, 0, 0)));
            var tag = Pill(card.Tag, fg, bg);
            tag.Margin = new Thickness(0, 6, 0, 0);
            info.Children.Add(tag);

            var row = new DockPanel { Margin = new Thickness(14, 11, 14, 11) };
            var tile = Tile("", Theme.TileBlue, 28);
            tile.Margin = new Thickness(0, 0, 11, 0);
            tile.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(tile, Dock.Left);
            row.Children.Add(tile);
            row.Children.Add(info);
            AutomationProperties.SetName(row, $"{card.Tag}: {card.Headline}, fila {card.PrinterName}");
            if (i > 0) list.Children.Add(Hairline(53));
            list.Children.Add(row);
        }
        _left.Children.Add(Box(list));
    }

    /// <summary>Pergunta que não achou onde se pendurar (ex.: "quais impressoras?") ganha uma caixa própria.</summary>
    private void Standalone(ref bool placed)
    {
        if (placed || _pending is null) return;
        placed = true;
        if (_pending.Content.Tag as string == BareContent)
        {
            _right.Children.Add(_pending.Content);
            return;
        }
        var card = Box(_pending.Content, new Thickness(18, 16, 18, 16));
        card.BorderBrush = Theme.PrimaryBorder;
        _right.Children.Add(card);
    }

    private static FrameworkElement Heading(string title, string subtitle)
    {
        var panel = new StackPanel { Margin = new Thickness(2, 0, 0, 14) };
        var heading = Text(title, 21, Theme.Text, FontWeights.SemiBold);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        panel.Children.Add(heading);
        panel.Children.Add(Text(subtitle, 13, Theme.TextMuted, margin: new Thickness(0, 3, 0, 0)));
        return panel;
    }

    /// <summary>A causa ativa: o centro da tela. Quadradinho de ícone, a linha do que é, o título grande, a explicação e a pergunta.</summary>
    private FrameworkElement CauseCard(int number, RankedCause cause, ref bool placed)
    {
        var (eyebrow, eyebrowColor, glyph, tileColor) = !cause.IsBlocking ? ("Aviso", Theme.StatusUnknown, "", Theme.TileGray)
            : cause.Treatment switch
            {
                CauseTreatment.Fix => ("Encontrei o problema", Theme.Warning, "", Theme.TileOrange),
                CauseTreatment.Person => ("Precisa de alguém na impressora", Theme.Person, "", Theme.TileOrange),
                _ => ("Vai ao suporte", Theme.StatusUnknown, "", Theme.TileGray)
            };

        var body = new StackPanel();
        body.Children.Add(Text(eyebrow, 12, eyebrowColor, FontWeights.SemiBold));
        var title = Text(cause.Title, 20, Theme.Text, FontWeights.SemiBold, new Thickness(0, 3, 0, 0));
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        body.Children.Add(title);
        // A pergunta já repete a explicação ("... está pausada. Posso liberar?"): com ela na tela, a explicação sozinha seria texto dobrado.
        if (!(_pending is { Slot: QuestionSlot.Cause }))
            body.Children.Add(Text(CauseWording.Plain(cause.Code, cause.PrinterName, cause.Description), 13, Theme.TextMuted, margin: new Thickness(0, 6, 0, 0)));

        FrameworkElement? slot = null;
        if (_pending is { Slot: QuestionSlot.Cause } pending) { slot = pending.Content; placed = true; }
        else if (_answered.TryGetValue(QuestionSlot.Cause, out var answer)) slot = Text(answer, 12.5, Theme.TextMuted, margin: new Thickness(0, 12, 0, 0));
        else if (cause.Treatment == CauseTreatment.Support)
            slot = Text("Não consigo resolver isso por aqui. O atendimento vai ao suporte com tudo o que foi verificado.", 13, Theme.Text, margin: new Thickness(0, 12, 0, 0));
        if (slot is not null) body.Children.Add(slot);

        var tile = Tile(glyph, tileColor, 40);
        tile.Margin = new Thickness(0, 2, 14, 0);
        tile.VerticalAlignment = VerticalAlignment.Top;
        AutomationProperties.SetName(tile, $"Causa {number}");

        var row = new DockPanel();
        DockPanel.SetDock(tile, Dock.Left);
        row.Children.Add(tile);
        row.Children.Add(body);
        return Box(row, new Thickness(20, 18, 20, 18));
    }

    /// <summary>Uma causa que não é a da vez: número, título e por que espera.</summary>
    private static FrameworkElement OtherCause(int number, RankedCause cause)
    {
        var circle = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = Theme.StatusUnknownSoft, Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = number.ToString(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Theme.StatusUnknown, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        AutomationProperties.SetName(circle, $"Causa {number}");
        var text = new StackPanel();
        text.Children.Add(Text(cause.Title, 13, Theme.Text));
        text.Children.Add(Text(cause.IsBlocking ? "depois desta" : "Só um aviso: não impede de imprimir.", 11.5, Theme.TextMuted, margin: new Thickness(0, 1, 0, 0)));
        var row = new DockPanel { Margin = new Thickness(14, 10, 14, 10) };
        DockPanel.SetDock(circle, Dock.Left);
        row.Children.Add(circle);
        row.Children.Add(text);
        return row;
    }

    private FrameworkElement NoCauseCard(ref bool placed)
    {
        var body = new StackPanel();
        body.Children.Add(Text("Não encontrei problema", 15, Theme.Text, FontWeights.SemiBold));
        body.Children.Add(Text(
            "Não achei nada que impeça de imprimir no que eu verifiquei. Isso não garante que a impressão esteja funcionando: se continuar sem imprimir, procure o suporte.",
            13, Theme.TextMuted, margin: new Thickness(0, 4, 0, 0)));
        // O que o computador não deixou ver nunca conta como "está ok".
        if (_board is { Counts.NotEvaluable: > 0 } board)
            body.Children.Add(Text($"{(board.Counts.NotEvaluable == 1 ? "1 ponto" : $"{board.Counts.NotEvaluable} pontos")} não deu para ver. Isso não quer dizer que está ok.",
                13, Theme.StatusUnknown, FontWeights.SemiBold, new Thickness(0, 6, 0, 0)));
        AddClosingSlot(body, ref placed);
        return Box(body, new Thickness(20, 18, 20, 18));
    }

    private FrameworkElement ClosingCard(ref bool placed)
    {
        var body = new StackPanel();
        body.Children.Add(Text("Voltou a imprimir?", 15, Theme.Text, FontWeights.SemiBold));
        AddClosingSlot(body, ref placed);
        var card = Box(body, new Thickness(20, 18, 20, 18));
        if (_pending is { Slot: QuestionSlot.Closing }) card.BorderBrush = Theme.PrimaryBorder;
        return card;
    }

    private void AddClosingSlot(Panel body, ref bool placed)
    {
        if (_pending is { Slot: QuestionSlot.Closing } pending) { body.Children.Add(pending.Content); placed = true; }
        else if (_answered.TryGetValue(QuestionSlot.Closing, out var answer))
            body.Children.Add(Text(answer, 12.5, Theme.TextMuted, margin: new Thickness(0, 10, 0, 0)));
    }

    /// <summary>
    /// "O que eu fiz": cada correção com o antes → depois e, só quando o computador leu de novo e confirmou, o "conferido". O
    /// comando equivalente fica em "Detalhes técnicos", fechado (é para o técnico, não para a pessoa).
    /// </summary>
    private FrameworkElement ActionsCard(GuidedBoard board)
    {
        var list = new StackPanel();
        for (var i = 0; i < board.Actions.Count; i++)
        {
            var record = board.Actions[i];
            var step = board.StepFor(record);
            var corrected = step is { Change: StepChange.Corrected };

            var item = new StackPanel { Margin = new Thickness(14, 11, 14, 11) };
            var head = new DockPanel();
            if (corrected)
            {
                var done = Text("✓ conferido", 11.5, Theme.StatusOk, FontWeights.SemiBold);
                done.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(done, Dock.Right);
                head.Children.Add(done);
            }
            head.Children.Add(Text(record.DisplayName, 13, Theme.Text, FontWeights.SemiBold));
            item.Children.Add(head);

            if (corrected)
            {
                var change = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
                change.Children.Add(Pill($"Antes: {step!.PreviousSummary ?? "problema"}", Theme.Warning, Theme.WarningSoft));
                change.Children.Add(new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 10, Foreground = Theme.TextSubtle, Margin = new Thickness(2, 4, 8, 0) });
                change.Children.Add(Pill($"Depois: {step.Summary}", Theme.StatusOk, Theme.StatusOkSoft));
                item.Children.Add(change);
            }
            else
                item.Children.Add(Text(record.Status == ActionStatus.Resolved ? record.Summary : record.VerificationDetail ?? record.Summary,
                    12, Theme.TextMuted, margin: new Thickness(0, 4, 0, 0)));

            var key = $"action:{i}";
            var open = _open.Contains(key);
            var details = new Button
            {
                Style = Theme.LinkButton, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(0, 4, 4, 2), Margin = new Thickness(0, 6, 0, 0),
                Content = new TextBlock { Text = (open ? "▾ " : "▸ ") + "Detalhes técnicos", FontSize = 11.5, Foreground = Theme.TextMuted }
            };
            AutomationProperties.SetName(details, open ? "Esconder detalhes técnicos" : "Detalhes técnicos");
            details.Click += (_, _) =>
            {
                if (!_open.Add(key)) _open.Remove(key);
                RenderRight();
            };
            item.Children.Add(details);
            if (open)
            {
                var terminal = new TerminalBlock();
                if (EquivalentCommands.For(record.ActionId, record.PrinterName) is { } command) terminal.Command(command);
                if (corrected) terminal.Line($"antes: {step!.PreviousSummary ?? "problema"} → depois: {step.Summary}").Checked();
                else terminal.Line(record.VerificationDetail ?? record.Summary);
                terminal.Root.Margin = new Thickness(0, 6, 0, 0);
                item.Children.Add(terminal.Root);
            }

            if (i > 0) list.Children.Add(Hairline(14));
            list.Children.Add(item);
        }

        var panel = new StackPanel();
        panel.Children.Add(SectionLabel("O que eu fiz"));
        panel.Children.Add(Box(list));
        return panel;
    }

    // ---------- peças do estilo (caixas agrupadas, traço fino, quadradinho de ícone) ----------

    /// <summary>A caixa branca das listas agrupadas: cantos de 12 px e traço fino, sem sombra.</summary>
    private static Border Box(UIElement child, Thickness? padding = null) => new()
    {
        Background = Theme.Surface, BorderBrush = Theme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
        Padding = padding ?? new Thickness(0), Margin = new Thickness(0, 0, 0, 14), Child = child, ClipToBounds = false
    };

    private static TextBlock SectionLabel(string text) => Text(text, 12, Theme.TextMuted, FontWeights.SemiBold, new Thickness(2, 2, 0, 7));

    private static Border Hairline(double indent) => new() { Height = 1, Background = Theme.Hairline, Margin = new Thickness(indent, 0, 0, 0) };

    private static Border Tile(string glyph, Brush color, double size) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.25), Background = color,
        Child = new TextBlock
        {
            Text = glyph, FontFamily = Theme.Icons, FontSize = size * 0.5, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        }
    };

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    // ---------- perguntas ----------

    /// <summary>Pergunta com botões dentro do cartão do <paramref name="slot"/>. O primeiro botão já nasce com o foco.</summary>
    public Task<T> AskAsync<T>(QuestionSlot slot, string text, IReadOnlyList<ChatButton<T>> options, CancellationToken cancellationToken)
    {
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var content = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        content.Children.Add(Text(text, 13, Theme.TextMuted));

        // Como nos apps do macOS: botões à direita, o principal por último (o foco do teclado vai nele assim mesmo).
        var row = new WrapPanel { Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        Button? primary = null;
        foreach (var option in options.OrderBy(o => o.Primary))
        {
            var button = new Button
            {
                Content = option.Label, Style = option.Primary ? Theme.AnswerButton : Theme.AnswerSecondaryButton,
                Margin = new Thickness(8, 0, 0, 8)
            };
            if (option.Primary) primary = button;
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

        Begin(slot, content, () => primary is { IsEnabled: true } ? primary : row.Children.OfType<Button>().FirstOrDefault(b => b.IsEnabled));
        cancellationToken.Register(() =>
        {
            OnUi(() => Withdraw(content));
            answer.TrySetCanceled(cancellationToken);
        });
        return answer.Task;
    }

    /// <summary>
    /// "Qual impressora?" (tela 1 do desenho): uma linha por impressora com bolinha de seleção, ícone, nome e etiquetas; as
    /// virtuais separadas embaixo; "Cancelar" e "Verificar a …" à direita. Uma impressora por vez (com uma física só, ela já
    /// vem marcada). O texto completo de cada opção continua sendo o que vai para o relatório.
    /// </summary>
    public Task<IReadOnlyList<Choice>?> AskManyAsync(string text, IReadOnlyList<Choice> options, CancellationToken cancellationToken)
    {
        var answer = new TaskCompletionSource<IReadOnlyList<Choice>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var content = new StackPanel { Tag = BareContent };
        AutomationProperties.SetName(content, text);

        var group = $"impressoras-{Guid.NewGuid():N}";
        var rows = new List<(RadioButton Row, Choice Option)>();
        var ok = new Button { Style = Theme.AnswerButton, IsEnabled = false };
        var cancel = new Button { Content = GuidedSpeech.Cancel, Style = Theme.AnswerSecondaryButton };
        AutomationProperties.SetAutomationId(ok, "btn-many-ok");
        AutomationProperties.SetAutomationId(cancel, "btn-many-cancel");

        void Refresh()
        {
            var chosen = rows.FirstOrDefault(r => r.Row.IsChecked == true).Option;
            ok.IsEnabled = chosen is not null;
            ok.Content = chosen is null ? GuidedSpeech.Continue : $"Verificar a {chosen.Title ?? chosen.Label}";
            AutomationProperties.SetName(ok, ok.Content.ToString());
        }

        Border List(IEnumerable<Choice> items)
        {
            var list = new StackPanel();
            var first = true;
            foreach (var option in items)
            {
                if (!first) list.Children.Add(Hairline(74));
                first = false;

                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(Text(option.Title ?? option.Label, 13, Theme.Text, option.IsVirtual ? FontWeights.Normal : FontWeights.SemiBold));
                var tags = option.IsVirtual ? "Virtual · só gera arquivo" : string.Join(" · ", option.Tags ?? []);
                if (tags.Length > 0) info.Children.Add(Text(tags, 11.5, Theme.TextMuted, margin: new Thickness(0, 1, 0, 0)));

                var line = new DockPanel();
                var tile = option.IsVirtual ? Tile("", Theme.TileGray, 32) : Tile("", Theme.TileBlue, 32);
                tile.Margin = new Thickness(0, 0, 12, 0);
                DockPanel.SetDock(tile, Dock.Left);
                line.Children.Add(tile);
                if (option.Warning is { } warning)
                {
                    var chip = Pill(warning, Theme.Warning, Theme.WarningSoft);
                    chip.Margin = new Thickness(10, 0, 0, 0);
                    chip.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(chip, Dock.Right);
                    line.Children.Add(chip);
                }
                line.Children.Add(info);

                var row = new RadioButton { Style = Theme.ListRowRadio, GroupName = group, Content = line };
                AutomationProperties.SetName(row, option.Label);
                row.Checked += (_, _) => Refresh();
                rows.Add((row, option));
                list.Children.Add(row);
            }
            return Box(list);
        }

        var physical = options.Where(o => !o.IsVirtual).ToList();
        var virtuals = options.Where(o => o.IsVirtual).ToList();
        if (physical.Count > 0)
        {
            content.Children.Add(SectionLabel("Impressoras"));
            content.Children.Add(List(physical));
        }
        if (virtuals.Count > 0)
        {
            content.Children.Add(SectionLabel("Impressoras virtuais (só geram arquivo)"));
            content.Children.Add(List(virtuals));
        }
        if (physical.Count == 1) rows[0].Row.IsChecked = true;
        Refresh();

        var footer = new DockPanel { Margin = new Thickness(0, 2, 0, 0), LastChildFill = false };
        var hint = Text("Leva uns 10 segundos.", 12, Theme.TextMuted);
        hint.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(hint, Dock.Left);
        footer.Children.Add(hint);
        foreach (var button in new[] { ok, cancel })
        {
            button.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(button, Dock.Right);
            footer.Children.Add(button);
        }
        content.Children.Add(footer);

        ok.Click += (_, _) =>
        {
            var chosen = rows.Where(r => r.Row.IsChecked == true).Select(r => r.Option).ToList();
            Finish(QuestionSlot.Standalone, content, null);
            answer.TrySetResult(chosen);
        };
        cancel.Click += (_, _) =>
        {
            Finish(QuestionSlot.Standalone, content, null);
            answer.TrySetResult(null);
        };

        Begin(QuestionSlot.Standalone, content, () => rows.FirstOrDefault(r => r.Row.IsChecked == true).Row ?? rows.FirstOrDefault().Row);
        cancellationToken.Register(() =>
        {
            OnUi(() => Withdraw(content));
            answer.TrySetCanceled(cancellationToken);
        });
        return answer.Task;
    }

    /// <summary>Marca o conteúdo de pergunta que já traz as próprias caixas (não ganha a caixa em volta).</summary>
    private const string BareContent = "bare";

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

        var buttons = new WrapPanel { Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var button in new[] { close, testPage, save })
        {
            button.Margin = new Thickness(8, 0, 0, 8);
            buttons.Children.Add(button);
        }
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
