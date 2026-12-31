using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Tools;
using AutomationPlatform.Host.Desktop.Composition;
using AutomationPlatform.Host.Desktop.Guided;
using AutomationPlatform.Host.Desktop.Reporting;
using AutomationPlatform.Host.Desktop.Rendering;
using AutomationPlatform.Platform.Windows.Tools;

namespace AutomationPlatform.Host.Desktop;

/// <summary>
/// O cinto de utilidades do header (atalhos do Windows sem sair do Automaxion) e a trilha de etapas do quadro de verificação.
/// Desenho: <c>docs/superpowers/specs/2026-12-30-redesenho-macos-design.md</c>; riscos: <c>docs/SECURITY.md</c> ("Cinto de utilidades").
/// </summary>
public partial class MainWindow
{
    private readonly WindowsToolLauncher _tools = new(LocalReportSink.DefaultFolder);
    private readonly List<(QuickTool Tool, Button Button)> _toolButtons = [];
    /// <summary>A impressora em que os atalhos da impressora abrem; null = nenhuma escolhida ainda.</summary>
    private string? _toolPrinter;
    private string? _protocol;
    /// <summary>A conversa do fim já abriu embaixo do quadro: a trilha fica em "Concluir".</summary>
    private bool _concluded;

    private static int Build => WindowsToolLauncher.WindowsBuild;

    /// <summary>
    /// A barra: [A] impressora escolhida | Impressoras · Fila · Propriedades | Ferramentas. A impressora escolhida (a letra do nome,
    /// como um contato), "Impressoras" (no Windows 11) e "Ferramentas" abrem um menu só de passar o mouse; os outros abrem direto.
    /// </summary>
    /// <summary>A identidade do autor no header: o símbolo azul da Arktall (o mesmo desenho da etiqueta de teste).</summary>
    private void ShowAuthorMark()
    {
        BrandMark.Child = AuthorMarkDrawing();
        BrandMark.ToolTip = $"Automaxion · {AuthorMark.Signature}";
        AutomationProperties.SetName(BrandMark, $"Automaxion, {AuthorMark.Signature}");
    }

