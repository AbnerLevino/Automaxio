using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Host.Desktop.Composition;
using AutomationPlatform.Host.Desktop.Rendering;

namespace AutomationPlatform.Host.Desktop;

/// <summary>
/// As duas telas do começo: as boas-vindas (a única com a aurora) e "Com o que eu posso ajudar?", no mesmo desenho do atendimento.
/// Desenho: canvas https://claude.ai/artifact/9CTPGxTNuvkWJo573PwMpU (pranchetas 1, 2 e 2b). Sombra só onde há o que escolher: a
/// lista das opções tem uma sombra leve; o "Como funciona" à direita fica só com o traço.
/// </summary>
public partial class MainWindow
{
    /// <summary>Abaixo desta largura, o "Como funciona" desce para baixo da lista.</summary>
    private const double ChoiceStackBelow = 820;

    private static readonly Brush ListBorder = Frozen(Color.FromArgb(0x14, 0, 0, 0));
    private static readonly Brush FlatBorder = Frozen(Color.FromArgb(0x10, 0, 0, 0));

    /// <summary>O relatório vai ao suporte (envio configurado) ou fica só neste computador: as frases não prometem o que não acontece.</summary>
    private static bool SendsToSupport => AppComposition.Outbox is not null;

    private void BuildWelcome()
    {
        WelcomeMark.Child = AuthorMarkDrawing();
        AutomationProperties.SetName(WelcomeMark, $"Automaxion, {AuthorMark.Signature}");
        WelcomeSignature.Text = AuthorMark.Signature;

        WelcomePromises.Children.Clear();
        AddPromise(WelcomePromises, "", Theme.TileBlue, "Primeiro eu só olho.", "Nada muda sem você.");
        AddPromise(WelcomePromises, "", Theme.TileGreen, "Corrijo com o seu ok.", "E confiro se resolveu.");
        if (SendsToSupport) AddPromise(WelcomePromises, "", Theme.TilePurple, "O suporte recebe o relatório.", "Se eu não resolver.");
        else AddPromise(WelcomePromises, "", Theme.TilePurple, "Guardo o relatório.", "Neste computador, para o suporte.");
    }

