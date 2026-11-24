using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using AutomationPlatform.Contracts;
using AutomationPlatform.Host.Desktop.Guided;

namespace AutomationPlatform.Host.Desktop.Rendering;

/// <summary>
/// Desenha o quadro ao vivo: as impressoras como cartões e a lista das etapas da investigação.
/// Só desenha o que o <see cref="GuidedBoard"/> diz; não decide nada. Fica fixo na parte de baixo da
/// janela (quem o hospeda é a janela), enquanto o log da conversa rola em cima. Compacto: cartões lado
/// a lado (dividem a largura da janela) e etapas em duas colunas, para sobrar espaço ao log.
/// </summary>
public sealed class BoardView
{
    // Ícones da fonte de símbolos do próprio Windows (Segoe MDL2 Assets): impressora, documento (fila virtual) e lupa.
    private const string PrinterGlyph = "\uE749";
    private const string VirtualGlyph = "\uE8A5";
    private const string SearchGlyph = "\uE721";
    private static readonly FontFamily Symbols = new("Segoe MDL2 Assets");

    private readonly UniformGrid _printers = new() { Columns = 2, Margin = new Thickness(-4, 6, -4, 0) };
    private readonly UniformGrid _steps = new() { Columns = 2 };

    public BoardView()
    {
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock
        {
            Text = SearchGlyph, FontFamily = Symbols, FontSize = 13, Foreground = Theme.Primary,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0)
        });
        title.Children.Add(new TextBlock { Text = "O que estou vendo", FontWeight = FontWeights.SemiBold, Foreground = Theme.Text });

        var steps = new Border
        {
            Background = Theme.SurfaceAlt,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 6, 12, 8),
            Margin = new Thickness(0, 10, 0, 0),
            Child = _steps
        };

        var body = new StackPanel { MaxWidth = Theme.ContentMaxWidth };
        body.Children.Add(title);
        body.Children.Add(_printers);
        body.Children.Add(steps);

        Root = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body };
    }

    public FrameworkElement Root { get; }

    public void Update(GuidedBoard board)
    {
        _printers.Children.Clear();
        _printers.Columns = Math.Clamp(board.Printers.Count, 1, 2);
        foreach (var printer in board.Printers) _printers.Children.Add(PrinterCard(printer));

        _steps.Children.Clear();
        foreach (var step in board.Steps) _steps.Children.Add(StepLine(step));
    }

    private static FrameworkElement PrinterCard(PrinterRow printer)
    {
        var color = printer.State switch
        {
            PrinterCardState.Ok => Theme.Good,
            PrinterCardState.Problem => Theme.Problem,
            _ => Theme.TextSubtle
        };

        var tags = new List<string>();
        if (printer.IsVirtual) tags.Add("virtual");
        if (printer.IsDefault == true) tags.Add("padrão");

        var text = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = printer.Name,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = printer.Name,
            Foreground = Theme.Text
        });
        if (tags.Count > 0)
            text.Children.Add(new TextBlock { Text = string.Join(" · ", tags), FontSize = 11, Foreground = Theme.TextMuted });
        text.Children.Add(new TextBlock { Text = printer.StateText, Foreground = color, FontSize = 12, TextWrapping = TextWrapping.Wrap });

        // O ícone fica num círculo claro, com a cor do estado.
        var icon = new Border
        {
            Width = 36, Height = 36,
            CornerRadius = new CornerRadius(18),
            Background = Theme.PrimarySoft,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = printer.IsVirtual ? VirtualGlyph : PrinterGlyph,
                FontFamily = Symbols,
                FontSize = 18,
                Foreground = color,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var row = new DockPanel();
        row.Children.Add(icon);
        row.Children.Add(text);

        return new Border
        {
            BorderBrush = Theme.Border,
            BorderThickness = new Thickness(1),
            Background = Theme.Surface,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(4, 4, 4, 0),
            Child = new Grid { Children = { row, StateStripe(color) } }
        };
    }

    // Uma faixa fina da cor do estado no canto esquerdo do cartão.
    private static FrameworkElement StateStripe(Brush color) => new Border
    {
        Width = 3,
        CornerRadius = new CornerRadius(2),
        Background = color,
        HorizontalAlignment = HorizontalAlignment.Left,
        Margin = new Thickness(-10, 2, 0, 2)
    };

    private static FrameworkElement StepLine(StepRow step)
    {
        var (mark, color) = step.Status switch
        {
            StepStatus.Healthy => ("✓", Theme.Good),
            StepStatus.Problem => ("✗", Theme.Problem),
            StepStatus.NotEvaluable => ("?", Theme.Warning),
            _ => ("•", Theme.TextSubtle)
        };

        var line = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 8, 0), FontSize = 13 };
        line.Inlines.Add(new Run(mark + "  ") { Foreground = color, FontWeight = FontWeights.Bold });
        line.Inlines.Add(new Run(step.Label) { Foreground = step.Status == StepStatus.Running ? Theme.Primary : Theme.Text });
        if (step.Status == StepStatus.Running)
            line.Inlines.Add(new Run("  …") { Foreground = Theme.TextSubtle });
        return line;
    }
}
