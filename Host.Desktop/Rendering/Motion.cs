using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace AutomationPlatform.Host.Desktop.Rendering;

/// <summary>
/// Movimentos leves da conversa: a fala sobe e aparece, os pontinhos de "digitando" pulam em onda e a
/// rolagem acompanha com suavidade. Respeita a opção "reduzir animações" do Windows: sem ela, tudo
/// aparece direto, sem movimento.
/// </summary>
public static class Motion
{
    private static bool Enabled => SystemParameters.ClientAreaAnimation;
    private static IEasingFunction EaseOut => new CubicEase { EasingMode = EasingMode.EaseOut };

    /// <summary>A fala sobe uns poucos pixels enquanto aparece.</summary>
    public static void Enter(FrameworkElement element, double fromY = 14)
    {
        if (!Enabled) return;

        var move = new TranslateTransform(0, fromY);
        element.RenderTransform = move;
        element.Opacity = 0;

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = EaseOut };
        fade.Completed += (_, _) => { element.BeginAnimation(UIElement.OpacityProperty, null); element.Opacity = 1; };
        element.BeginAnimation(UIElement.OpacityProperty, fade);

        var rise = new DoubleAnimation(fromY, 0, TimeSpan.FromMilliseconds(280)) { EasingFunction = EaseOut };
        rise.Completed += (_, _) => { move.BeginAnimation(TranslateTransform.YProperty, null); element.RenderTransform = Transform.Identity; };
        move.BeginAnimation(TranslateTransform.YProperty, rise);
    }

    /// <summary>Acrescenta um trecho ao texto, com fade-in só nele; os anteriores já estão visíveis.</summary>
    public static void AppendFading(TextBlock target, string piece)
    {
        var color = (target.Foreground as SolidColorBrush)?.Color ?? Colors.Black;
        var brush = new SolidColorBrush(color);
        target.Inlines.Add(new Run(piece) { Foreground = brush });
        if (!Enabled) return;

        brush.Opacity = 0;
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(350)) { EasingFunction = EaseOut };
        fade.Completed += (_, _) => { brush.BeginAnimation(Brush.OpacityProperty, null); brush.Opacity = 1; };
        brush.BeginAnimation(Brush.OpacityProperty, fade);
    }

    /// <summary>Esmaece o conteúdo de uma fala que já foi lida, para destacar a mais nova.</summary>
    public static void Dim(UIElement? content, double to = 0.5)
    {
        if (content is null || content.Opacity <= to) return;
        if (!Enabled) { content.Opacity = to; return; }

        var from = content.Opacity;
        var dim = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(400)) { EasingFunction = EaseOut };
        dim.Completed += (_, _) => { content.BeginAnimation(UIElement.OpacityProperty, null); content.Opacity = to; };
        content.BeginAnimation(UIElement.OpacityProperty, dim);
    }

    /// <summary>
    /// Faz uma mancha da aura passear sem parar: percorre os pontos do caminho (deslocamentos em pixels a partir de
    /// onde ela está) e volta ao início, em curva suave, enquanto "respira" (cresce e encolhe). Como o laço termina
    /// onde começou, não há salto na volta. Sem animações no Windows, fica parada.
    /// </summary>
    public static void Wander(FrameworkElement element, IReadOnlyList<Point> path, TimeSpan loop, double breathe)
    {
        if (!Enabled) return;

        var scale = new ScaleTransform();
        var move = new TranslateTransform();
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = new TransformGroup { Children = { scale, move } };

        // Curva de Bézier de acelerar e frear em cada trecho: o movimento flui de um ponto ao outro, sem tranco.
        var smooth = new KeySpline(0.45, 0, 0.55, 1);
        var x = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        var y = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        var stops = path.Append(path[0]).ToList();
        for (var i = 0; i < stops.Count; i++)
        {
            var at = KeyTime.FromTimeSpan(loop * i / (stops.Count - 1));
            x.KeyFrames.Add(new SplineDoubleKeyFrame(stops[i].X, at, smooth));
            y.KeyFrames.Add(new SplineDoubleKeyFrame(stops[i].Y, at, smooth));
        }
        move.BeginAnimation(TranslateTransform.XProperty, x);
        move.BeginAnimation(TranslateTransform.YProperty, y);

        // A respiração tem outro ritmo que o passeio: assim a combinação nunca parece repetida.
        var grow = new DoubleAnimation(1, breathe, loop / 3)
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    /// <summary>Pulsa devagar, sem parar: marca o que está acontecendo agora (a etapa em andamento).</summary>
    public static void Pulse(UIElement element)
    {
        if (!Enabled) return;
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(700))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        });
    }

    /// <summary>Os três pontinhos de "digitando…": pulam e acendem em onda, sem parar.</summary>
    public static FrameworkElement TypingDots(Brush color)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 7, 2, 7) };
        for (var i = 0; i < 3; i++)
        {
            var move = new TranslateTransform();
            var dot = new Ellipse
            {
                Width = 7, Height = 7, Fill = color,
                Margin = new Thickness(i == 0 ? 0 : 5, 0, 0, 0),
                RenderTransform = move, Opacity = Enabled ? 0.35 : 1
            };
            panel.Children.Add(dot);
            if (!Enabled) continue;

            // Cada ponto começa um pouco depois do anterior: forma a onda.
            Animation(TimeSpan.FromMilliseconds(i * 170), out var up, out var glow);
            move.BeginAnimation(TranslateTransform.YProperty, up);
            dot.BeginAnimation(UIElement.OpacityProperty, glow);
        }
        return panel;

        static void Animation(TimeSpan begin, out DoubleAnimation up, out DoubleAnimation glow)
        {
            var length = TimeSpan.FromMilliseconds(380);
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
            up = new DoubleAnimation(0, -5, length)
                { BeginTime = begin, AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease };
            glow = new DoubleAnimation(0.35, 1, length)
                { BeginTime = begin, AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease };
        }
    }
}

/// <summary>Rolagem animada até o fim da conversa.</summary>
public static class SmoothScroll
{
    public static readonly DependencyProperty OffsetProperty = DependencyProperty.RegisterAttached(
        "Offset", typeof(double), typeof(SmoothScroll),
        new PropertyMetadata(0.0, (d, e) => ((ScrollViewer)d).ScrollToVerticalOffset((double)e.NewValue)));

    public static double GetOffset(DependencyObject d) => (double)d.GetValue(OffsetProperty);
    public static void SetOffset(DependencyObject d, double value) => d.SetValue(OffsetProperty, value);

    public static void ToEnd(ScrollViewer viewer)
    {
        viewer.UpdateLayout();
        var target = viewer.ScrollableHeight;
        if (Math.Abs(target - viewer.VerticalOffset) < 1) return;

        if (!SystemParameters.ClientAreaAnimation)
        {
            viewer.ScrollToVerticalOffset(target);
            return;
        }

        viewer.BeginAnimation(OffsetProperty, new DoubleAnimation(viewer.VerticalOffset, target, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }
}
