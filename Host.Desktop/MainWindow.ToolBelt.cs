using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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
    /// A barra: Impressoras · Fila · Propriedades | Ferramentas · Mais. "Impressoras" (no Windows 11), "Ferramentas" e "Mais"
    /// abrem um menu só de passar o mouse; os outros abrem direto.
    /// </summary>
    private void BuildToolBelt()
    {
        var panels = QuickTools.PrinterPanels(Build);
        if (panels.Count == 1)
            AddToolButton(panels[0], "", "Impressoras");   // Windows 10 e anteriores: um clique, direto no Painel de Controle
        else
            AddMenuButton("", "Impressoras", "Impressoras", admin: false,
                () => panels.Select(t => Row(t, t.Id == QuickTools.PrintersSettings ? "Configurações" : "Painel de Controle", t.Label)).ToList());

        AddToolButton(QuickTools.Find(QuickTools.Queue)!, "", "Fila");
        AddToolButton(QuickTools.Find(QuickTools.Properties)!, "", "Propriedades");
        ToolBelt.Children.Add(new Border { Width = 1, Height = 28, Background = Theme.Hairline, Margin = new Thickness(8, 0, 8, 0) });

        AddMenuButton("", "Ferramentas", "Ferramentas do Windows", admin: true, WindowsToolRows);
        AddMenuButton("", "Mais", "Mais atalhos", admin: false, MoreRows);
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

    private void AddMenuButton(string glyph, string label, string name, bool admin, Func<IReadOnlyList<HoverMenuRow>> rows)
    {
        var button = ToolButton(glyph, label, admin);
        button.MinWidth = 64;
        AutomationProperties.SetName(button, name);
        ToolBelt.Children.Add(button);
        _ = new HoverMenu(ToolBelt, button, rows);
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
        return [.. admin.Where(t => t.Id is not (QuickTools.EventsOperational or QuickTools.EventsAdmin)).Select(t => Row(t)), events];
    }

    /// <summary>Os atalhos da impressora escolhida (o "Mais" do header e a impressora instalada no fim do atendimento).</summary>
    private IReadOnlyList<HoverMenuRow> PrinterToolRows() =>
        QuickTools.All.Where(t => t.Group == QuickToolGroup.Printer).Select(t => Row(t)).ToList();

    /// <summary>"Ver no Windows" no fim do atendimento: onde o Windows mostra as impressoras (conforme a versão) e os atalhos da escolhida.</summary>
    private IReadOnlyList<HoverMenuRow> FinaleToolRows() =>
    [
        .. QuickTools.PrinterPanels(Build).Select(t => Row(t, t.Id == QuickTools.PrintersSettings ? "Ver nas Configurações" : "Abrir no Painel de Controle")),
        .. PrinterToolRows()
    ];

    private IReadOnlyList<HoverMenuRow> MoreRows()
    {
        var printer = PrinterToolRows();
        HoverMenuRow copy = new("Copiar protocolo", _protocol, DisabledReason: _protocol is null ? "O protocolo aparece quando o atendimento começa." : null,
            OnClick: CopyProtocol);
        return
        [
            new HoverMenuRow(_toolPrinter ?? "Impressora escolhida", _toolPrinter is null ? "nenhuma ainda" : null, Children: printer),
            HoverMenuRow.Separator,
            new HoverMenuRow("Automaxion", Children: [Row(QuickTools.Find(QuickTools.ReportsFolder)!), copy])
        ];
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
