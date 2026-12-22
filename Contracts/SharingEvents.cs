namespace AutomationPlatform.Contracts;

/// <summary>Uma pergunta de texto à pessoa (o endereço do servidor, a senha). <see cref="Secret"/>: o que ela digita não aparece na tela nem vai para o relatório.</summary>
public sealed record TextPrompt(string Question, string? Hint = null, bool Secret = false);

/// <summary>O "Ver mais" de um comando que a automação acabou de dar, em palavras simples.</summary>
/// <param name="Equivalent">O comando equivalente, só para o técnico entender: a automação não o executa como texto.</param>
public sealed record StepNote(string What, string Why, string Lowers, string Undo, string? Equivalent);

/// <summary>A automação vai aplicar um passo: a tela mostra o título e um "Ver mais" com a explicação.</summary>
public sealed record StepExplained(string Title, StepNote Note) : GuidedEvent
{
    /// <summary>O comando equivalente com o resultado conferido, para mostrar como num terminal. Nunca tem senha.</summary>
    public string? Transcript { get; init; }
}

/// <summary>
/// Um cartão de informação para a tela (o endereço do servidor, a senha gerada). NÃO vai para a linha do tempo do
/// relatório: serve para o que o técnico precisa ver e copiar, mas o relatório não deve guardar (IP, senha).
/// </summary>
public sealed record InfoCard(string Title, IReadOnlyList<string> Lines, string? CopyText = null) : GuidedEvent;
