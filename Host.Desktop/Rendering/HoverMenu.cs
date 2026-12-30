using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
/// Menu que abre só de passar o mouse no botão (sem clicar), com fade-in, e submenus que abrem ao lado do mesmo jeito: como
/// os menus dos apps do macOS. Fica aberto enquanto o mouse estiver no botão ou em qualquer parte do menu e fecha um instante
/// depois de sair. O clique no botão também abre e fecha (teclado e leitor de tela).
/// <para>Feito de <see cref="Popup"/> e não de <see cref="ContextMenu"/>: o menu de contexto do WPF prende o mouse enquanto
/// está aberto, e aí não dá para saber quando o ponteiro saiu dele.</para>
/// </summary>
public sealed class HoverMenu
{
    private static readonly TimeSpan OpenDelay = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan CloseDelay = TimeSpan.FromMilliseconds(320);
    private static readonly Brush PanelBackground = Frozen(Color.FromArgb(0xFA, 0xF8, 0xF8, 0xF8));
    private static readonly Brush PanelBorder = Frozen(Color.FromArgb(0x1F, 0, 0, 0));
    private static readonly Brush SeparatorBrush = Frozen(Color.FromArgb(0x17, 0, 0, 0));

    private readonly Button _anchor;
    private readonly Func<IReadOnlyList<HoverMenuRow>> _rows;
    private readonly Popup _popup;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    /// <summary>Onde o mouse está agora: o botão e cada painel aberto entram e saem daqui (sem depender de captura de mouse).</summary>
    private readonly HashSet<UIElement> _hovered = [];
    private DateTime? _hoverSince;
    private DateTime? _outsideSince;

    /// <param name="host">Um painel perto do botão: o menu precisa estar na árvore da janela para herdar fonte e tema.</param>
    /// <param name="rows">Monta as linhas na hora de abrir (os atalhos podem ter ficado disponíveis desde a última vez).</param>
    public HoverMenu(Panel host, Button anchor, Func<IReadOnlyList<HoverMenuRow>> rows)
    {
        _anchor = anchor;
        _rows = rows;
        _popup = new Popup
        {
            PlacementTarget = anchor, Placement = PlacementMode.Bottom, AllowsTransparency = true, StaysOpen = true,
            PopupAnimation = PopupAnimation.None, VerticalOffset = 2, HorizontalOffset = -14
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
        _popup.Child = PanelFor(_rows());
        _popup.IsOpen = true;
        FadeIn(_popup.Child);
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
        if (_popup.Child is not UIElement panel) { _popup.IsOpen = false; return; }
        var closing = panel;
        Motion.FadeAway(closing, () =>
        {
            if (_popup.Child != closing) return;   // reabriu enquanto esmaecia
            _popup.IsOpen = false;
            _popup.Child = null;
        }, 180);
    }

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

    private Border PanelFor(IReadOnlyList<HoverMenuRow> rows)
    {
        var stack = new StackPanel();
        var panel = new Border
        {
            Background = PanelBackground, BorderBrush = PanelBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11),
            Padding = new Thickness(5), Margin = new Thickness(14), MinWidth = 236, Child = stack,
            Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Direction = 270, Opacity = 0.22 }
        };
        Track(panel);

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
                stack.Children.Add(new Border { Height = 1, Margin = new Thickness(10, 5, 10, 5), Background = SeparatorBrush });
                continue;
            }

            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var i = 0; i < 3; i++) content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.Children.Add(new TextBlock { Text = row.Label, VerticalAlignment = VerticalAlignment.Center });
            if (row.Hint is { Length: > 0 } hint)
                content.Children.Add(Cell(new TextBlock { Text = hint, FontSize = 12, Opacity = 0.6, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }, 1));
            if (row.Admin)
                content.Children.Add(Cell(new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 10, Foreground = Theme.TileOrange, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }, 2));
            if (row.Children is not null)
                content.Children.Add(Cell(new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 9, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }, 3));

            var button = new Button { Style = Theme.MenuRowButton, Content = content, IsEnabled = row.DisabledReason is null, ToolTip = row.DisabledReason };
            ToolTipService.SetShowOnDisabled(button, true);
            AutomationProperties.SetName(button, row.Hint is null ? row.Label : $"{row.Label} ({row.Hint})");

            Popup? child = null;
            if (row.Children is { } children)
            {
                child = new Popup
                {
                    PlacementTarget = button, Placement = PlacementMode.Right, AllowsTransparency = true, StaysOpen = true,
                    PopupAnimation = PopupAnimation.None, HorizontalOffset = -10, VerticalOffset = -20
                };
                content.Children.Add(child);
                var thisChild = child;
                void OpenChild()
                {
                    if (open is { } o && o.Child == thisChild) return;
                    CloseOpen();
                    thisChild.Child = PanelFor(children);
                    thisChild.IsOpen = true;
                    FadeIn(thisChild.Child);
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
        return panel;
    }

    private static UIElement Cell(UIElement element, int column)
    {
        Grid.SetColumn(element, column);
        return element;
    }

    /// <summary>Aparece suave: de transparente a opaco, descendo 8 px, em 260 ms, desacelerando no fim.</summary>
    private static void FadeIn(UIElement element)
    {
        var duration = new Duration(TimeSpan.FromMilliseconds(260));
        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var slide = new TranslateTransform(0, -8);
        element.RenderTransform = slide;
        element.Opacity = 0;
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } });
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-8, 0, duration) { EasingFunction = ease });
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
