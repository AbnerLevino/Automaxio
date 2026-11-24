using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using AutomationPlatform.Contracts;
using AutomationPlatform.Host.Desktop.Guided;

namespace AutomationPlatform.Host.Desktop.Rendering;

/// <summary>
/// Desenha o quadro ao vivo: as impressoras como "pílulas", uma barra segmentada que resume o progresso (um pedaço
/// por etapa, na cor do resultado) e, embaixo, TODAS as etapas por extenso, cada uma com o que a automação encontrou.
/// A barra é o resumo de relance; a lista é a informação exata. Nada fica escondido em dica de mouse.
/// Só desenha o que o <see cref="GuidedBoard"/> diz; não decide nada.
/// </summary>
public sealed class BoardView
{
    // Ícones da fonte de símbolos do próprio Windows (Segoe MDL2 Assets): impressora, documento (fila virtual) e lupa.
    private const string PrinterGlyph = "";
    private const string VirtualGlyph = "";
    private const string SearchGlyph = "";
    private static readonly FontFamily Symbols = new("Segoe MDL2 Assets");

    private readonly TextBlock _status = new()
    {
        FontSize = 12, Foreground = Theme.TextMuted, VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(12, 0, 0, 0)
    };
    private readonly WrapPanel _printers = new() { Margin = new Thickness(0, 10, 0, 2) };
    private readonly Grid _bar = new() { Height = 5, Margin = new Thickness(0, 6, 0, 2) };
    private readonly UniformGrid _steps = new() { Columns = 2, Margin = new Thickness(0, 8, 0, 0) };

    public BoardView()
    {
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock
        {
            Text = SearchGlyph, FontFamily = Symbols, FontSize = 12, Foreground = Theme.PrimaryText,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 7, 0)
        });
        title.Children.Add(new TextBlock { Text = "O que estou vendo", FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = Theme.Text });

        var header = new DockPanel();
        DockPanel.SetDock(title, Dock.Left);
        header.Children.Add(title);
        _status.HorizontalAlignment = HorizontalAlignment.Right;
        header.Children.Add(_status);

        var body = new StackPanel { MaxWidth = Theme.ContentMaxWidth };
        body.Children.Add(header);
        body.Children.Add(_printers);
        body.Children.Add(_bar);
        body.Children.Add(_steps);

        // Com muitas impressoras, o quadro rola por dentro em vez de crescer por cima da conversa.
        Root = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body };
    }

    public FrameworkElement Root { get; }

    public void Update(GuidedBoard board)
    {
        _printers.Children.Clear();
        foreach (var printer in board.Printers) _printers.Children.Add(PrinterPill(printer));

        _bar.Children.Clear();
        _bar.ColumnDefinitions.Clear();
        for (var i = 0; i < board.Steps.Count; i++)
        {
            _bar.ColumnDefinitions.Add(new ColumnDefinition());
            var segment = Segment(board.Steps[i], last: i == board.Steps.Count - 1);
            Grid.SetColumn(segment, i);
            _bar.Children.Add(segment);
        }

        _steps.Children.Clear();
        foreach (var step in board.Steps) _steps.Children.Add(StepLine(step));

        // No canto: o que está sendo verificado agora; quando nada está rodando, quantas verificações já foram feitas.
        var running = board.Steps.FirstOrDefault(s => s.Status == StepStatus.Running);
        var done = board.Steps.Count(s => s.Status is not StepStatus.Running);
        _status.Text = running is not null ? $"verificando agora: {running.Label}"
            : done == 0 ? ""
            : done == 1 ? "1 verificação feita" : $"{done} verificações feitas";
        _status.Foreground = running is not null ? Theme.PrimaryText : Theme.TextMuted;
    }

    private static Brush ColorOf(PrinterCardState state) => state switch
    {
        PrinterCardState.Ok => Theme.Good,
        PrinterCardState.Problem => Theme.Problem,
        _ => Theme.TextSubtle
    };

    private static (string Mark, Brush Color) Look(StepStatus status) => status switch
    {
        StepStatus.Healthy => ("✓", Theme.Good),
        StepStatus.Problem => ("✗", Theme.Problem),
        StepStatus.NotEvaluable => ("?", Theme.Warning),
        _ => ("•", Theme.PrimaryText)
    };

    /// <summary>Uma impressora numa pílula: ícone, nome, se é virtual ou padrão, e o estado.</summary>
    private static FrameworkElement PrinterPill(PrinterRow printer)
    {
        var color = ColorOf(printer.State);
        var tags = new List<string>();
        if (printer.IsVirtual) tags.Add("virtual");
        if (printer.IsDefault == true) tags.Add("padrão");

        var line = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        line.Inlines.Add(new Run(printer.IsVirtual ? VirtualGlyph : PrinterGlyph) { FontFamily = Symbols, Foreground = color });
        line.Inlines.Add(new Run("  " + printer.Name) { FontWeight = FontWeights.SemiBold, Foreground = Theme.Text });
        if (tags.Count > 0) line.Inlines.Add(new Run($" ({string.Join(", ", tags)})") { Foreground = Theme.TextMuted });
        line.Inlines.Add(new Run("  ·  " + printer.StateText) { Foreground = color });

        return new Border
        {
            Background = Theme.SurfaceAlt,
            BorderBrush = Theme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 3, 12, 4),
            Margin = new Thickness(0, 0, 10, 8),
            Child = line
        };
    }

    /// <summary>Um pedaço da barra de progresso, na cor do resultado. A etapa em andamento pulsa.</summary>
    private static FrameworkElement Segment(StepRow step, bool last)
    {
        var (_, color) = Look(step.Status);
        var segment = new Border
        {
            CornerRadius = new CornerRadius(3),
            Background = color,
            Margin = new Thickness(0, 0, last ? 0 : 3, 0)
        };
        if (step.Status == StepStatus.Running) Motion.Pulse(segment);
        return segment;
    }

    /// <summary>
    /// Uma etapa por extenso: a marca do resultado, o nome e, embaixo, o que foi encontrado (o resumo da verificação).
    /// O resumo é cortado com "…" se não couber; o texto inteiro aparece ao parar o mouse em cima.
    /// </summary>
    private static FrameworkElement StepLine(StepRow step)
    {
        var (mark, color) = Look(step.Status);
        var running = step.Status == StepStatus.Running;

        var title = new TextBlock { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis };
        title.Inlines.Add(new Run(mark + "  ") { Foreground = color, FontWeight = FontWeights.Bold });
        title.Inlines.Add(new Run(step.Label)
        {
            Foreground = running ? Theme.PrimaryText : Theme.Text,
            FontWeight = running ? FontWeights.SemiBold : FontWeights.Normal
        });

        var detail = new TextBlock
        {
            Text = running ? "verificando…" : step.Summary ?? "",
            FontSize = 11.5,
            Foreground = step.Status is StepStatus.Problem or StepStatus.NotEvaluable ? color : Theme.TextMuted,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(17, 0, 0, 0),
            ToolTip = string.IsNullOrWhiteSpace(step.Summary) ? null : step.Summary
        };
        if (running) Motion.Pulse(detail);

        var cell = new StackPanel { Margin = new Thickness(0, 5, 12, 0) };
        cell.Children.Add(title);
        cell.Children.Add(detail);
        return cell;
    }
}
