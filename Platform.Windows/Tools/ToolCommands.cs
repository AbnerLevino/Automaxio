using System.ComponentModel;
using System.Diagnostics;
using AutomationPlatform.Diagnostics.Printing.Tools;
using AutomationPlatform.Platform.Windows.Elevation;

namespace AutomationPlatform.Platform.Windows.Tools;

/// <summary>O programa e os argumentos de um atalho, um a um (nunca uma linha de comando colada).</summary>
public sealed record ToolCommand(string FileName, IReadOnlyList<string> Arguments);

/// <summary>
/// O comando fixo de cada atalho do cinto (<see cref="QuickTools"/>). Executáveis sempre pelo caminho completo na pasta do
/// Windows; o único valor variável é o nome da fila, validado como no executor elevado.
/// </summary>
public static class ToolCommands
{
    private const string PrintUi = "printui.dll,PrintUIEntry";

    /// <summary>
    /// A pasta "Dispositivos e Impressoras" do Painel de Controle. No Windows 11 o <c>control printers</c> manda para as
    /// Configurações; só este identificador ainda abre o painel clássico.
    /// </summary>
    public const string DevicesAndPrintersFolder = "shell:::{A8A91A66-3A7D-4424-8D24-04E180695C7A}";

    /// <param name="windowsBuild">A build do Windows (<see cref="QuickTools.IsWindows11"/>): muda como o Painel de Controle abre.</param>
    /// <param name="exists">Confere se um arquivo existe (o Gerenciamento de Impressão não vem no Windows Home).</param>
    /// <returns>null = esse atalho não pode abrir (impressora ausente ou inválida, programa que não existe).</returns>
    public static ToolCommand? For(
        QuickTool tool, string? printer, string windowsDirectory, string reportsFolder, Func<string, bool> exists, int windowsBuild)
    {
        if (QuickTools.Unavailable(tool, printer) is not null) return null;
        if (tool.NeedsPrinter && !ElevatedProtocol.IsValidPrinterName(printer!)) return null;

        var system = Path.Combine(windowsDirectory, "System32");
        string Sys(string file) => Path.Combine(system, file);
        ToolCommand Mmc(string snapIn) => new(Sys("mmc.exe"), [Sys(snapIn)]);

        var command = tool.Id switch
        {
            QuickTools.PrintersSettings => new ToolCommand(Path.Combine(windowsDirectory, "explorer.exe"), ["ms-settings:printers"]),
            QuickTools.DevicesAndPrinters => QuickTools.IsWindows11(windowsBuild)
                ? new ToolCommand(Path.Combine(windowsDirectory, "explorer.exe"), [DevicesAndPrintersFolder])
                : new ToolCommand(Sys("control.exe"), ["printers"]),
            QuickTools.Queue => new ToolCommand(Sys("rundll32.exe"), [PrintUi, "/o", "/n", printer!]),
            QuickTools.Properties => new ToolCommand(Sys("rundll32.exe"), [PrintUi, "/p", "/n", printer!]),
            QuickTools.Preferences => new ToolCommand(Sys("rundll32.exe"), [PrintUi, "/e", "/n", printer!]),
            QuickTools.WindowsTestPage => new ToolCommand(Sys("rundll32.exe"), [PrintUi, "/k", "/n", printer!]),
            QuickTools.DeviceManager => Mmc("devmgmt.msc"),
            QuickTools.Services => Mmc("services.msc"),
            QuickTools.PrintManagement => Mmc("printmanagement.msc"),
            QuickTools.EventsOperational => new ToolCommand(Sys("eventvwr.exe"), ["/c:Microsoft-Windows-PrintService/Operational"]),
            QuickTools.EventsAdmin => new ToolCommand(Sys("eventvwr.exe"), ["/c:Microsoft-Windows-PrintService/Admin"]),
            QuickTools.ReportsFolder => new ToolCommand(Path.Combine(windowsDirectory, "explorer.exe"), [reportsFolder]),
            _ => null
        };
        if (command is null || !exists(command.FileName)) return null;
        // Um console do MMC que não existe nesta edição do Windows: o atalho some, em vez de abrir uma mensagem de erro.
        if (command.FileName.EndsWith("mmc.exe", StringComparison.OrdinalIgnoreCase) && !exists(command.Arguments[0])) return null;
        return command;
    }
}

/// <summary>Abre os atalhos de verdade. Sem shell: o executável e os argumentos vão como estão.</summary>
public sealed class WindowsToolLauncher(string reportsFolder)
{
    private static string WindowsDirectory => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    /// <summary>A build real do Windows (o .NET moderno não mente a versão como o antigo fazia sem manifesto).</summary>
    public static int WindowsBuild => Environment.OSVersion.Version.Build;

    public bool IsAvailable(QuickTool tool, string? printer) =>
        tool.NeedsPrinter
            ? QuickTools.Unavailable(tool, printer) is null && ElevatedProtocol.IsValidPrinterName(printer!)
            : ToolCommands.For(tool, printer, WindowsDirectory, reportsFolder, File.Exists, WindowsBuild) is not null;

    /// <summary>null = abriu; senão, o motivo em palavras simples.</summary>
    public string? Launch(QuickTool tool, string? printer)
    {
        if (QuickTools.Unavailable(tool, printer) is { } reason) return reason;
        if (tool.Id == QuickTools.ReportsFolder) Directory.CreateDirectory(reportsFolder);
        if (ToolCommands.For(tool, printer, WindowsDirectory, reportsFolder, p => File.Exists(p) || Directory.Exists(p), WindowsBuild) is not { } command)
            return "esse atalho não está disponível neste computador.";

        var start = new ProcessStartInfo(command.FileName) { UseShellExecute = false };
        foreach (var argument in command.Arguments) start.ArgumentList.Add(argument);
        try
        {
            using var _ = Process.Start(start);
            return null;
        }
        catch (Win32Exception ex)
        {
            return $"o Windows não abriu ({ex.Message.TrimEnd('.')}).";
        }
    }
}
