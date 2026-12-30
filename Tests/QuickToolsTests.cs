using AutomationPlatform.Diagnostics.Printing.Tools;
using AutomationPlatform.Platform.Windows.Tools;

namespace AutomationPlatform.Tests;

/// <summary>O cinto de utilidades: a lista fixa e o comando fixo de cada atalho.</summary>
public class QuickToolsTests
{
    private const string Win = @"C:\Windows";
    private const string Reports = @"C:\Users\x\AppData\Local\Automaxion\relatorios";
    private static readonly Func<string, bool> All = _ => true;

    private static ToolCommand? For(string id, string? printer = null, Func<string, bool>? exists = null) =>
        ToolCommands.For(QuickTools.Find(id)!, printer, Win, Reports, exists ?? All);

    [Fact]
    public void Os_ids_sao_unicos_e_todos_tem_comando()
    {
        Assert.Equal(QuickTools.All.Count, QuickTools.All.Select(t => t.Id).Distinct().Count());
        foreach (var tool in QuickTools.All)
            Assert.NotNull(ToolCommands.For(tool, "Argox OS-214 plus series PPLA", Win, Reports, All));
    }

    [Fact]
    public void A_barra_mostra_cinco_atalhos_e_dois_abrem_como_administrador()
    {
        Assert.Equal(["Fila", "Propriedades", "Impressoras", "Dispositivos", "Serviços"], QuickTools.Toolbar.Select(t => t.ToolbarLabel));
        Assert.Equal([QuickTools.DeviceManager, QuickTools.Services], QuickTools.Toolbar.Where(t => t.Admin).Select(t => t.Id));
    }

    [Fact]
    public void Fila_abre_direto_na_impressora_escolhida_com_argumentos_separados()
    {
        var command = For(QuickTools.Queue, "Argox OS-214 plus series PPLA")!;

        Assert.Equal(@"C:\Windows\System32\rundll32.exe", command.FileName);
        Assert.Equal(["printui.dll,PrintUIEntry", "/o", "/n", "Argox OS-214 plus series PPLA"], command.Arguments);
    }

    [Fact]
    public void Atalho_da_impressora_sem_impressora_escolhida_nao_abre()
    {
        Assert.Equal("Escolha uma impressora primeiro.", QuickTools.Unavailable(QuickTools.Find(QuickTools.Properties)!, null));
        Assert.Null(For(QuickTools.Properties));
    }

    [Theory]
    [InlineData("Argox\" /c calc")]
    [InlineData("Argox\nX")]
    public void Nome_de_fila_que_o_executor_recusaria_tambem_e_recusado_aqui(string printer)
    {
        Assert.Null(For(QuickTools.Queue, printer));
    }

    [Fact]
    public void Ferramenta_de_administrador_abre_o_console_pelo_caminho_completo()
    {
        var command = For(QuickTools.DeviceManager)!;

        Assert.Equal(@"C:\Windows\System32\mmc.exe", command.FileName);
        Assert.Equal([@"C:\Windows\System32\devmgmt.msc"], command.Arguments);
    }

    [Fact]
    public void Console_que_nao_existe_nesta_edicao_do_Windows_some()
    {
        Assert.Null(For(QuickTools.PrintManagement, exists: p => !p.EndsWith("printmanagement.msc", StringComparison.Ordinal)));
        Assert.NotNull(For(QuickTools.Services, exists: p => !p.EndsWith("printmanagement.msc", StringComparison.Ordinal)));
    }

    [Fact]
    public void Eventos_e_pasta_dos_relatorios_tem_destino_fixo()
    {
        Assert.Equal(["/c:Microsoft-Windows-PrintService/Operational"], For(QuickTools.EventsOperational)!.Arguments);
        Assert.Equal([Reports], For(QuickTools.ReportsFolder)!.Arguments);
        Assert.Equal(@"C:\Windows\explorer.exe", For(QuickTools.ReportsFolder)!.FileName);
    }
}
