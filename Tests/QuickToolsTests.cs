using AutomationPlatform.Diagnostics.Printing.Tools;
using AutomationPlatform.Platform.Windows.Tools;

namespace AutomationPlatform.Tests;

/// <summary>O cinto de utilidades: a lista fixa e o comando fixo de cada atalho.</summary>
public class QuickToolsTests
{
    private const string Win = @"C:\Windows";
    private const string Reports = @"C:\Users\x\AppData\Local\Automaxion\relatorios";
    private const int Windows11 = 26100;
    private const int Windows10 = 19045;
    private static readonly Func<string, bool> All = _ => true;

    private static ToolCommand? For(string id, string? printer = null, Func<string, bool>? exists = null, int build = Windows11) =>
        ToolCommands.For(QuickTools.Find(id)!, printer, Win, Reports, exists ?? All, build);

    [Fact]
    public void Os_ids_sao_unicos_e_todos_tem_comando()
    {
        Assert.Equal(QuickTools.All.Count, QuickTools.All.Select(t => t.Id).Distinct().Count());
        foreach (var tool in QuickTools.All)
            Assert.NotNull(ToolCommands.For(tool, "Argox OS-214 plus series PPLA", Win, Reports, All, Windows11));
    }

    [Fact]
    public void A_barra_mostra_tres_atalhos_diretos_e_as_ferramentas_de_administrador_ficam_no_grupo()
    {
        var toolbar = QuickTools.ToolbarFor(Windows11);

        Assert.Equal(["Fila", "Propriedades", "Impressoras"], toolbar.Select(t => t.ToolbarLabel));
        Assert.DoesNotContain(toolbar, t => t.Admin);
        Assert.All(QuickTools.All.Where(t => t.Group == QuickToolGroup.WindowsAdmin), t => Assert.True(t.Admin));
    }

    [Theory]
    [InlineData(22000, true)]
    [InlineData(26100, true)]
    [InlineData(19045, false)]
    [InlineData(9600, false)]
    public void Windows_11_comeca_na_build_22000(int build, bool eleven)
    {
        Assert.Equal(eleven, QuickTools.IsWindows11(build));
    }

    [Fact]
    public void No_Windows_11_o_atalho_Impressoras_da_barra_abre_as_Configuracoes()
    {
        var printers = QuickTools.ToolbarFor(Windows11).Single(t => t.ToolbarLabel == "Impressoras");

        Assert.Equal(QuickTools.PrintersSettings, printers.Id);
        Assert.Equal(["ms-settings:printers"], ToolCommands.For(printers, null, Win, Reports, All, Windows11)!.Arguments);
    }

    [Fact]
    public void No_Windows_10_o_atalho_Impressoras_da_barra_abre_o_Painel_de_Controle()
    {
        var printers = QuickTools.ToolbarFor(Windows10).Single(t => t.ToolbarLabel == "Impressoras");
        var command = ToolCommands.For(printers, null, Win, Reports, All, Windows10)!;

        Assert.Equal(QuickTools.DevicesAndPrinters, printers.Id);
        Assert.Equal(@"C:\Windows\System32\control.exe", command.FileName);
        Assert.Equal(["printers"], command.Arguments);
    }

    [Fact]
    public void No_Windows_11_Impressoras_oferece_Configuracoes_e_Painel_no_10_so_o_Painel()
    {
        Assert.Equal([QuickTools.PrintersSettings, QuickTools.DevicesAndPrinters], QuickTools.PrinterPanels(Windows11).Select(t => t.Id));
        Assert.Equal([QuickTools.DevicesAndPrinters], QuickTools.PrinterPanels(Windows10).Select(t => t.Id));
    }

    [Fact]
    public void No_Windows_11_o_Painel_de_Controle_abre_pela_pasta_do_shell_porque_control_printers_vai_para_as_Configuracoes()
    {
        var command = For(QuickTools.DevicesAndPrinters, build: Windows11)!;

        Assert.Equal(@"C:\Windows\explorer.exe", command.FileName);
        Assert.Equal(["shell:::{A8A91A66-3A7D-4424-8D24-04E180695C7A}"], command.Arguments);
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
