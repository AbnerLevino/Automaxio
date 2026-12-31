using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace AutomationPlatform.Host.Desktop.Rendering;

/// <summary>Uma linha do menu: abre um atalho (<paramref name="OnClick"/>) ou outro menu ao lado (<paramref name="Children"/>).</summary>
/// <param name="Hint">Texto curto à direita, em cinza (ex.: "Spooler").</param>
/// <param name="Admin">Mostra o escudo: abre como administrador.</param>
/// <param name="DisabledReason">Não null = a linha fica apagada, com o motivo na dica.</param>
public sealed record HoverMenuRow(
    string Label, string? Hint = null, bool Admin = false, string? DisabledReason = null,
    Action? OnClick = null, IReadOnlyList<HoverMenuRow>? Children = null)
{
    public static HoverMenuRow Separator { get; } = new("—");

    public bool IsSeparator => ReferenceEquals(this, Separator);
}

/// <summary>
/// Menu que abre só de passar o mouse no botão (sem clicar), e submenus que abrem ao lado do mesmo jeito: como os menus dos apps
/// do macOS (canvas https://claude.ai/artifact/Wfnwh1Wp5sZ1o1pHHR2MMT, prancheta "Cinto de utilidades"): painel claro de cantos
/// de 11 px, título pequeno e cinza, linhas baixas (24 px) com destaque azul cheio e texto branco, traços finos entre os grupos.
/// Fica aberto enquanto o mouse estiver no botão ou em qualquer parte do menu e fecha um instante depois de sair. O clique no
/// botão também abre e fecha (teclado e leitor de tela). Aberto, o botão fica aceso (<c>Tag = "open"</c>).
/// <para>Feito de <see cref="Popup"/> e não de <see cref="ContextMenu"/>: o menu de contexto do WPF prende o mouse enquanto
/// está aberto, e aí não dá para saber quando o ponteiro saiu dele.</para>
/// </summary>
public sealed class HoverMenu
{
    private static readonly TimeSpan OpenDelay = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan CloseDelay = TimeSpan.FromMilliseconds(320);
    /// <summary>A folga em volta do painel, dentro do popup, para a sombra caber (esquerda/direita, cima, baixo).</summary>
    private const double ShadowSide = 18, ShadowTop = 8, ShadowBottom = 26;