    private static void AddPromise(Panel list, string glyph, Brush tile, string lead, string rest)
    {
        if (list.Children.Count > 0) list.Children.Add(Hairline(48));
        var text = new TextBlock { FontSize = 13, Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        text.Inlines.Add(new System.Windows.Documents.Run(lead) { FontWeight = FontWeights.SemiBold });
        text.Inlines.Add(new System.Windows.Documents.Run(" " + rest) { Foreground = Theme.TextMuted });
        var row = new DockPanel { Margin = new Thickness(13, 9, 13, 9) };
        var icon = Tile(glyph, tile, 24, 13);
        icon.Margin = new Thickness(0, 0, 11, 0);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(text);
        list.Children.Add(row);
    }

    /// <summary>
    /// Mostra a lista: a principal (<paramref name="parent"/> nulo) ou o submenu de uma opção que tem <see cref="HelpOption.Children"/>
    /// (com o "‹ Ajudas" no topo). As opções seguidas do mesmo <see cref="HelpOption.Section"/> ficam na mesma caixa.
    /// </summary>
    private void ShowChoice(HelpOption? parent)
    {
        ChoiceList.Children.Clear();
        var options = parent?.Children ?? HelpOptions;
        for (var i = 0; i < options.Count;)
        {
            var section = options[i].Section;
            var rows = new StackPanel();
            for (; i < options.Count && options[i].Section == section; i++)
            {
                if (rows.Children.Count > 0) rows.Children.Add(Hairline(66));
                rows.Children.Add(OptionRow(options[i]));
            }
            if (section is not null) ChoiceList.Children.Add(SectionLabel(section, first: ChoiceList.Children.Count == 0));
            ChoiceList.Children.Add(RaisedBox(rows));
        }

        ChoiceBack.Visibility = parent is null ? Visibility.Collapsed : Visibility.Visible;
        ChoiceTitle.Text = parent?.Title ?? "Com o que eu posso ajudar?";
        HeaderSubtitle.Text = parent?.Title ?? DefaultSubtitle;
        ChoiceSubtitle.Text = parent is null ? "Escolha uma opção. Eu começo a verificar na hora." : "Escolha o que você quer fazer neste computador.";
        ShowChoiceAside(parent);
        ArrangeChoice(ChoiceColumns.ActualWidth);
    }

    private void OnChoiceBackClick(object sender, RoutedEventArgs e)
    {
        ShowChoice(null);
        Motion.Enter(ChoicePanel);
    }

    /// <summary>A linha de uma ajuda: o quadradinho colorido, o título, uma linha explicando e a seta. Clicável inteira.</summary>
    private Button OptionRow(HelpOption option)
    {
        var soon = option.Start is null && option.Children is null;
        var icon = Tile(option.Glyph, (Brush)FindResource(option.Tile), 36, 18);
        icon.Margin = new Thickness(0, 0, 13, 0);
        if (soon) icon.Opacity = 0.45;

        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock { Text = option.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = soon ? Theme.TextSubtle : Theme.Text });
        if (soon)
            title.Children.Add(new Border
            {
                Background = Frozen(Color.FromArgb(0x24, 0x78, 0x78, 0x80)), CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 2),
                Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "Em breve", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextSubtle }
            });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(title);
        text.Children.Add(new TextBlock
        {
            Text = option.Description, FontSize = 12, Foreground = soon ? Theme.TextSubtle : Theme.TextMuted, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        });

        var row = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        if (!soon)
        {
            var trail = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 2, 0) };
            if (option.Children is { Count: var count })
                trail.Children.Add(new TextBlock { Text = $"{count} opções", FontSize = 12, Foreground = Theme.TextSubtle, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            trail.Children.Add(new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 11, Foreground = Frozen(Color.FromRgb(0xC7, 0xC7, 0xCC)), VerticalAlignment = VerticalAlignment.Center });
            DockPanel.SetDock(trail, Dock.Right);
            row.Children.Add(trail);
        }
        row.Children.Add(text);

        var button = new Button { Style = Theme.ListRowButton, Content = row, IsEnabled = !soon };
        AutomationProperties.SetAutomationId(button, option.AutomationId);
        AutomationProperties.SetName(button, soon ? $"{option.Title} (em breve)" : option.Title);
        if (option.Children is not null) button.Click += (_, _) => { ShowChoice(option); Motion.Enter(ChoicePanel); };
        else if (option.Start is { } start) button.Click += (_, _) => _ = start();
        return button;
    }

    /// <summary>À direita: "Como funciona" na lista principal; "Qual escolher?" no submenu. Só o traço, sem sombra.</summary>
    private void ShowChoiceAside(HelpOption? parent)
    {
        ChoiceAside.Children.Clear();
        if (parent is null)
        {
            ChoiceAside.Children.Add(SectionLabel("Como funciona", first: true));
            var rows = new StackPanel();
            AddHowItWorks(rows, "", Theme.TileBlue, "Primeiro eu ", "só olho", ": nada é alterado.");
            AddHowItWorks(rows, "", Theme.TileGreen, "Se achar algo, explico e ", "só corrijo com o seu ok", ".");
            if (SendsToSupport) AddHowItWorks(rows, "", Theme.TilePurple, "Se eu não resolver, ", "o suporte recebe o que eu vi", ".");
            else AddHowItWorks(rows, "", Theme.TilePurple, "No fim, ", "guardo o relatório", " neste computador para o suporte.");
            ChoiceAside.Children.Add(FlatBox(rows));
            return;
        }

        ChoiceAside.Children.Add(SectionLabel("Qual escolher?", first: true));
        var body = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
        var lead = new TextBlock { FontSize = 13, Foreground = Theme.TextMuted, TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
        lead.Inlines.Add("Comece pelo computador ");
        lead.Inlines.Add(new System.Windows.Documents.Run("onde a impressora está ligada") { FontWeight = FontWeights.SemiBold, Foreground = Theme.Text });
        lead.Inlines.Add(". No fim, eu mostro um código para usar no outro computador.");
        body.Children.Add(lead);
        body.Children.Add(new TextBlock
        {
            Text = "Tudo o que eu mudar fica guardado e pode ser desfeito em \"Restaurar proteções\".", FontSize = 12,
            Foreground = Theme.TextSubtle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0)
        });
        ChoiceAside.Children.Add(FlatBox(body));
    }

    private static void AddHowItWorks(Panel list, string glyph, Brush tile, string before, string bold, string after)
    {
        if (list.Children.Count > 0) list.Children.Add(Hairline(47));
        var text = new TextBlock { FontSize = 13, Foreground = Theme.TextMuted, TextWrapping = TextWrapping.Wrap, LineHeight = 18, VerticalAlignment = VerticalAlignment.Center };
        text.Inlines.Add(before);
        text.Inlines.Add(new System.Windows.Documents.Run(bold) { FontWeight = FontWeights.SemiBold, Foreground = Theme.Text });
        text.Inlines.Add(after);
        var row = new DockPanel { Margin = new Thickness(14, 10, 14, 10) };
        var icon = Tile(glyph, tile, 22, 12);
        icon.Margin = new Thickness(0, 0, 11, 0);
        icon.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(text);
        list.Children.Add(row);
    }

    private void OnChoiceSizeChanged(object sender, SizeChangedEventArgs e) => ArrangeChoice(e.NewSize.Width);

    /// <summary>Duas colunas quando cabe; em janela estreita, o "Como funciona" desce para baixo da lista.</summary>
    private void ArrangeChoice(double width)
    {
        var stacked = width > 0 && width < ChoiceStackBelow;
        ChoiceAsideColumn.Width = stacked ? new GridLength(0) : new GridLength(320);
        Grid.SetColumn(ChoiceAside, stacked ? 0 : 1);
        Grid.SetRow(ChoiceAside, stacked ? 1 : 0);
        var top = stacked ? 22 : ChoiceBack.Visibility == Visibility.Visible ? 104 : 62;
        ChoiceAside.Margin = stacked ? new Thickness(6, top, 0, 0) : new Thickness(24, top, 6, 0);
    }

    // ---------- peças (as mesmas do quadro de verificação: caixa, traço fino, quadradinho de ícone) ----------

    private static TextBlock SectionLabel(string text, bool first) => new()
    {
        Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextMuted,
        Margin = new Thickness(2, first ? 0 : 14, 0, 7)
    };

    /// <summary>
    /// A caixa das opções, com uma sombra leve. A sombra fica numa camada só dela, atrás: com o efeito na própria caixa o WPF borra o
    /// texto das linhas.
    /// </summary>
    private static Grid RaisedBox(UIElement child)
    {
        var box = new Grid();
        box.Children.Add(new Border
        {
            Background = Theme.Surface, CornerRadius = new CornerRadius(12),
            Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 1, Direction = 270, Opacity = 0.07 }
        });
        box.Children.Add(new Border { Background = Theme.Surface, BorderBrush = ListBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = child });
        return box;
    }

    /// <summary>A caixa das informações: branca, só com o traço fino, sem sombra.</summary>
    private static Border FlatBox(UIElement child) => new()
    {
        Background = Theme.Surface, BorderBrush = FlatBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = child
    };

    private static Border Hairline(double indent) => new() { Height = 1, Background = Theme.Hairline, Margin = new Thickness(indent, 0, 0, 0) };

    private static Border Tile(string glyph, Brush color, double size, double glyphSize) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.25), Background = color,
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = glyph, FontFamily = Theme.Icons, FontSize = glyphSize, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        }
    };

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
