using System.Windows;
using System.Windows.Media;

namespace AutomationPlatform.Host.Desktop.Rendering;

/// <summary>
/// Acesso do código C# ao tema (<c>Theme.xaml</c>): as cores e os estilos têm um dono só, e quem desenha em código
/// pede pela chave em vez de repetir o hexadecimal. As chaves são as mesmas que o XAML usa.
/// </summary>
public static class Theme
{
    public static Brush Header => Get("Brush.Header");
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

    // Quadro de verificação: status (texto escuro / fundo claro), etiqueta "precisa de alguém" e bloco estilo terminal.
    public static Brush StatusOk => Get("Brush.Status.Ok");
    public static Brush StatusOkSoft => Get("Brush.Status.OkSoft");
    public static Brush StatusProblem => Get("Brush.Status.Problem");
    public static Brush StatusProblemSoft => Get("Brush.Status.ProblemSoft");
    public static Brush StatusUnknown => Get("Brush.Status.Unknown");
    public static Brush StatusUnknownSoft => Get("Brush.Status.UnknownSoft");
    public static Brush Person => Get("Brush.Person");
    public static Brush PersonSoft => Get("Brush.PersonSoft");
    public static Brush BoardCanvas => Get("Brush.BoardCanvas");
    public static Brush Terminal => Get("Brush.Terminal");
    public static Brush TerminalText => Get("Brush.Terminal.Text");
    public static Brush TerminalCommand => Get("Brush.Terminal.Command");
    public static Brush TerminalChecked => Get("Brush.Terminal.Checked");
    public static Brush TerminalMuted => Get("Brush.Terminal.Muted");
    public static FontFamily Mono => (FontFamily)Application.Current.FindResource("Font.Mono");

    public static double ContentMaxWidth => (double)Application.Current.FindResource("ContentMaxWidth");

    public static Style PrimaryButton => (Style)Application.Current.FindResource("Button.Primary");
    public static Style SecondaryButton => (Style)Application.Current.FindResource("Button.Secondary");
    public static Style CardButton => (Style)Application.Current.FindResource("Button.Card");
    public static Style StarButton => (Style)Application.Current.FindResource("Button.Star");
    public static Style AnswerButton => (Style)Application.Current.FindResource("Button.Answer");
    public static Style AnswerSecondaryButton => (Style)Application.Current.FindResource("Button.AnswerSecondary");
    public static Style LinkButton => (Style)Application.Current.FindResource("Button.Link");
    public static Style BoardCard => (Style)Application.Current.FindResource("Border.BoardCard");
    public static Style CommentBox => (Style)Application.Current.FindResource("TextBox.Comment");
    public static Style ToolButton => (Style)Application.Current.FindResource("Button.Tool");
    public static Style MenuRowButton => (Style)Application.Current.FindResource("Button.MenuRow");
    public static Style ListRowRadio => (Style)Application.Current.FindResource("RadioButton.ListRow");
    public static Style ListRowButton => (Style)Application.Current.FindResource("Button.ListRow");
    public static Style SwitchCheckBox => (Style)Application.Current.FindResource("CheckBox.Switch");
    public static Style TileButton => (Style)Application.Current.FindResource("Button.Tile");

    // Quadradinhos de ícone e traço fino das listas (estilo de app do macOS).
    public static Brush TileBlue => Get("Brush.Tile.Blue");
    public static Brush TileIndigo => Get("Brush.Tile.Indigo");
    public static Brush TileGreen => Get("Brush.Tile.Green");
    public static Brush TileOrange => Get("Brush.Tile.Orange");
    public static Brush TileRed => Get("Brush.Tile.Red");
    public static Brush TilePurple => Get("Brush.Tile.Purple");
    public static Brush TileGray => Get("Brush.Tile.Gray");
    public static Brush Hairline => Get("Brush.Hairline");

    /// <summary>Os ícones do Windows (Segoe Fluent Icons no Windows 11; MDL2 no 10).</summary>
    public static FontFamily Icons { get; } = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private static Brush Get(string key) => (Brush)Application.Current.FindResource(key);
}