    private static readonly Brush PanelBackground = Frozen(Color.FromArgb(0xF7, 0xF6, 0xF6, 0xF6));
    private static readonly Brush PanelBorder = Frozen(Color.FromArgb(0x1F, 0, 0, 0));
    /// <summary>O brilho de meio pixel por dentro da borda (o vidro dos menus do macOS).</summary>
    private static readonly Brush PanelHighlight = Frozen(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF));
    private static readonly Brush SeparatorBrush = Frozen(Color.FromArgb(0x17, 0, 0, 0));
    private static readonly Brush TitleBrush = Frozen(Color.FromRgb(0x8E, 0x8E, 0x93));
    private static readonly Brush NoteBrush = Frozen(Color.FromRgb(0x6E, 0x6E, 0x73));
    private static readonly Brush ShieldBrush = Frozen(Color.FromRgb(0xFF, 0x95, 0x00));

    private readonly Button _anchor;
    private readonly Func<IReadOnlyList<HoverMenuRow>> _rows;
    private readonly Func<string?>? _title;
    private readonly string? _note;
    private readonly Popup _popup;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    /// <summary>Onde o mouse está agora: o botão e cada painel aberto entram e saem daqui (sem depender de captura de mouse).</summary>
    private readonly HashSet<UIElement> _hovered = [];
    private DateTime? _hoverSince;
    private DateTime? _outsideSince;

    /// <param name="host">Um painel perto do botão: o menu precisa estar na árvore da janela para herdar fonte e tema.</param>
    /// <param name="rows">Monta as linhas na hora de abrir (os atalhos podem ter ficado disponíveis desde a última vez).</param>
    /// <param name="title">O título pequeno no topo do menu, lido na hora de abrir; null = sem título.</param>
    /// <param name="note">Uma linha de aviso no pé do menu, com o escudo (ex.: as ferramentas abrem como administrador).</param>
    public HoverMenu(Panel host, Button anchor, Func<IReadOnlyList<HoverMenuRow>> rows, Func<string?>? title = null, string? note = null)
    {
        _anchor = anchor;
        _rows = rows;
        _title = title;
        _note = note;
        _popup = new Popup
        {
            PlacementTarget = anchor, Placement = PlacementMode.Custom, AllowsTransparency = true, StaysOpen = true,
            PopupAnimation = PopupAnimation.None, CustomPopupPlacementCallback = CenteredBelow
        };
        host.Children.Add(_popup);
        Track(anchor);
        _timer.Tick += (_, _) => Tick();
        anchor.MouseEnter += (_, _) =>
        {
            _hoverSince = DateTime.UtcNow;
            _timer.Start();
        };
        anchor.Click += (_, _) => { if (IsOpen) Close(); else Open(); };
        AutomationProperties.SetItemStatus(anchor, "abre um menu");
    }

    public bool IsOpen => _popup.IsOpen;

    public void Open()
    {
        _popup.Child = PanelFor(_rows(), _title?.Invoke(), _note, minWidth: 248);
        _popup.IsOpen = true;
        _anchor.Tag = "open";
        FadeIn(_popup.Child, fromTop: true);
        _outsideSince = null;
        _timer.Start();
    }

    /// <summary>Fecha com fade-out (o menu esmaece e só então some); abrir de novo no meio do fade cancela o fechamento.</summary>
    public void Close()
    {
        _hovered.RemoveWhere(e => e != _anchor);
        _hoverSince = null;
        _outsideSince = null;
        _timer.Stop();
        _anchor.Tag = null;
        if (_popup.Child is not UIElement panel) { _popup.IsOpen = false; return; }
        var closing = panel;
        Motion.FadeAway(closing, () =>
        {
            if (_popup.Child != closing) return;   // reabriu enquanto esmaecia
            _popup.IsOpen = false;
            _popup.Child = null;
        }, 120);
    }

    /// <summary>O menu nasce centralizado embaixo do botão, a 6 px dele (descontada a folga da sombra).</summary>
    private static CustomPopupPlacement[] CenteredBelow(Size popup, Size target, Point offset) =>
        [new(new Point((target.Width - popup.Width) / 2, target.Height + 6 - ShadowTop), PopupPrimaryAxis.Horizontal)];

    private void Tick()
    {
        var now = DateTime.UtcNow;
        if (!IsOpen)
        {
            if (!_anchor.IsMouseOver) { _hoverSince = null; _timer.Stop(); }
            else if (_hoverSince is { } since && now - since >= OpenDelay) Open();
            return;
        }
        if (_hovered.Count > 0) { _outsideSince = null; return; }
        _outsideSince ??= now;
        if (now - _outsideSince >= CloseDelay) Close();
    }

    private void Track(UIElement element)
    {
        element.MouseEnter += (_, _) => _hovered.Add(element);
        element.MouseLeave += (_, _) => _hovered.Remove(element);
    }

    /// <summary>
    /// O painel: a sombra numa camada só dela, atrás (com o efeito no próprio painel o WPF borra o texto), e por cima o vidro claro
    /// com a borda fina e o brilho por dentro.
    /// </summary>
    private Grid PanelFor(IReadOnlyList<HoverMenuRow> rows, string? title, string? note, double minWidth)
    {
        var stack = new StackPanel();
        var panel = new Grid { Margin = new Thickness(ShadowSide, ShadowTop, ShadowSide, ShadowBottom), MinWidth = minWidth };
        panel.Children.Add(new Border
        {
            Background = Brushes.White, CornerRadius = new CornerRadius(11), Opacity = 0.9,
            Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 10, Direction = 270, Opacity = 0.18 }
        });
        panel.Children.Add(new Border
        {
            Background = PanelBackground, BorderBrush = PanelBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11),
            Child = new Border
            {
                BorderBrush = PanelHighlight, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                Padding = new Thickness(5), Child = stack
            }
        });
        Track(panel);

        if (title is { Length: > 0 })
            stack.Children.Add(new TextBlock
            {
                Text = title, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = TitleBrush,
                Margin = new Thickness(10, 3, 10, 3), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300
            });

        // Só um submenu aberto por painel: passar o mouse em outra linha fecha o anterior.
        (Button Row, Popup Child)? open = null;
        void CloseOpen()
        {
            if (open is not { } o) return;
            o.Child.IsOpen = false;
            if (o.Child.Child is UIElement inner) _hovered.Remove(inner);
            o.Child.Child = null;
            o.Row.Tag = null;
            open = null;
        }

        foreach (var row in rows)
        {
            if (row.IsSeparator)
            {
                stack.Children.Add(Separator());
                continue;
            }

            // Colunas: nome | dica | escudo | seta do submenu. A dica e a seta herdam a cor da linha (ficam brancas no destaque).
            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var i = 0; i < 3; i++) content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.Children.Add(new TextBlock { Text = row.Label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            if (row.Hint is { Length: > 0 } hint)
                content.Children.Add(Cell(new TextBlock { Text = hint, FontSize = 12, Opacity = 0.55, Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }, 1));
            if (row.Admin)
                content.Children.Add(Cell(Shield(), 2));
            if (row.Children is not null)
                content.Children.Add(Cell(new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 8, Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center }, 3));

            var button = new Button { Style = Theme.MenuRowButton, Content = content, IsEnabled = row.DisabledReason is null, ToolTip = row.DisabledReason };
            ToolTipService.SetShowOnDisabled(button, true);
            AutomationProperties.SetName(button, row.Hint is null ? row.Label : $"{row.Label} ({row.Hint})");

            if (row.Children is { } children)
            {
                // O submenu sai ao lado, com a primeira linha na altura desta (descontadas a folga da sombra, a borda e o padding).
                var child = new Popup
                {
                    PlacementTarget = button, Placement = PlacementMode.Right, AllowsTransparency = true, StaysOpen = true,
                    PopupAnimation = PopupAnimation.None, HorizontalOffset = 6 - ShadowSide + 7, VerticalOffset = -(ShadowTop + 7)
                };
                content.Children.Add(child);
                var thisChild = child;
                void OpenChild()
                {
                    if (open is { } o && o.Child == thisChild) return;
                    CloseOpen();
                    thisChild.Child = PanelFor(children, null, null, minWidth: 220);
                    thisChild.IsOpen = true;
                    FadeIn(thisChild.Child, fromTop: false);
                    button.Tag = "open";   // a linha continua destacada enquanto o submenu dela está aberto
                    open = (button, thisChild);
                }
                button.MouseEnter += (_, _) => OpenChild();
                button.Click += (_, e) => { e.Handled = true; OpenChild(); };
            }
            else
            {
                button.MouseEnter += (_, _) => CloseOpen();
                if (row.OnClick is { } click)
                    button.Click += (_, e) =>
                    {
                        e.Handled = true;   // o clique não sobe para a linha do submenu que contém esta
                        Close();
                        click();
                    };
            }
            stack.Children.Add(button);
        }

        if (note is { Length: > 0 })
        {
            stack.Children.Add(Separator());
            var line = new DockPanel { Margin = new Thickness(10, 3, 10, 4), MaxWidth = 280, HorizontalAlignment = HorizontalAlignment.Left };
            var shield = new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 9, Foreground = ShieldBrush, Margin = new Thickness(0, 2, 7, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(shield, Dock.Left);
            line.Children.Add(shield);
            line.Children.Add(new TextBlock { Text = note, FontSize = 11, Foreground = NoteBrush, TextWrapping = TextWrapping.Wrap, LineHeight = 15 });
            stack.Children.Add(line);
        }
        return panel;
    }

    private static Border Separator() => new() { Height = 1, Margin = new Thickness(10, 5, 10, 5), Background = SeparatorBrush };

    /// <summary>O escudo de administrador: laranja, e branco quando a linha está destacada (mouse em cima ou submenu aberto).</summary>
    private static TextBlock Shield()
    {
        var shield = new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 9, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.ForegroundProperty, ShieldBrush));
        var row = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1);
        var hover = new DataTrigger { Binding = new Binding(nameof(UIElement.IsMouseOver)) { RelativeSource = row }, Value = true };
        hover.Setters.Add(new Setter(TextBlock.ForegroundProperty, Brushes.White));
        var open = new DataTrigger { Binding = new Binding(nameof(FrameworkElement.Tag)) { RelativeSource = row }, Value = "open" };
        open.Setters.Add(new Setter(TextBlock.ForegroundProperty, Brushes.White));
        style.Triggers.Add(hover);
        style.Triggers.Add(open);
        shield.Style = style;
        return shield;
    }

    private static UIElement Cell(UIElement element, int column)
    {
        Grid.SetColumn(element, column);
        return element;
    }

    /// <summary>
    /// Aparece como os menus do macOS: rápido, de transparente a opaco, crescendo de 97% a 100% a partir de onde nasce (o topo,
    /// embaixo do botão; ou a esquerda, ao lado da linha do submenu).
    /// </summary>
    private static void FadeIn(UIElement element, bool fromTop)
    {
        var duration = new Duration(TimeSpan.FromMilliseconds(160));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var scale = new ScaleTransform(0.97, 0.97);
        element.RenderTransformOrigin = fromTop ? new Point(0.5, 0) : new Point(0, 0.1);
        element.RenderTransform = scale;
        element.Opacity = 0;
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(120))) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.97, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.97, 1, duration) { EasingFunction = ease });
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
