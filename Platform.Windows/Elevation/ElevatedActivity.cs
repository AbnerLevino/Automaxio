namespace AutomationPlatform.Platform.Windows.Elevation;

/// <summary>Em que parte da correção o executor está (a tela de progresso marca os passos por aqui).</summary>
public enum ActivityStage { Package, Signature, Install, Queue, Done }

/// <summary>Uma linha do que o executor acabou de fazer ou de ler (ex.: uma linha que o pnputil escreveu).</summary>
public sealed record ActivityLine(ActivityStage Stage, string Text);

/// <summary>
/// O andamento da correção elevada, ao vivo, para a tela de progresso ("Corrigindo"): conferindo a assinatura, cada linha que o
/// pnputil escreve, esperando a fila do Windows. Só leitura e só dentro do mesmo processo (o exe "sempre administrador"); o
/// <c>Host.Elevated</c> separado não fala por aqui, e a tela então mostra só os passos. Nada daqui decide o resultado: quem diz
/// se deu certo continua sendo a conferência, que relê o Windows.
/// </summary>
public static class ElevatedActivity
{
    public static event Action<ActivityLine>? Reported;

    /// <summary>Alguma tela está acompanhando (a demonstração só imita o tempo da instalação quando há quem veja).</summary>
    public static bool HasListeners => Reported is not null;

    public static void Report(ActivityStage stage, string text)
    {
        if (!string.IsNullOrWhiteSpace(text)) Reported?.Invoke(new ActivityLine(stage, text.Trim()));
    }
}
