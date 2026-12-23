using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace AutomationPlatform.Host.Desktop.Rendering;

/// <summary>
/// O bloco "estilo terminal" do quadro: fundo escuro, fonte monoespaçada, o comando em azul, o valor lido em cinza claro e o
/// "conferido" em verde. É só um desenho de texto: nada aqui é executado, e a fonte do que aparece é sempre uma tabela fixa
/// ou uma leitura do Windows.
/// </summary>
public sealed class TerminalBlock
{
    private readonly TextBlock _text = new()
    {
        FontFamily = Theme.Mono, FontSize = 12, Foreground = Theme.TerminalText, TextWrapping = TextWrapping.Wrap, LineHeight = 18
    };

    public TerminalBlock()
    {
        Root = new Border
        {
            Background = Theme.Terminal, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 6, 0, 2), Child = _text
        };
        System.Windows.Automation.AutomationProperties.SetName(Root, "Detalhe técnico");
    }

    public Border Root { get; }

    /// <summary>"$ comando", em azul.</summary>
    public TerminalBlock Command(string command)
    {
        NewLine();
        _text.Inlines.Add(new Run("$ ") { Foreground = Theme.TerminalMuted });
        _text.Inlines.Add(new Run(command) { Foreground = Theme.TerminalCommand });
        return this;
    }

    /// <summary>Uma linha do que foi lido ou dito, em cinza claro.</summary>
    public TerminalBlock Line(string text)
    {
        NewLine();
        _text.Inlines.Add(new Run(text) { Foreground = Theme.TerminalText });
        return this;
    }

    /// <summary>Uma linha apagada (notas, como "equivalente · lido agora pelo Windows").</summary>
    public TerminalBlock Note(string text)
    {
        NewLine();
        _text.Inlines.Add(new Run(text) { Foreground = Theme.TerminalMuted, FontStyle = FontStyles.Italic });
        return this;
    }

    /// <summary>"✓ conferido", em verde: só para o que o computador leu de novo e confirmou.</summary>
    public TerminalBlock Checked(string text = "conferido")
    {
        NewLine();
        _text.Inlines.Add(new Run("✓ " + text) { Foreground = Theme.TerminalChecked });
        return this;
    }

    private void NewLine()
    {
        if (_text.Inlines.Count > 0) _text.Inlines.Add(new LineBreak());
    }
}
