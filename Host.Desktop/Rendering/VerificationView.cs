using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;
using AutomationPlatform.Platform.Windows.Elevation;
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

    /// <param name="Driver">A pergunta confirma a instalação deste driver (a tela 2 do desenho); null = outra pergunta.</param>
    private sealed record Pending(QuestionSlot Slot, FrameworkElement Content, DriverModel? Driver = null);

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
        _layer.Children.Add(_grid);

        _root = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(16, 16, 16, 22),
            Content = _layer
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
        FinishWorkingIfDone(board);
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
        _width = width;
        // Tela 3 (corrigindo): um cartão só, centralizado; as verificações voltam quando a conferência termina.
        var working = _working is not null;
        _leftHost.Visibility = working ? Visibility.Collapsed : Visibility.Visible;
        _rightHost.MaxWidth = working ? 640 : double.PositiveInfinity;
        _rightHost.HorizontalAlignment = working ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;

        var stacked = width < StackBelow;
        var noAside = stacked || working;
        _grid.ColumnDefinitions[1].Width = noAside ? new GridLength(0) : new GridLength(AsideWidth);
        _grid.ColumnDefinitions[1].MinWidth = noAside ? 0 : 280;
        _grid.ColumnDefinitions[0].MinWidth = stacked ? 0 : 380;

        Grid.SetRow(_rightHost, 0);
        Grid.SetColumn(_rightHost, 0);
        Grid.SetRow(_leftHost, stacked ? 1 : 0);
        Grid.SetColumn(_leftHost, stacked ? 0 : 1);
        _leftHost.Margin = stacked ? new Thickness(0, 16, 0, 0) : new Thickness(20, 0, 0, 0);
    }

    private void Render()
    {
        // Mudou de tela (escolher → verificar → corrigir...): a antiga sai em fade-out por cima e a nova entra em fade-in.
        var key = ScreenKey();
        var changed = _screenKey is not null && key != _screenKey;
        _screenKey = key;
        if (changed) FadeOutOldScreen();

        // As perguntas vivem fora do desenho (são criadas uma vez); antes de refazer a coluna, soltam-se do cartão antigo.
        if (_pending is { } p) Detach(p.Content);

        Arrange(_width);
        RenderLeft();
        RenderRight();
        if (changed) Motion.ScreenIn(_grid);
        Changed?.Invoke();
    }

    /// <summary>A camada do quadro: o quadro e, por instantes, a "foto" da tela anterior esmaecendo por cima.</summary>
    private readonly Grid _layer = new() { MaxWidth = (double)Application.Current.FindResource("HeaderMaxWidth") };

    private string? _screenKey;

    /// <summary>O que define "uma tela" (não muda a cada verificação que chega, só quando a etapa ou a pergunta muda).</summary>
    private string ScreenKey() =>
        $"{_working is not null}|{_pending?.Slot}|{_pending?.Content.Tag}|{JourneyStages.Of(_board, _testing, false)}|{_board?.HasRanking}|{_answered.ContainsKey(QuestionSlot.Closing)}";

    private void FadeOutOldScreen()
    {
        if (!Motion.Enabled || _grid.ActualWidth < 1 || _grid.ActualHeight < 1) return;
        var dpi = VisualTreeHelper.GetDpi(_grid);
        var photo = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)Math.Ceiling(_grid.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(_grid.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        photo.Render(_grid);
        var ghost = new Image
        {
            Source = photo, Width = _grid.ActualWidth, Height = _grid.ActualHeight, Stretch = Stretch.Fill, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        };
        _layer.Children.Add(ghost);
        Motion.FadeAway(ghost, () => _layer.Children.Remove(ghost), 200);
    }

    /// <summary>A última largura medida (o progresso muda o layout sem a janela mudar de tamanho).</summary>
    private double _width = StackBelow + 1;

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

        // Tela 5: o resumo do atendimento e onde o relatório fica.
        if (_pending is { Slot: QuestionSlot.Closing } result && result.Content.Tag as string == TestResultContent)
        {
            AttendanceSummary(board);
            return;
        }

        // Telas 4 e 5 (corrigido e conferido): o antes → depois e as verificações numa linha só, como no desenho.
        if (board is { HasApplied: true, IsRecheck: true, IsVerifying: false, HasRanking: true } done && !done.Causes.Any(c => c.IsBlocking) && !_showRead)
        {
            BeforeAfter(done);
            ChecksSummary(done);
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
            list.Children.Add(Text("Começando…", 12.5, Theme.TextMuted, margin: new Thickness(14, 12, 14, 12)));
        _left.Children.Add(Box(list));

        // Um link só, como no desenho: abre (ou fecha) o que foi lido em cada verificação.
        if (!verifying && ordered.Any(s => s.Detail is not null))
        {
            var read = new Button
            {
                Style = Theme.LinkButton, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(2, 0, 4, 2), Margin = new Thickness(0, -8, 0, 12),
                Content = Text(_showRead ? "Esconder o que foi lido" : "Ver o que foi lido de cada uma", 12, Theme.PrimaryText)
            };
            AutomationProperties.SetAutomationId(read, "btn-see-read");
            read.Click += (_, _) =>
            {
                _showRead = !_showRead;
                RenderLeft();
                Motion.Reveal(_left);
            };
            _left.Children.Add(read);
        }

        AddConnections(board);
    }

    /// <summary>"Antes e depois" (tela 4): o estado curto antes da correção e depois dela, conferido lendo o Windows de novo.</summary>
    private void BeforeAfter(GuidedBoard board)
    {
        var corrected = board.Actions.Where(a => board.StepFor(a) is { Change: StepChange.Corrected }).ToList();
        if (corrected.Count == 0) return;

        _left.Children.Add(SectionLabel("Antes e depois"));
        var body = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
        foreach (var record in corrected)
        {
            var (before, after) = BeforeAfterWords(record.ActionId);
            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(StateChip("Antes", before, Theme.Warning, Theme.WarningSoft));
            var arrow = new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 12, Foreground = Theme.TextSubtle, Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(arrow, 1);
            row.Children.Add(arrow);
            var chip = StateChip("Depois", after, Theme.StatusOk, Theme.StatusOkSoft);
            Grid.SetColumn(chip, 2);
            row.Children.Add(chip);
            body.Children.Add(row);
        }
        body.Children.Add(Text("Conferido lendo o Windows de novo, não só pelo que eu fiz.", 11.5, Theme.TextMuted));
        _left.Children.Add(Box(body));
    }

    /// <summary>Antes e depois, em palavras curtas, para cada correção.</summary>
    private static (string Before, string After) BeforeAfterWords(string actionId) =>
        DriverFor(actionId) is not null ? ("Sem driver", "Pronta")
        : actionId == PrinterActionIds.ResumePrinter ? ("Pausada", "Liberada")
        : actionId == PrinterActionIds.RestartSpooler ? ("Parado", "Rodando")
        : ("Com problema", "Resolvido");

    private static Border StateChip(string when, string state, Brush fg, Brush bg)
    {
        var stack = new StackPanel();
        stack.Children.Add(Text(when, 11, fg));
        stack.Children.Add(Text(state, 13, fg, FontWeights.SemiBold));
        return new Border { Background = bg, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 10, 8), Child = stack };
    }

    /// <summary>"Verificações · 7 ok" (telas 4 e 5): uma linha com o que foi conferido e o link para ver tudo.</summary>
    private void ChecksSummary(GuidedBoard board)
    {
        var counts = board.Counts;
        var header = new DockPanel { Margin = new Thickness(2, 2, 2, 7) };
        var pill = counts.Problem + counts.NotEvaluable == 0
            ? Pill($"{counts.Healthy} ok", Theme.StatusOk, Theme.StatusOkSoft)
            : Pill($"{counts.Healthy} ok · {counts.Problem + counts.NotEvaluable} a ver", Theme.Warning, Theme.WarningSoft);
        pill.Margin = new Thickness(0);
        DockPanel.SetDock(pill, Dock.Right);
        header.Children.Add(pill);
        header.Children.Add(Text("Verificações", 12, Theme.TextMuted, FontWeights.SemiBold));
        _left.Children.Add(header);

        var names = string.Join(", ", board.Steps.Select(s => s.Label.Split(' ')[0].ToLowerInvariant()).Distinct());
        var body = new StackPanel();
        var row = new DockPanel { Margin = new Thickness(14, 11, 14, 11) };
        var dot = StatusDot(counts.Problem + counts.NotEvaluable == 0 ? StepStatus.Healthy : StepStatus.NotEvaluable);
        dot.Margin = new Thickness(0, 1, 10, 0);
        dot.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(dot, Dock.Left);
        row.Children.Add(dot);
        row.Children.Add(Text(char.ToUpperInvariant(names[0]) + names[1..], 13, Theme.Text));
        body.Children.Add(row);
        body.Children.Add(Hairline(0));
        var see = new Button
        {
            Style = Theme.LinkButton, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 9, 14, 9),
            Content = Text("Ver o que foi lido de cada uma", 12, Theme.PrimaryText)
        };
        AutomationProperties.SetAutomationId(see, "btn-see-read");
        see.Click += (_, _) =>
        {
            _showRead = true;
            RenderLeft();
            Motion.Reveal(_left);
        };
        body.Children.Add(see);
        _left.Children.Add(Box(body));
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
                Text = ShortProblem(step) ?? SentenceOf(step), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0),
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

        // "Ver o que foi lido de cada uma" aberto: o comando equivalente e o valor lido, embaixo de cada verificação.
        if (!running && _showRead && step.Detail is { } detail)
        {
            var terminal = Terminal(step, detail).Root;
            terminal.Margin = new Thickness(0, 8, 0, 2);
            Grid.SetRow(terminal, 1);
            Grid.SetColumn(terminal, 0);
            Grid.SetColumnSpan(terminal, 3);
            line.Children.Add(terminal);
        }

        // O problema ganha o fundo laranja-claro de destaque (como a linha selecionada de uma lista do macOS, em tom de alerta).
        return new Border { Padding = new Thickness(14, 9, 8, 9), Background = problem ? ProblemRowBackground : Brushes.Transparent, Child = line };
    }

    private static readonly Brush ProblemRowBackground = Frozen(Color.FromArgb(0x14, 0xFF, 0x95, 0x00));

    /// <summary>"Ver o que foi lido de cada uma" está aberto.</summary>
    private bool _showRead;

    /// <summary>
    /// A frase curta da verificação com problema, quando a causa dela tem uma (ex.: "Argox conectada sem driver"); null = a
    /// frase da verificação mesmo. O texto completo continua no "Ver o que foi lido".
    /// </summary>
    private string? ShortProblem(StepRow step) =>
        step.Status == StepStatus.Problem
        && _board?.Causes.FirstOrDefault(c => c.IsBlocking && c.StepKey == step.Key) is { Code: CauseCodes.ImpressoraNaoInstalada } cause
        && DriverFor(cause.CandidateActionId) is { } driver
            ? $"{driver.Manufacturer} conectada sem driver"
            : null;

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

        // Tela 4: a impressora pronta, sozinha (o antes → depois e as verificações ficam ao lado).
        if (_pending is { Slot: QuestionSlot.Standalone } card && card.Content.Tag as string == PrinterCardContent)
        {
            Standalone(ref placed);
            return;
        }

        // Tela 5: "como saiu?", sozinha (o resumo do atendimento fica ao lado).
        if (_pending is { Slot: QuestionSlot.Closing } result && result.Content.Tag as string == TestResultContent)
        {
            _right.Children.Add(result.Content);
            return;
        }

        // Depois da resposta da tela 5: só o que a pessoa disse; a conclusão e a avaliação aparecem embaixo.
        if (_pending is null && _answered.TryGetValue(QuestionSlot.Closing, out var told) && board is { HasApplied: true })
        {
            var tile = Tile("", Theme.TileGreen, 40);
            tile.Margin = new Thickness(0, 2, 14, 0);
            tile.VerticalAlignment = VerticalAlignment.Top;
            var hero = new DockPanel { Margin = new Thickness(2, 0, 0, 18) };
            DockPanel.SetDock(tile, Dock.Left);
            hero.Children.Add(tile);
            var words = new StackPanel();
            words.Children.Add(Text("Atendimento concluído", 12, Theme.StatusOk, FontWeights.SemiBold));
            // O resultado em palavras da pessoa: só "certinha" é "imprimindo"; o resto diz que ainda não saiu certo.
            var printed = told.EndsWith("Saiu certinha", StringComparison.Ordinal);
            var who = ChosenPrinter is { } chosen && DriverCatalog.Default.Models.FirstOrDefault(m => chosen.StartsWith(m.DisplayName, StringComparison.OrdinalIgnoreCase)) is { } m
                ? m.Manufacturer : "impressora";
            var end = Text(printed ? $"Sua {who} está instalada e imprimindo" : "Ainda não saiu certo", 21, Theme.Text, FontWeights.SemiBold, new Thickness(0, 3, 0, 0));
            if (!printed)
            {
                tile = Tile("", Theme.TileOrange, 40);
                tile.Margin = new Thickness(0, 2, 14, 0);
                tile.VerticalAlignment = VerticalAlignment.Top;
                hero.Children.Clear();
                DockPanel.SetDock(tile, Dock.Left);
                hero.Children.Add(tile);
            }
            AutomationProperties.SetHeadingLevel(end, AutomationHeadingLevel.Level2);
            words.Children.Add(end);
            words.Children.Add(Text("O resultado e a avaliação estão logo abaixo.", 13, Theme.TextMuted, margin: new Thickness(0, 6, 0, 0)));
            hero.Children.Add(words);
            _right.Children.Add(hero);
            InstalledPrinterTile();
            return;
        }

        // Tela 3: enquanto o driver instala e a conferência roda, só o progresso.
        if (_working is { } working)
        {
            _right.Children.Add(ProgressCard(working));
            return;
        }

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
    }

    /// <summary>
    /// O modelo de cada impressora USB, à vista (não só no "Ver mais"): o modelo em destaque, de onde veio e, se houver, o
    /// cuidado a ter. "Não identificado" também aparece, com o motivo: calar sobre isso pareceria que está tudo certo.
    /// </summary>
    private void AddConnections(GuidedBoard? board)
    {
        if (board is null || board.Connections.Count == 0) return;

        _left.Children.Add(SectionLabel("Impressora"));
        var list = new StackPanel();
        for (var i = 0; i < board.Connections.Count; i++)
        {
            var card = board.Connections[i];
            // O nome da "fila" de uma impressora sem fila é inventado (só para a escolha): mostra a porta, nunca "fila ...".
            var hasQueue = board.Printers.Any(p => string.Equals(p.Name, card.PrinterName, StringComparison.OrdinalIgnoreCase));
            var where = hasQueue ? $"Fila \"{card.PrinterName}\"" + (card.Port is null ? "" : $" · porta {card.Port}") : card.Port is null ? null : $"Porta {card.Port}";

            var info = new StackPanel();
            info.Children.Add(Text(card.Headline, 13, Theme.Text, FontWeights.SemiBold));
            if (where is not null) info.Children.Add(Text(where, 11.5, Theme.TextMuted, margin: new Thickness(0, 2, 0, 0)));
            info.Children.Add(Text(card.Source, 11.5, Theme.TextMuted, margin: new Thickness(0, 3, 0, 0)));
            // Só o cuidado que importa (ex.: "Confira o driver"); o resto é detalhe de quem coletou.
            if (card.Tone == ConnectionTone.Warning)
            {
                var caution = Pill(card.Tag, Theme.Warning, Theme.WarningSoft);
                caution.Margin = new Thickness(0, 6, 0, 0);
                info.Children.Add(caution);
                if (card.Note is not null) info.Children.Add(Text(card.Note, 11.5, Theme.Warning, margin: new Thickness(0, 3, 0, 0)));
            }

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
        if (_pending.Content.Tag as string is BareContent or PrinterCardContent)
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
        // Instalação de driver (tela 2 do desenho): título curto e a frase de por que não imprime; os passos vêm na pergunta.
        var driver = _pending is { Slot: QuestionSlot.Cause } asking ? asking.Driver : null;
        var port = ActivePort();
        var title = Text(driver is null ? cause.Title : $"Falta o driver da sua {driver.DisplayName}", 21, Theme.Text, FontWeights.SemiBold, new Thickness(0, 3, 0, 0));
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        body.Children.Add(title);
        if (driver is not null)
            body.Children.Add(Text(
                $"Ela está conectada{(port is null ? "" : $" na porta {port}")}, mas o Windows não tem o driver dela. Sem driver, não existe impressora para os programas mandarem a impressão.",
                13, Theme.Text, margin: new Thickness(0, 6, 0, 0)));
        // A pergunta já repete a explicação ("... está pausada. Posso liberar?"): com ela na tela, a explicação sozinha seria texto dobrado.
        else if (!(_pending is { Slot: QuestionSlot.Cause }))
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

        // Direto sobre o fundo da janela (como no desenho): só as listas são caixas brancas, e é isso que dá a profundidade.
        var row = new DockPanel { Margin = new Thickness(2, 0, 0, 18) };
        DockPanel.SetDock(tile, Dock.Left);
        row.Children.Add(tile);
        row.Children.Add(body);
        return row;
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
                // Palavras curtas (como no desenho); o texto técnico do antes e do depois fica em "Detalhes técnicos".
                var (before, after) = BeforeAfterWords(record.ActionId);
                var change = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
                change.Children.Add(Pill($"Antes: {before}", Theme.Warning, Theme.WarningSoft));
                change.Children.Add(new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 10, Foreground = Theme.TextSubtle, Margin = new Thickness(2, 4, 8, 0) });
                change.Children.Add(Pill($"Depois: {after}", Theme.StatusOk, Theme.StatusOkSoft));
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

    /// <summary>
    /// A caixa das listas agrupadas: branca sobre o cinza da janela, cantos de 12 px, traço fino e uma sombra bem leve embaixo
    /// (a profundidade do desenho). Só a lista é caixa; título e explicação ficam direto sobre o fundo.
    /// </summary>
    private static Border Box(UIElement child, Thickness? padding = null) => new()
    {
        Background = Theme.Surface, BorderBrush = BoxBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
        Padding = padding ?? new Thickness(0), Margin = new Thickness(0, 0, 0, 14), Child = child, ClipToBounds = false,
        Effect = BoxShadow
    };

    private static readonly Brush BoxBorder = Frozen(Color.FromArgb(0x14, 0, 0, 0));
    private static readonly System.Windows.Media.Effects.DropShadowEffect BoxShadow = FrozenShadow();

    private static System.Windows.Media.Effects.DropShadowEffect FrozenShadow()
    {
        // Profundidade sem exagero: uma sombra larga e baixa, como as caixas do macOS sobre o fundo da janela.
        var shadow = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = 0.10 };
        shadow.Freeze();
        return shadow;
    }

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

    /// <summary>Pergunta com botões dentro do cartão do <paramref name="slot"/>. O botão principal já nasce com o foco.</summary>
    /// <param name="actionId">A correção que a pergunta confirma (null = outra pergunta). A instalação de driver ganha o
    /// "O que eu vou fazer" da tela 2 do desenho, e o "sim" dela abre a tela de progresso.</param>
    public Task<T> AskAsync<T>(QuestionSlot slot, string text, IReadOnlyList<ChatButton<T>> options, CancellationToken cancellationToken, string? actionId = null)
    {
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var content = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var driver = DriverFor(actionId);
        if (driver is null) content.Children.Add(Text(text, 13, Theme.TextMuted));
        else content.Children.Add(WhatIWillDo(driver, text));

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
                // "Sim" na instalação do driver: a tela vira o progresso (tela 3) até a conferência terminar.
                if (option.Primary && driver is not null) StartWorking(driver);
                Finish(slot, content, $"Você respondeu: {option.Label}");
                answer.TrySetResult(option.Value);
            };
            row.Children.Add(button);
        }
        if (driver is null) content.Children.Add(row);
        else
        {
            // Tela 2: "Nada será apagado · Cerca de 30 segundos" à esquerda, os botões à direita.
            var footer = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
            var hints = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            hints.Children.Add(Hint("", Theme.TileGreen, "Nada será apagado"));
            hints.Children.Add(Hint("", Theme.TextMuted, "Cerca de 30 segundos"));
            DockPanel.SetDock(hints, Dock.Left);
            footer.Children.Add(hints);
            row.Margin = new Thickness(0);
            footer.Children.Add(row);
            content.Children.Add(footer);
        }

        Begin(slot, content, () => primary is { IsEnabled: true } ? primary : row.Children.OfType<Button>().FirstOrDefault(b => b.IsEnabled), driver);
        cancellationToken.Register(() =>
        {
            OnUi(() => Withdraw(content));
            answer.TrySetCanceled(cancellationToken);
        });
        return answer.Task;
    }

    // ---------- tela 3: corrigindo (o progresso da instalação do driver, com a saída real) ----------

    /// <summary>A instalação em andamento: o que o executor já contou (<see cref="ElevatedActivity"/>) e quando começou.</summary>
    private sealed class Working(DriverModel driver)
    {
        public DriverModel Driver { get; } = driver;
        public List<ActivityLine> Lines { get; } = [];
        public ActivityStage Stage { get; set; } = ActivityStage.Package;
        public DateTime StageStarted { get; set; } = DateTime.UtcNow;
        public bool DetailsOpen { get; set; }
        /// <summary>A mesma barra o tempo todo: recriar a cada segundo reiniciaria a animação.</summary>
        public FrameworkElement Bar { get; } = IndeterminateBar();
        /// <summary>Quanto do pacote já foi extraído (bytes medidos); null = não houve extração.</summary>
        public double? PackageFraction { get; set; }
        /// <summary>A barra com porcentagem (quando o executor conta o andamento); a mesma o tempo todo, para animar de onde estava.</summary>
        public PercentBar Meter { get; } = new();
    }

    /// <summary>Barra que preenche até a porcentagem, deslizando de onde estava (nunca recomeça do zero ao redesenhar).</summary>
    private sealed class PercentBar
    {
        private readonly ScaleTransform _scale = new(0, 1);
        private double _shown;

        public FrameworkElement Root { get; }

        public PercentBar()
        {
            var fill = new Border { Background = Theme.Primary, CornerRadius = new CornerRadius(3), RenderTransform = _scale, RenderTransformOrigin = new Point(0, 0.5) };
            var track = new Grid { Height = 6, Background = Theme.SurfaceAlt };
            track.Children.Add(fill);
            Root = new Border { CornerRadius = new CornerRadius(3), ClipToBounds = true, Margin = new Thickness(0, 14, 0, 0), Child = track };
        }

        public void Show(int percent)
        {
            var target = Math.Clamp(percent / 100.0, 0, 1);
            if (Math.Abs(target - _shown) < 0.001) return;
            var slide = new System.Windows.Media.Animation.DoubleAnimation(_shown, target, TimeSpan.FromMilliseconds(450))
            {
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
            };
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, slide);
            _shown = target;
        }
    }

    private Working? _working;
    private readonly DispatcherTimer _workingClock = new() { Interval = TimeSpan.FromSeconds(1) };

    private void StartWorking(DriverModel driver)
    {
        StopWorking();
        _working = new Working(driver);
        ElevatedActivity.Reported += OnActivity;
        _workingClock.Tick -= OnWorkingClock;
        _workingClock.Tick += OnWorkingClock;
        _workingClock.Start();
    }

    private void StopWorking()
    {
        if (_working is null) return;
        ElevatedActivity.Reported -= OnActivity;
        _workingClock.Stop();
        _working = null;
    }

    private void OnWorkingClock(object? sender, EventArgs e) => RenderRight();

    /// <summary>Uma linha nova do executor (pode chegar de outra thread): guarda e redesenha.</summary>
    private void OnActivity(ActivityLine line) => OnUi(() =>
    {
        if (_working is not { } w) return;
        if (line.Fraction is { } fraction && line.Stage == ActivityStage.Package) w.PackageFraction = fraction;
        if (line.Text.Length > 0) w.Lines.Add(line);
        if (line.Stage > w.Stage)
        {
            w.Stage = line.Stage;
            w.StageStarted = DateTime.UtcNow;
        }
        RenderRight();
    });

    /// <summary>A conferência depois da correção terminou (ou a correção falhou): o progresso dá lugar ao resultado.</summary>
    private void FinishWorkingIfDone(GuidedBoard board)
    {
        if (_working is not { } w) return;
        var failed = board.Actions.Any(a => a.ActionId == w.Driver.Package!.ActionId && a.Status != ActionStatus.Resolved);
        if (failed || (board.HasApplied && board.IsRecheck && !board.IsVerifying && board.HasRanking)) StopWorking();
    }

    private FrameworkElement ProgressCard(Working w)
    {
        var board = _board;
        var applied = board?.HasApplied == true;
        var heard = w.Lines.Count > 0;   // o executor deste processo contou o andamento (no Host.Elevated separado, não conta)
        var port = ActivePort() ?? board?.Connections.FirstOrDefault()?.Port;
        var elapsed = (int)(DateTime.UtcNow - w.StageStarted).TotalSeconds;

        // Cada passo: -1 feito, 0 agora, 1 ainda não.
        int State(ActivityStage from, ActivityStage until) =>
            applied || w.Stage > until ? -1 : (heard ? (w.Stage >= from ? 0 : 1) : 0);
        var checking = applied ? (board!.IsVerifying ? 0 : -1) : 1;

        var top = new StackPanel { Margin = new Thickness(18, 18, 18, 16) };
        var head = new DockPanel();
        var tile = Tile("", Theme.TileIndigo, 36);
        tile.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(tile, Dock.Left);
        head.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = Text($"Instalando o driver da {w.Driver.Manufacturer}", 15, Theme.Text, FontWeights.SemiBold);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        titles.Children.Add(title);
        titles.Children.Add(Text("Pode deixar comigo. Não feche esta janela.", 12, Theme.TextMuted, margin: new Thickness(0, 2, 0, 0)));
        // Com o andamento contado: a porcentagem medida (ver InstallProgress). Sem ele: a barra sem número.
        ProgressPoint? point = heard
            ? InstallProgress.Of(w.Stage, w.PackageFraction, applied, board is null ? 0 : board.Counts.Healthy + board.Counts.Problem + board.Counts.NotEvaluable,
                board?.ExpectedSteps ?? 0, applied && board is { IsVerifying: false, HasRanking: true })
            : null;
        if (point is { } p)
        {
            var percent = Text($"{p.Percent}%", 22, Theme.Text, FontWeights.SemiBold);
            percent.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(percent, $"{p.Percent} por cento");
            DockPanel.SetDock(percent, Dock.Right);
            head.Children.Insert(1, percent);
        }
        head.Children.Add(titles);
        top.Children.Add(head);
        if (point is { } shown)
        {
            Detach(w.Meter.Root);
            top.Children.Add(w.Meter.Root);
            w.Meter.Show(shown.Percent);
            if (shown.Holding)
                top.Children.Add(Text("O Windows está instalando o driver; ele não informa quanto falta, então a porcentagem espera ele terminar.",
                    11.5, Theme.TextMuted, margin: new Thickness(0, 8, 0, 0)));
        }
        else
        {
            Detach(w.Bar);
            top.Children.Add(w.Bar);
        }

        var list = new StackPanel();
        var package = w.Driver.Package!;
        (string Done, string Doing, int State, string? Right)[] steps =
        [
            ("Assinatura do driver conferida",
                heard && w.Stage == ActivityStage.Package ? "Preparando o pacote do driver" : "Conferindo a assinatura do driver",
                State(ActivityStage.Package, ActivityStage.Signature), $"{package.Provider} · {package.Version}"),
            ("Driver instalado no Windows", "Instalando o driver no Windows", State(ActivityStage.Install, ActivityStage.Install), null),
            (port is null ? "Impressora pronta" : $"Impressora pronta na {port}", port is null ? "Deixando a impressora pronta" : $"Deixando a impressora pronta na {port}", State(ActivityStage.Queue, ActivityStage.Done), null),
            ("7 pontos conferidos de novo", "Conferindo de novo os 7 pontos", checking, null)
        ];
        foreach (var step in steps)
        {
            list.Children.Add(Hairline(step == steps[0] ? 0 : 47));
            var row = new DockPanel { Margin = new Thickness(18, 10, 18, 10) };
            var mark = step.State switch
            {
                < 0 => StatusDot(StepStatus.Healthy),
                0 => StatusDot(StepStatus.Running),
                _ => new Border { Width = 17, Height = 17, CornerRadius = new CornerRadius(8.5), BorderBrush = Theme.Border, BorderThickness = new Thickness(1.5) }
            };
            if (step.State == 0) Motion.Pulse(mark);
            mark.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(mark, Dock.Left);
            row.Children.Add(mark);
            var right = step.State == 0 && heard ? $"{elapsed} s" : step.Right;
            if (step.State == 0 && step.Doing.StartsWith("Conferindo de novo") && board is { ExpectedSteps: > 0 } b)
                right = $"{b.Counts.Healthy + b.Counts.Problem + b.Counts.NotEvaluable} de {b.ExpectedSteps}";
            if (right is not null)
            {
                var hint = Text(right, 12, Theme.TextMuted);
                hint.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(hint, Dock.Right);
                row.Children.Add(hint);
            }
            var label = Text(step.State < 0 ? step.Done : step.Doing, 13, step.State > 0 ? Theme.TextMuted : Theme.Text,
                step.State == 0 ? FontWeights.SemiBold : FontWeights.Normal);
            label.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(label);
            list.Children.Add(row);
        }

        // A saída real, como o Windows respondeu (fechada; é para o técnico).
        list.Children.Add(Hairline(0));
        var arrow = new TextBlock { Text = w.DetailsOpen ? "" : "", FontFamily = Theme.Icons, FontSize = 9, Foreground = Theme.TextSubtle, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(arrow);
        header.Children.Add(Text(heard ? $"Detalhes técnicos · {w.Lines.Count} linha{(w.Lines.Count == 1 ? "" : "s")}" : "Detalhes técnicos", 12, Theme.TextMuted));
        var toggle = new Button { Style = Theme.LinkButton, Content = header, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(18, 8, 18, 8) };
        AutomationProperties.SetName(toggle, "Detalhes técnicos");
        toggle.Click += (_, _) =>
        {
            w.DetailsOpen = !w.DetailsOpen;
            RenderRight();
        };
        list.Children.Add(toggle);
        if (w.DetailsOpen)
        {
            var terminal = new TerminalBlock();
            if (!heard) terminal.Line("(o executor desta instalação não envia o andamento ao vivo; o resultado aparece quando ele terminar)");
            foreach (var line in w.Lines.TakeLast(40)) terminal.Line(line.Text);
            terminal.Root.Margin = new Thickness(18, 0, 18, 14);
            list.Children.Add(terminal.Root);
        }

        var body = new StackPanel();
        body.Children.Add(top);
        body.Children.Add(list);
        var panel = new StackPanel();
        panel.Children.Add(Box(body));
        var note = new DockPanel { Margin = new Thickness(4, 0, 4, 0) };
        var info = new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 12, Foreground = Theme.TextMuted, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(info, Dock.Left);
        note.Children.Add(info);
        note.Children.Add(Text("O Windows pode mostrar por instantes \"Dispositivo de impressora genérico\" enquanto instala. É normal.", 12, Theme.TextMuted));
        panel.Children.Add(note);
        return panel;
    }

    /// <summary>Barra de progresso sem porcentagem (o pnputil não informa quanto falta): um trecho azul que corre da esquerda para a direita.</summary>
    private static FrameworkElement IndeterminateBar()
    {
        var run = new TranslateTransform();
        var segment = new Border { Width = 120, CornerRadius = new CornerRadius(3), Background = Theme.Primary, HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = run };
        var track = new Grid { Height = 6, Margin = new Thickness(0, 14, 0, 0), ClipToBounds = true, Background = Theme.SurfaceAlt };
        track.Children.Add(segment);
        track.Clip = null;
        var shape = new Border { CornerRadius = new CornerRadius(3), ClipToBounds = true, Child = track };
        track.Loaded += (_, _) =>
        {
            var animation = new System.Windows.Media.Animation.DoubleAnimation(-120, Math.Max(240, track.ActualWidth), TimeSpan.FromSeconds(1.4))
            {
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
                EasingFunction = new System.Windows.Media.Animation.SineEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut }
            };
            run.BeginAnimation(TranslateTransform.XProperty, animation);
        };
        AutomationProperties.SetName(shape, "Em andamento");
        return shape;
    }

    // ---------- tela 5: como saiu o teste ----------

    /// <summary>A pergunta "como saiu?" da tela 5: sozinha na coluna, com o resumo do atendimento ao lado.</summary>
    private const string TestResultContent = "test-result";

    /// <summary>A impressora do atendimento é de etiqueta (os modelos com pacote no catálogo são).</summary>
    private bool IsLabelPrinter() =>
        _board?.Connections.Any(c => DriverCatalog.Default.Models.Any(m => m.Package is not null
            && c.Headline.StartsWith(m.DisplayName, StringComparison.OrdinalIgnoreCase))) == true;

    /// <summary>
    /// "Como saiu a etiqueta?" (tela 5 do desenho): três respostas que ajudam o suporte a achar a causa (certinha · em branco ou
    /// errada · nada), em vez de sim/não. As duas de "não saiu" ficam como não resolvido, cada uma com a sua frase no relatório.
    /// </summary>
    public Task<ResolutionAnswer> AskTestResultAsync(CancellationToken cancellationToken)
    {
        var answer = new TaskCompletionSource<ResolutionAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        var noun = IsLabelPrinter() ? "etiqueta" : "página";
        var who = _board?.Connections.FirstOrDefault() is { } usb && DriverCatalog.Default.Models.FirstOrDefault(m => usb.Headline.StartsWith(m.DisplayName, StringComparison.OrdinalIgnoreCase)) is { } m
            ? m.Manufacturer : ChosenPrinter ?? "impressora";

        var content = new StackPanel { Tag = TestResultContent, Margin = new Thickness(2, 0, 0, 0) };
        content.Children.Add(Text($"Mandei a {noun} de teste para a {who} às {DateTime.Now:HH:mm}.", 12, Theme.TextMuted));
        var heading = Text($"Como saiu a {noun}?", 21, Theme.Text, FontWeights.SemiBold, new Thickness(0, 3, 0, 16));
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        content.Children.Add(heading);

        (string Title, string Detail, string Glyph, Brush Color, ResolutionAnswer Value)[] choices =
        [
            ("Saiu certinha", "Dá para ler o texto do teste.", "", Theme.TileGreen, ResolutionAnswer.Worked),
            ("Saiu em branco ou errada", "Avançou papel, mas sem texto, cortada ou torta.", "", Theme.TileOrange, ResolutionAnswer.PrintedBlankOrWrong),
            ("Não saiu nada", "Nem papel avançou, ou as luzes começaram a piscar.", "", Theme.TileRed, ResolutionAnswer.NothingPrinted)
        ];
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Rows = 1 };
        var tiles = new List<Button>();
        foreach (var choice in choices)
        {
            var inside = new StackPanel();
            var tile = Tile(choice.Glyph, choice.Color, 30);
            tile.HorizontalAlignment = HorizontalAlignment.Left;
            inside.Children.Add(tile);
            inside.Children.Add(Text(choice.Title, 13, Theme.Text, FontWeights.SemiBold, new Thickness(0, 10, 0, 0)));
            inside.Children.Add(Text(choice.Detail, 12, Theme.TextMuted, margin: new Thickness(0, 4, 0, 0)));
            var button = new Button { Style = Theme.TileButton, Content = inside, Margin = new Thickness(0, 0, 10, 0) };
            AutomationProperties.SetName(button, $"{choice.Title}: {choice.Detail}");
            button.Click += (_, _) =>
            {
                foreach (var t in tiles) t.IsEnabled = false;
                Finish(QuestionSlot.Closing, content, $"Você respondeu: {choice.Title}");
                answer.TrySetResult(choice.Value);
            };
            tiles.Add(button);
            grid.Children.Add(button);
        }
        tiles[^1].Margin = new Thickness(0);
        content.Children.Add(grid);

        // Sem prometer o que ainda não existe (a leitura das luzes é um passo futuro): só o que ajuda o suporte.
        var note = new Border
        {
            Background = Frozen(Color.FromArgb(0x0F, 0x00, 0x7A, 0xFF)), BorderBrush = Frozen(Color.FromArgb(0x24, 0x00, 0x7A, 0xFF)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 11, 14, 11), Margin = new Thickness(0, 14, 0, 0),
            Child = Text($"Se não saiu, repare nas luzes da {who}: se estão acesas paradas ou piscando. Isso ajuda o suporte a achar a causa.", 12.5, Theme.Text)
        };
        content.Children.Add(note);

        Begin(QuestionSlot.Closing, content, () => tiles[0]);
        cancellationToken.Register(() =>
        {
            OnUi(() => Withdraw(content));
            answer.TrySetCanceled(cancellationToken);
        });
        return answer.Task;
    }

    /// <summary>Os atalhos da impressora escolhida (fila, propriedades...), os mesmos do header; a janela fornece.</summary>
    public Func<IReadOnlyList<HoverMenuRow>>? PrinterTools { get; set; }

    /// <summary>
    /// No fim do atendimento: a impressora como aparece no painel de impressoras do Windows (ícone grande, nome, "Pronta · porta",
    /// "Padrão"), para a pessoa ver que ela está instalada. Clicar ou passar o mouse abre os mesmos atalhos da impressora do header.
    /// </summary>
    private void InstalledPrinterTile()
    {
        if (_board is not { } board || ChosenPrinter is not { } name) return;
        var row = board.Printers.FirstOrDefault(p => p.Name == name);
        var port = board.Connections.FirstOrDefault(c => c.PrinterName == name)?.Port ?? ActivePort();

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(Text(name, 15, Theme.Text, FontWeights.SemiBold));
        var state = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        state.Children.Add(StatusDot(StepStatus.Healthy));
        state.Children[^1].SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
        state.Children.Add(Text(port is null ? "Pronta" : $"Pronta · Porta {port}", 12.5, Theme.TextMuted));
        if (row?.IsDefault == true)
        {
            var standard = Pill("Padrão", Theme.PrimaryText, Theme.PrimarySoft);
            standard.Margin = new Thickness(8, 0, 0, 0);
            state.Children.Add(standard);
        }
        info.Children.Add(state);

        var icon = new Border
        {
            Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0),
            Background = new LinearGradientBrush(Color.FromRgb(0x5A, 0xC8, 0xFA), Color.FromRgb(0x00, 0x7A, 0xFF), 60),
            Child = new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 28, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        var more = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        more.Children.Add(Text("Opções", 12.5, Theme.PrimaryText));
        more.Children.Add(new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 9, Foreground = Theme.PrimaryText, Margin = new Thickness(5, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center });

        var line = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        line.Children.Add(icon);
        DockPanel.SetDock(more, Dock.Right);
        line.Children.Add(more);
        line.Children.Add(info);

        var tile = new Button { Style = Theme.TileButton, Content = line, Padding = new Thickness(16, 14, 16, 14) };
        AutomationProperties.SetName(tile, $"{name}: pronta. Abre as opções da impressora.");
        AutomationProperties.SetAutomationId(tile, "installed-printer");

        var host = new StackPanel();
        host.Children.Add(SectionLabel("Impressora instalada"));
        host.Children.Add(tile);
        if (PrinterTools is { } tools) _ = new HoverMenu(host, tile, tools);
        _right.Children.Add(host);
    }

    /// <summary>"Resumo do atendimento" e "Relatório" (tela 5): o que foi feito e conferido, e onde o relatório fica.</summary>
    private void AttendanceSummary(GuidedBoard? board)
    {
        _left.Children.Add(SectionLabel("Resumo do atendimento"));
        var list = new StackPanel();
        var items = new List<(bool Done, string Text)>();
        foreach (var record in board?.Actions ?? [])
        {
            // A página de teste nunca é "resolvida" pelo computador (só a pessoa vê o papel): conta se o Windows aceitou.
            if (record.ActionId == PrinterActionIds.PrintTestPage)
            {
                if (record.Status is not (ActionStatus.ExecutionFailed or ActionStatus.ElevationDenied or ActionStatus.PreconditionFailed))
                    items.Add((true, "O Windows aceitou e imprimiu o teste"));
                continue;
            }
            if (record.Status != ActionStatus.Resolved) continue;
            if (DriverFor(record.ActionId) is { } driver)
            {
                items.Add((true, $"Driver da {driver.Manufacturer} instalado e conferido"));
                if (ActivePort() is { } port) items.Add((true, $"Impressora pronta na {port}"));
            }
            else items.Add((true, record.DisplayName));
        }
        items.Add((false, "Falta você confirmar o papel"));
        for (var i = 0; i < items.Count; i++)
        {
            if (i > 0) list.Children.Add(Hairline(40));
            var row = new DockPanel { Margin = new Thickness(14, 9, 14, 9) };
            FrameworkElement mark = items[i].Done
                ? StatusDot(StepStatus.Healthy)
                : new Border { Width = 17, Height = 17, CornerRadius = new CornerRadius(8.5), BorderBrush = Theme.TextSubtle, BorderThickness = new Thickness(1.5) };
            mark.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(mark, Dock.Left);
            row.Children.Add(mark);
            row.Children.Add(Text(items[i].Text, 13, items[i].Done ? Theme.Text : Theme.TextMuted));
            list.Children.Add(row);
        }
        _left.Children.Add(Box(list));

        _left.Children.Add(SectionLabel("Relatório"));
        var report = new StackPanel { Margin = new Thickness(14, 11, 14, 12) };
        if (Composition.AppComposition.Local is { } local)
        {
            report.Children.Add(Text("Fica guardado neste computador ao concluir.", 12.5, Theme.Text));
            report.Children.Add(new Border
            {
                Background = Theme.SurfaceAlt, CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 6, 0, 0),
                Child = new TextBlock { Text = local.Folder, FontFamily = Theme.Mono, FontSize = 11, Foreground = Theme.TextMuted, TextWrapping = TextWrapping.Wrap }
            });
        }
        else
            report.Children.Add(Text(Composition.AppComposition.Outbox is null
                ? "Na demonstração nada é guardado." : "Vai para o suporte ao concluir.", 12.5, Theme.Text));
        _left.Children.Add(Box(report));
    }

    /// <summary>O modelo do catálogo que a correção instala; null = a correção não é instalação de driver.</summary>
    private static DriverModel? DriverFor(string? actionId) =>
        actionId is null ? null : DriverCatalog.Default.FindByAction(actionId) is { Package: not null } model ? model : null;

    /// <summary>A porta do equipamento da causa ativa (o que o USB mostrou); null = não se sabe.</summary>
    private string? ActivePort()
    {
        if (_board is not { } board) return null;
        var cause = board.ActiveCause ?? board.Causes.FirstOrDefault(c => c.IsBlocking);
        // O cartão do USB pode ter outro nome que a causa (a impressora sem fila tem nome inventado): com um só, é ele.
        return board.Connections.FirstOrDefault(c => c.PrinterName == cause?.PrinterName)?.Port
            ?? (board.Connections.Count(c => c.Port is not null) == 1 ? board.Connections.First(c => c.Port is not null).Port : null);
    }

    /// <summary>"O que eu vou fazer" (tela 2): os três passos da instalação; o texto inteiro da confirmação fica em "Detalhes técnicos".</summary>
    private FrameworkElement WhatIWillDo(DriverModel driver, string fullText)
    {
        var package = driver.Package!;
        var port = ActivePort();
        var list = new StackPanel();
        (string Glyph, Brush Color, string Text, string? Hint)[] steps =
        [
            ("", Theme.TileBlue, "Conferir a assinatura do driver oficial", $"{package.Provider} · {package.Version}"),
            ("", Theme.TileIndigo, "Instalar o driver no Windows", null),
            ("", Theme.TileGreen, port is null ? "Deixar a impressora pronta e conferir de novo" : $"Deixar a impressora pronta na {port} e conferir de novo", null)
        ];
        foreach (var step in steps)
        {
            var line = new DockPanel { Margin = new Thickness(14, 10, 14, 10) };
            var tile = Tile(step.Glyph, step.Color, 22);
            tile.Margin = new Thickness(0, 0, 11, 0);
            DockPanel.SetDock(tile, Dock.Left);
            line.Children.Add(tile);
            if (step.Hint is { } hint)
            {
                var right = Text(hint, 12, Theme.TextMuted);
                right.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(right, Dock.Right);
                line.Children.Add(right);
            }
            var label = Text(step.Text, 13, Theme.Text);
            label.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(label);
            list.Children.Add(line);
            list.Children.Add(Hairline(47));
        }

        // "Detalhes técnicos": o texto inteiro da confirmação (o que vai ser feito, com todas as letras), fechado.
        var details = new TextBlock { Text = fullText, FontSize = 12, Foreground = Theme.TextMuted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 14, 10), Visibility = Visibility.Collapsed };
        var arrow = new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 9, Foreground = Theme.TextSubtle, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(arrow);
        header.Children.Add(Text("Detalhes técnicos", 12, Theme.TextMuted));
        var toggle = new Button { Style = Theme.LinkButton, Content = header, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 8, 14, 8) };
        AutomationProperties.SetName(toggle, "Detalhes técnicos");
        toggle.Click += (_, _) =>
        {
            var open = details.Visibility != Visibility.Visible;
            details.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (open) Motion.Reveal(details);
            arrow.Text = open ? "" : "";
        };
        list.Children.Add(toggle);
        list.Children.Add(details);

        var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        panel.Children.Add(SectionLabel("O que eu vou fazer"));
        var box = Box(list);
        box.Margin = new Thickness(0);
        panel.Children.Add(box);
        return panel;
    }

    private static StackPanel Hint(string glyph, Brush color, string text)
    {
        var hint = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0) };
        hint.Children.Add(new TextBlock { Text = glyph, FontFamily = Theme.Icons, FontSize = 11, Foreground = color, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
        hint.Children.Add(Text(text, 12, Theme.TextMuted));
        return hint;
    }

    /// <summary>
    /// "Qual impressora?" (tela 1 do desenho): uma linha por impressora com bolinha de seleção, ícone, nome e etiquetas; as
    /// virtuais separadas embaixo; "Cancelar" e "Verificar a …" à direita. Uma impressora por vez, e nenhuma vem marcada.
    /// O texto completo de cada opção continua sendo o que vai para o relatório.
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
        // Nada vem marcado (decisão do autor): a pessoa escolhe; até lá, "Continuar" fica apagado.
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

        // Sem foco inicial numa linha: o contorno azul do foco pareceria uma escolha já feita (nada vem selecionado).
        Begin(QuestionSlot.Standalone, content, () => null);
        cancellationToken.Register(() =>
        {
            OnUi(() => Withdraw(content));
            answer.TrySetCanceled(cancellationToken);
        });
        return answer.Task;
    }

    /// <summary>Marca o conteúdo de pergunta que já traz as próprias caixas (não ganha a caixa em volta).</summary>
    private const string BareContent = "bare";

    /// <summary>O cartão da impressora pronta (tela 4): sozinho na coluna, sem as outras caixas.</summary>
    private const string PrinterCardContent = "printer-card";

    /// <summary>
    /// Tela 4 do desenho ("Sua Argox está pronta no Windows"): o resultado em destaque, a lista Nome (editável) · Porta · Driver ·
    /// Usar como padrão (chave), e embaixo "Pular o teste" e "Imprimir etiqueta de teste". Se renomear pede administrador, o aviso
    /// está na lista ANTES de salvar; "Salvar alterações" só aparece quando algo mudou. Quem valida e aplica é o fluxo.
    /// </summary>
    public Task<PrinterCardReply> AskPrinterCardAsync(InstalledPrinterCard card, CancellationToken cancellationToken)
    {
        var answer = new TaskCompletionSource<PrinterCardReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        var driverModel = DriverCatalog.Default.Models.FirstOrDefault(m => m.Package is not null && card.Model is { } model
            && model.StartsWith(m.DisplayName, StringComparison.OrdinalIgnoreCase));
        var justInstalled = _board?.Actions.Any(a => a.Status == ActionStatus.Resolved && DriverFor(a.ActionId) is not null) == true;
        var label = driverModel is not null;   // os modelos com pacote no catálogo são de etiqueta
        var who = driverModel?.Manufacturer ?? card.Name;

        // Cabeçalho: o resultado.
        var head = new DockPanel();
        var tile = Tile("", Theme.TileGreen, 40);
        tile.Margin = new Thickness(0, 2, 14, 0);
        tile.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(tile, Dock.Left);
        head.Children.Add(tile);
        var titles = new StackPanel();
        titles.Children.Add(Text(justInstalled ? "Driver instalado e conferido" : GuidedSpeech.PrinterInWindows, 12, Theme.StatusOk, FontWeights.SemiBold));
        var heading = Text($"Sua {who} está pronta no Windows", 21, Theme.Text, FontWeights.SemiBold, new Thickness(0, 3, 0, 0));
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        titles.Children.Add(heading);
        titles.Children.Add(Text($"Agora vamos imprimir {(label ? "uma etiqueta" : "uma página")} de teste para ter certeza de que sai no papel.",
            13, Theme.Text, margin: new Thickness(0, 6, 0, 0)));
        if (card.Message is { } message)
        {
            var note = Text(message, 12.5, card.MessageIsError ? Theme.StatusProblem : Theme.StatusOk, FontWeights.SemiBold, new Thickness(0, 6, 0, 0));
            AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Assertive);
            titles.Children.Add(note);
        }
        head.Children.Add(titles);

        // A lista da impressora (como os Ajustes do macOS: rótulo à esquerda, valor à direita).
        var name = new TextBox
        {
            Style = Theme.CommentBox, Text = card.Name, MaxLength = PrinterNameRules.MaxLength, FontSize = 13, MinHeight = 0, AcceptsReturn = false,
            Padding = new Thickness(6, 3, 6, 3), MaxWidth = 320, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(name, GuidedSpeech.PrinterName);
        AutomationProperties.SetAutomationId(name, "printer-card-name");
        var makeDefault = new CheckBox { Style = Theme.SwitchCheckBox, IsChecked = card.IsDefault, IsEnabled = !card.IsDefault, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(makeDefault, GuidedSpeech.MakeDefault);
        AutomationProperties.SetAutomationId(makeDefault, "printer-card-default");

        FrameworkElement Row(string title, FrameworkElement value, string? below = null, Brush? belowColor = null)
        {
            var row = new DockPanel { Margin = new Thickness(14, 9, 14, 9) };
            var key = Text(title, 13, Theme.Text);
            key.Width = 130;
            key.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(key, Dock.Left);
            row.Children.Add(key);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            row.Children.Add(value);
            if (below is null) return row;
            var stack = new StackPanel();
            stack.Children.Add(row);
            stack.Children.Add(Text(below, 11.5, belowColor ?? Theme.TextMuted, margin: new Thickness(14, -4, 14, 9)));
            return stack;
        }
        TextBlock Value(string text) => Text(text, 13, Theme.TextMuted);

        var driverValue = new StackPanel { Orientation = Orientation.Horizontal };
        driverValue.Children.Add(Value(card.Driver));
        if (justInstalled)
        {
            var signed = Pill("assinado", Theme.StatusOk, Theme.StatusOkSoft);
            signed.Margin = new Thickness(8, 0, 0, 0);
            signed.VerticalAlignment = VerticalAlignment.Center;
            driverValue.Children.Add(signed);
        }

        var defaultHints = new StackPanel();
        defaultHints.Children.Add(Text(GuidedSpeech.MakeDefault, 13, Theme.Text));
        if (card.IsDefault) defaultHints.Children.Add(Text(GuidedSpeech.AlreadyDefault, 11.5, Theme.TextMuted, margin: new Thickness(0, 1, 0, 0)));
        if (card.WindowsManagesDefault) defaultHints.Children.Add(Text(GuidedSpeech.WindowsManagesDefault, 11.5, Theme.TextMuted, margin: new Thickness(0, 1, 0, 0)));
        var defaultRow = new DockPanel { Margin = new Thickness(14, 9, 14, 9) };
        DockPanel.SetDock(makeDefault, Dock.Right);
        defaultRow.Children.Add(makeDefault);
        defaultRow.Children.Add(defaultHints);

        // "Detalhes técnicos": o modelo e o que foi feito (o comando equivalente e o antes → depois), fechado.
        var details = new StackPanel { Margin = new Thickness(14, 0, 14, 10), Visibility = Visibility.Collapsed };
        foreach (var (key, value) in new[] { ("Modelo", card.Model ?? "não identificado"), ("Porta", card.Port), ("Driver", card.Driver) })
        {
            var line = Text($"{key}: {value}", 12, Theme.TextMuted, margin: new Thickness(0, 1, 0, 1));
            AutomationProperties.SetName(line, $"{key}: {value}");
            details.Children.Add(line);
        }
        if (_board is { Actions.Count: > 0 } board)
        {
            var terminal = new TerminalBlock();
            foreach (var record in board.Actions)
            {
                if (EquivalentCommands.For(record.ActionId, record.PrinterName) is { } command) terminal.Command(command);
                terminal.Line(record.VerificationDetail ?? record.Summary);
            }
            terminal.Root.Margin = new Thickness(0, 6, 0, 0);
            details.Children.Add(terminal.Root);
        }
        var arrow = new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 9, Foreground = Theme.TextSubtle, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var toggleHead = new StackPanel { Orientation = Orientation.Horizontal };
        toggleHead.Children.Add(arrow);
        toggleHead.Children.Add(Text("Detalhes técnicos", 12, Theme.TextMuted));
        var toggle = new Button { Style = Theme.LinkButton, Content = toggleHead, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 8, 14, 8) };
        AutomationProperties.SetName(toggle, "Detalhes técnicos");
        toggle.Click += (_, _) =>
        {
            var open = details.Visibility != Visibility.Visible;
            details.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (open) Motion.Reveal(details);
            arrow.Text = open ? "" : "";
        };

        var list = new StackPanel();
        list.Children.Add(Row(GuidedSpeech.PrinterName, name,
            card.RenameNeedsAdministrator ? GuidedSpeech.RenameNeedsAdministrator : null, Theme.Warning));
        list.Children.Add(Hairline(14));
        list.Children.Add(Row("Porta", Value(card.Port)));
        list.Children.Add(Hairline(14));
        list.Children.Add(Row("Driver", driverValue));
        list.Children.Add(Hairline(14));
        list.Children.Add(defaultRow);
        list.Children.Add(Hairline(0));
        list.Children.Add(toggle);
        list.Children.Add(details);

        var save = new Button { Content = GuidedSpeech.SaveChanges, Style = Theme.AnswerButton, IsEnabled = false, Visibility = Visibility.Collapsed };
        var testPage = new Button { Content = label ? GuidedSpeech.PrintTestLabel : GuidedSpeech.PrintTestPage, Style = Theme.AnswerButton };
        var close = new Button { Content = GuidedSpeech.SkipTest, Style = Theme.AnswerSecondaryButton };
        AutomationProperties.SetAutomationId(save, "printer-card-save");
        AutomationProperties.SetAutomationId(testPage, "printer-card-testpage");
        AutomationProperties.SetAutomationId(close, "printer-card-continue");

        // Com mudança na lista, "Salvar alterações" aparece e passa a ser o principal; sem mudança, o principal é o teste.
        void Refresh()
        {
            var changed = PrinterCardForm.HasChanges(card, name.Text, makeDefault.IsChecked == true);
            save.IsEnabled = changed;
            save.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
            testPage.Style = changed ? Theme.AnswerSecondaryButton : Theme.AnswerButton;
        }
        name.TextChanged += (_, _) => Refresh();
        makeDefault.Checked += (_, _) => Refresh();
        makeDefault.Unchecked += (_, _) => Refresh();

        var content = new StackPanel { Tag = PrinterCardContent };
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

        var inner = Box(list);
        inner.Margin = new Thickness(0);
        var body = new StackPanel();
        body.Children.Add(head);
        body.Children.Add(SectionLabel("Impressora"));
        body.Children[^1].SetValue(FrameworkElement.MarginProperty, new Thickness(2, 18, 0, 7));
        body.Children.Add(inner);
        body.Children.Add(buttons);
        // Direto sobre o fundo (como no desenho): só a lista é caixa branca.
        body.Margin = new Thickness(2, 0, 0, 0);
        content.Children.Add(body);
        AutomationProperties.SetName(content, GuidedSpeech.PrinterInWindows);

        _testing = true;
        Begin(QuestionSlot.Standalone, content, () => testPage);
        cancellationToken.Register(() =>
        {
            OnUi(() => Withdraw(content));
            answer.TrySetCanceled(cancellationToken);
        });
        return answer.Task;
    }

    private void Begin(QuestionSlot slot, FrameworkElement content, Func<Control?> first, DriverModel? driver = null)
    {
        _answered.Remove(slot);
        StopWorking();   // uma pergunta nova: o fluxo já passou da correção
        _pending = new Pending(slot, content, driver);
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
