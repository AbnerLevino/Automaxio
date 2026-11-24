using System.Windows;
using System.Windows.Media;

namespace AutomationPlatform.Host.Desktop.Rendering;

/// <summary>
/// Acesso do código C# ao tema (<c>Theme.xaml</c>): as cores e os estilos têm um dono só, e quem desenha em código
/// pede pela chave em vez de repetir o hexadecimal. As chaves são as mesmas que o XAML usa.
/// </summary>
public static class Theme
{
    public static Brush Brand => Get("Brush.BrandDark");
    public static Brush Primary => Get("Brush.Primary");
    public static Brush PrimarySoft => Get("Brush.PrimarySoft");
    public static Brush PrimaryBorder => Get("Brush.PrimaryBorder");
    public static Brush PrimaryText => Get("Brush.PrimaryText");
    public static Brush Surface => Get("Brush.Surface");
    public static Brush SurfaceAlt => Get("Brush.SurfaceAlt");
    public static Brush Glass => Get("Brush.Glass");
    public static Brush GlassBorder => Get("Brush.GlassBorder");
    public static Brush Border => Get("Brush.Border");
    public static Brush Text => Get("Brush.Text");
    public static Brush TextMuted => Get("Brush.TextMuted");
    public static Brush TextSubtle => Get("Brush.TextSubtle");
    public static Brush OnPrimary => Get("Brush.OnPrimary");
    public static Brush Good => Get("Brush.Good");
    public static Brush Problem => Get("Brush.Problem");
    public static Brush Warning => Get("Brush.Warning");
    public static Brush WarningSoft => Get("Brush.WarningSoft");
    public static Brush Neutral => Get("Brush.Neutral");

    public static double ContentMaxWidth => (double)Application.Current.FindResource("ContentMaxWidth");

    public static Style PrimaryButton => (Style)Application.Current.FindResource("Button.Primary");
    public static Style SecondaryButton => (Style)Application.Current.FindResource("Button.Secondary");
    public static Style CardButton => (Style)Application.Current.FindResource("Button.Card");
    public static Style StarButton => (Style)Application.Current.FindResource("Button.Star");
    public static Style CommentBox => (Style)Application.Current.FindResource("TextBox.Comment");

    private static Brush Get(string key) => (Brush)Application.Current.FindResource(key);
}
