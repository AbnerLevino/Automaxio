namespace AutomationPlatform.Contracts;

/// <summary>
/// O cartão "Sua impressora está no Windows", mostrado depois que a instalação do driver termina com a fila pronta. Tudo vem
/// de uma leitura NOVA do Windows (nunca do que a pessoa digitou). Nome e "usar como padrão" são editáveis; modelo, porta e
/// driver são só leitura.
/// </summary>
/// <param name="Model">O modelo como o próprio equipamento informa (ou o do catálogo); null = não identificado.</param>
/// <param name="RenameNeedsAdministrator">true = mudar o nome vai pedir a aprovação de um administrador (a tela avisa ANTES).</param>
/// <param name="WindowsManagesDefault">true = o Windows escolhe a padrão sozinho e pode trocá-la depois.</param>
/// <param name="Message">O resultado da última tentativa (salvou, nome recusado...); null = nada a dizer.</param>
public sealed record InstalledPrinterCard(
    string Name, string? Model, string Port, string Driver, bool IsDefault, bool RenameNeedsAdministrator,
    bool WindowsManagesDefault = false, string? Message = null, bool MessageIsError = false);

public enum PrinterCardCommand
{
    /// <summary>"Salvar alterações" com o nome e a marcação de padrão da tela.</summary>
    Save,
    /// <summary>"Imprimir página de teste" na fila com o nome atual.</summary>
    PrintTestPage,
    /// <summary>Seguir sem mexer em mais nada.</summary>
    Close
}

public sealed record PrinterCardReply(PrinterCardCommand Command, string? Name = null, bool MakeDefault = false)
{
    public static PrinterCardReply Close { get; } = new(PrinterCardCommand.Close);
}
