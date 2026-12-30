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
    public static bool Enabled => SystemParameters.ClientAreaAnimation;
    private static IEasingFunction EaseOut => new CubicEase { EasingMode = EasingMode.EaseOut };

    /// <summary>Uma tela nova do quadro entra: fade-in mais lento e uma subida curta (a antiga sai por <see cref="FadeAway"/>).</summary>
    public static void ScreenIn(FrameworkElement element)
    {
        if (!Enabled) return;
        var move = new TranslateTransform(0, 10);
        element.RenderTransform = move;
        element.Opacity = 0;
        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(340)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut }, BeginTime = TimeSpan.FromMilliseconds(60) };
        fade.Completed += (_, _) => { element.BeginAnimation(UIElement.OpacityProperty, null); element.Opacity = 1; };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
        var rise = new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(420)) { EasingFunction = ease };
        rise.Completed += (_, _) => { move.BeginAnimation(TranslateTransform.YProperty, null); element.RenderTransform = Transform.Identity; };
        move.BeginAnimation(TranslateTransform.YProperty, rise);
    }

    /// <summary>Some com fade-out e só então chama <paramref name="done"/> (sem animação: na hora).</summary>
    public static void FadeAway(UIElement element, Action done, int milliseconds = 160)
    {
        if (!Enabled) { done(); return; }
        var fade = new DoubleAnimation(element.Opacity, 0, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) => done();
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>Um trecho que abre (detalhes, "ver o que foi lido"): aparece suave, sem subir.</summary>
    public static void Reveal(UIElement element)
    {
        if (!Enabled) return;
        element.Opacity = 0;
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = EaseOut };
        fade.Completed += (_, _) => { element.BeginAnimation(UIElement.OpacityProperty, null); element.Opacity = 1; };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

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

    private static readonly Random Chance = new();

    /// <summary>
    /// Faz uma cortina da aurora ondular devagar, sem parar: sorteia um ângulo novo (<paramref name="angle"/> graus
    /// em torno da inclinação base, para um lado ou para o outro), um deslocamento lateral de até
    /// <paramref name="travel"/> pixels, uma largura e um tempo de viagem; vai até lá freando suave e, ao chegar,
    /// sorteia o próximo. Cada trecho começa de onde o anterior parou, então não há salto; e como nada se repete,
    /// o desenho nunca volta igual. Só o ângulo e o X se movem (a cortina é comprida: subir e descer não mudaria nada).
    /// Sem animações no Windows, fica parada na inclinação base.
    /// </summary>
    public static void Drift(FrameworkElement element, double baseAngle, double angle, double travel,
        (double Min, double Max) width, (double Min, double Max) seconds)
    {
        var grow = new ScaleTransform();
        var turn = new RotateTransform(baseAngle);
        var move = new TranslateTransform();
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = new TransformGroup { Children = { grow, turn, move } };
        if (!Enabled) return;
        Next();

        void Next()
        {
            var length = TimeSpan.FromSeconds(Between(seconds.Min, seconds.Max));
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };

            // Sem "From": cada animação parte do valor em que a anterior está agora.
            var x = new DoubleAnimation(Between(-travel, travel), length) { EasingFunction = ease };
            x.Completed += (_, _) => Next();
            move.BeginAnimation(TranslateTransform.XProperty, x);
            turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(baseAngle + Between(-angle, angle), length) { EasingFunction = ease });
            grow.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(Between(width.Min, width.Max), length) { EasingFunction = ease });
        }

        static double Between(double min, double max) => min + Chance.NextDouble() * (max - min);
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