    /// <summary>O símbolo desenhado (cabe em qualquer tamanho): no header e no ícone das boas-vindas.</summary>
    private static Viewbox AuthorMarkDrawing()
    {
        var blue = (SolidColorBrush)new BrushConverter().ConvertFrom(AuthorMark.Blue)!;
        var canvas = new Canvas { Width = AuthorMark.Grid, Height = AuthorMark.Grid };
        canvas.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(AuthorMark.Outline), Stroke = blue, StrokeThickness = AuthorMark.OutlineWidth,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
        });
        foreach (var shape in new[] { AuthorMark.Speaker, AuthorMark.LowerBar })
            canvas.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(shape), Fill = blue });
        return new Viewbox { Child = canvas };
    }

    private void BuildToolBelt()
    {
        ShowAuthorMark();
        AddPrinterButton();
        var panels = QuickTools.PrinterPanels(Build);
        if (panels.Count == 1)
            AddToolButton(panels[0], "", "Impressoras");   // Windows 10 e anteriores: um clique, direto no Painel de Controle
        else
            AddMenuButton("", "Impressoras", "Impressoras", admin: false,
                () => panels.Select(t => Row(t, t.Id == QuickTools.PrintersSettings ? "Configurações" : "Painel de Controle", t.Label)).ToList());

        AddToolButton(QuickTools.Find(QuickTools.Queue)!, "", "Fila");
        AddToolButton(QuickTools.Find(QuickTools.Properties)!, "", "Propriedades");
        ToolBelt.Children.Add(new Border { Width = 1, Height = 28, Background = Theme.Hairline, Margin = new Thickness(8, 0, 8, 0) });

        AddMenuButton("", "Ferramentas", "Ferramentas do Windows", admin: true, WindowsToolRows,
            note: "Abrem como administrador: o Windows pode pedir a aprovação.");
        RefreshTools();
    }

    private void AddToolButton(QuickTool tool, string glyph, string label)
    {
        var button = ToolButton(glyph, label, tool.Admin);
        AutomationProperties.SetName(button, tool.Label);
        AutomationProperties.SetAutomationId(button, tool.Id);
        button.Click += (_, _) => Open(tool);
        _toolButtons.Add((tool, button));
        ToolBelt.Children.Add(button);
    }

    private void AddMenuButton(string glyph, string label, string name, bool admin, Func<IReadOnlyList<HoverMenuRow>> rows, string? note = null)
    {
        var button = ToolButton(glyph, label, admin);
        button.Width = 84;   // largura fixa: o cinto não se mexe
        AutomationProperties.SetName(button, name);
        ToolBelt.Children.Add(button);
        _ = new HoverMenu(ToolBelt, button, rows, () => name, note);
    }

    private HoverMenuRow Row(QuickTool tool, string? label = null, string? hint = null) =>
        new(label ?? tool.Label, hint ?? tool.Hint, tool.Admin, ToolUnavailable(tool), () => Open(tool));

    private IReadOnlyList<HoverMenuRow> WindowsToolRows()
    {
        var admin = QuickTools.All.Where(t => t.Group == QuickToolGroup.WindowsAdmin).ToList();
        var events = new HoverMenuRow("Eventos de impressão", Admin: true, Children:
        [
            Row(QuickTools.Find(QuickTools.EventsOperational)!, "Operacional"),
            Row(QuickTools.Find(QuickTools.EventsAdmin)!, "Administrador")
        ]);
        return [.. admin.Where(t => t.Id is not (QuickTools.EventsOperational or QuickTools.EventsAdmin)).Select(t => Row(t)), events,
            HoverMenuRow.Separator, Row(QuickTools.Find(QuickTools.ReportsFolder)!)];
    }

    /// <summary>Os atalhos da impressora escolhida (a impressora escolhida no header e o "Ver no Windows" do fim do atendimento).</summary>
    private IReadOnlyList<HoverMenuRow> PrinterToolRows() =>
        QuickTools.All.Where(t => t.Group == QuickToolGroup.Printer).Select(t => Row(t)).ToList();

    /// <summary>"Ver no Windows" no fim do atendimento: onde o Windows mostra as impressoras (conforme a versão) e os atalhos da escolhida.</summary>
    private IReadOnlyList<HoverMenuRow> FinaleToolRows() =>
    [
        .. QuickTools.PrinterPanels(Build).Select(t => Row(t, t.Id == QuickTools.PrintersSettings ? "Ver nas Configurações" : "Abrir no Painel de Controle")),
        .. PrinterToolRows()
    ];

    private Button? _printerButton;
    private Border? _printerBadge;
    private TextBlock? _printerLetter;
    private TextBlock? _printerCaption;

    /// <summary>O primeiro do cinto: a impressora escolhida, com a primeira letra do nome; o menu abre as opções dela no Windows.</summary>
    private void AddPrinterButton()
    {
        _printerLetter = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _printerBadge = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Center, Child = _printerLetter };
        _printerCaption = new TextBlock { FontSize = 10.5, Foreground = Theme.TextMuted, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0), MaxWidth = 76, TextTrimming = TextTrimming.CharacterEllipsis };
        var content = new StackPanel();
        content.Children.Add(_printerBadge);
        content.Children.Add(_printerCaption);
        _printerButton = new Button { Style = Theme.ToolButton, Content = content, Width = 84 };   // largura fixa: o nome da impressora não empurra o resto do cinto
        AutomationProperties.SetAutomationId(_printerButton, "tools.printer");
        ToolTipService.SetShowOnDisabled(_printerButton, true);
        ToolBelt.Children.Add(_printerButton);
        _ = new HoverMenu(ToolBelt, _printerButton, PrinterToolRows, () => _toolPrinter ?? "Impressora");
        ToolBelt.Children.Add(new Border { Width = 1, Height = 28, Background = Theme.Hairline, Margin = new Thickness(8, 0, 8, 0) });
        UpdatePrinterButton();
    }

    private void UpdatePrinterButton()
    {
        if (_printerButton is null || _printerLetter is null || _printerBadge is null || _printerCaption is null) return;
        var name = _toolPrinter;
        var shortName = name is null ? "Impressora" : ShortPrinterName(name);
        _printerLetter.FontFamily = name is null ? Theme.Icons : new FontFamily("Segoe UI Variable Text, Segoe UI");
        _printerLetter.FontSize = name is null ? 11 : 12;
        _printerLetter.Text = name is null ? "\uE749" : char.ToUpper(shortName[0]).ToString();
        _printerBadge.Background = name is null
            ? Theme.TileGray
            : new LinearGradientBrush(Color.FromRgb(0x5A, 0xC8, 0xFA), Color.FromRgb(0x00, 0x7A, 0xFF), 60);
        _printerCaption.Text = shortName;
        _printerButton.ToolTip = name ?? "A impressora aparece aqui depois que você a escolher no atendimento.";
        AutomationProperties.SetName(_printerButton, name is null ? "Impressora escolhida: nenhuma ainda" : $"Impressora {name}: abre as opções dela no Windows");
    }

    /// <summary>"Argox" para "Argox OS-214 plus series PPLA": o fabricante do catálogo, ou a primeira palavra do nome.</summary>
    private static string ShortPrinterName(string name)
    {
        var model = AutomationPlatform.Diagnostics.Printing.Drivers.DriverCatalog.Default.Models
            .FirstOrDefault(m => name.StartsWith(m.DisplayName, StringComparison.OrdinalIgnoreCase));
        if (model is not null) return model.Manufacturer;
        var first = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;
        return first.Length > 1 && first.All(char.IsUpper) ? char.ToUpper(first[0]) + first[1..].ToLowerInvariant() : first;
    }

    private static Button ToolButton(string glyph, string label, bool admin)
    {
        var caption = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
        caption.Children.Add(new TextBlock { Text = label, FontSize = 10.5, Foreground = Theme.TextMuted });
        if (admin)
            caption.Children.Add(new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 8, Foreground = Theme.TileOrange, Margin = new Thickness(3, 1, 0, 0) });

        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = glyph, FontFamily = Theme.Icons, FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Theme.Text });
        content.Children.Add(caption);
        var button = new Button { Style = Theme.ToolButton, Content = content };
        ToolTipService.SetShowOnDisabled(button, true);
        return button;
    }

    /// <summary>Por que o atalho não abre agora; null = abre.</summary>
    private string? ToolUnavailable(QuickTool tool)
    {
        if (tool.NeedsPrinter && AppComposition.DemoName is not null) return "Na demonstração a impressora é de mentira: este atalho fica desligado.";
        if (QuickTools.Unavailable(tool, _toolPrinter) is { } reason) return reason;
        return _tools.IsAvailable(tool, _toolPrinter) ? null : "Este atalho não existe neste Windows.";
    }

    private static string Tip(QuickTool tool) => tool.Admin ? $"{tool.Label} (abre como administrador)" : tool.Label;

    private void RefreshTools()
    {
        UpdatePrinterButton();
        foreach (var (tool, button) in _toolButtons)
        {
            var reason = ToolUnavailable(tool);
            button.IsEnabled = reason is null;
            button.ToolTip = reason ?? Tip(tool);
        }
    }

    private void Open(QuickTool tool)
    {
        var error = ToolUnavailable(tool) ?? _tools.Launch(tool, _toolPrinter);
        ToolStatus.Text = error is null ? $"Abri: {tool.Label}." : $"Não abri {tool.Label}: {error}";
    }

    private void OnProtocolClick(object sender, RoutedEventArgs e) => CopyProtocol();

    private void CopyProtocol()
    {
        if (_protocol is null) return;
        try
        {
            Clipboard.SetText(_protocol);
            ToolStatus.Text = $"Protocolo {_protocol} copiado.";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            ToolStatus.Text = "Não consegui copiar agora; tente de novo.";
        }
    }

    // ---------- trilha de etapas ----------

    /// <summary>O quadro mudou: a trilha vai para a etapa certa e os atalhos passam a abrir na impressora escolhida.</summary>
    private void OnBoardChanged(VerificationView board)
    {
        ShowTrail(board.Stage(_concluded));
        // Enquanto uma correção roda (o driver instalando), não dá para sair no meio: o Windows continuaria sem o programa ver.
        if (_leave is { IsCancellationRequested: false }) BackToChoice.IsEnabled = !board.IsWorking;
        _toolPrinter = board.ChosenPrinter;
        RefreshTools();
    }

    private void ShowTrail(JourneyStage current)
    {
        StepsTrail.Visibility = Visibility.Visible;
        StepsTrail.Children.Clear();
        var at = (int)current;
        for (var i = 0; i < JourneyStages.All.Count; i++)
        {
            if (i > 0)
                StepsTrail.Children.Add(new Border
                {
                    Width = 18, Height = 1.5, CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Center,
                    Background = i <= at ? Theme.TileGreen : Theme.Hairline, Margin = new Thickness(8, 0, 8, 0)
                });
            StepsTrail.Children.Add(StepDot(i + 1, JourneyStages.All[i].Label, i < at ? -1 : i == at ? 0 : 1));
        }
        AutomationProperties.SetName(StepsTrail, $"Etapa {at + 1} de {JourneyStages.All.Count}: {JourneyStages.All[at].Label}");
    }

    /// <param name="state">-1 feita, 0 a atual, 1 ainda não.</param>
    private static StackPanel StepDot(int number, string label, int state)
    {
        var dot = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Center };
        var mark = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 10, FontWeight = FontWeights.SemiBold };
        switch (state)
        {
            case < 0:
                dot.Background = Theme.TileGreen;
                mark.Text = "";
                mark.FontFamily = Theme.Icons;
                mark.FontSize = 8;
                mark.Foreground = Brushes.White;
                break;
            case 0:
                dot.Background = Theme.Primary;
                mark.Text = number.ToString();
                mark.Foreground = Brushes.White;
                break;
            default:
                dot.BorderBrush = new SolidColorBrush(Color.FromRgb(0xC7, 0xC7, 0xCC));
                dot.BorderThickness = new Thickness(1.5);
                mark.Text = number.ToString();
                mark.Foreground = Theme.TextSubtle;
                break;
        }
        dot.Child = mark;

        var step = new StackPanel { Orientation = Orientation.Horizontal };
        step.Children.Add(dot);
        step.Children.Add(new TextBlock
        {
            Text = label, FontSize = 12, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            FontWeight = state == 0 ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = state > 0 ? Theme.TextSubtle : Theme.Text
        });
        return step;
    }
}
