using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AutomationPlatform.Host.Desktop.Rendering;

/// <summary>
/// Pede ao Windows a barra de título CLARA (a do sistema, com minimizar/maximizar/fechar), para combinar com o tema
/// branco, mesmo que o Windows do usuário esteja em modo escuro. O WPF não tem propriedade para isso: é um atributo do
/// gerenciador de janelas (DWM). Em Windows sem suporte, o pedido é recusado em silêncio e a barra fica como o sistema a desenha.
/// </summary>
public static class LightTitleBar
{
    // DWMWA_USE_IMMERSIVE_DARK_MODE: 20 no Windows 10 20H1 em diante e no Windows 11. Valor 0 = barra clara.
    private const int UseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    /// <summary>Precisa da janela já criada no Windows: chamar no SourceInitialized.</summary>
    public static void Apply(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var dark = 0;
        _ = DwmSetWindowAttribute(handle, UseImmersiveDarkMode, ref dark, sizeof(int));
    }
}
