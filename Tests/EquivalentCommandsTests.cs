using AutomationPlatform.Diagnostics.Printing;

namespace AutomationPlatform.Tests;

public class EquivalentCommandsTests
{
    [Fact]
    public void Reiniciar_o_servico_de_impressao()
    {
        Assert.Equal("Restart-Service -Name Spooler", EquivalentCommands.For(PrinterActionIds.RestartSpooler, null));
    }

    [Fact]
    public void Retomar_a_fila_usa_o_nome_dela()
    {
        var command = EquivalentCommands.For(PrinterActionIds.ResumePrinter, "Impressora X");

        Assert.Equal("Get-CimInstance Win32_Printer -Filter \"Name='Impressora X'\" | Invoke-CimMethod -MethodName Resume", command);
    }

    [Fact]
    public void Nome_de_fila_com_aspas_e_cifrao_nao_escapa_do_texto()
    {
        var command = EquivalentCommands.For(PrinterActionIds.ResumePrinter, "Fila \"A\" d'$x`");

        Assert.Contains("Name='Fila `\"A`\" d''`$x``'", command);
    }

    [Fact]
    public void Acao_sem_equivalente_simples_ou_sem_fila_devolve_nulo()
    {
        Assert.Null(EquivalentCommands.For(PrinterActionIds.CancelStuckJobs, "X"));
        Assert.Null(EquivalentCommands.For(PrinterActionIds.ResumePrinter, null));
        Assert.Null(EquivalentCommands.For("outra.coisa", "X"));
    }
}
