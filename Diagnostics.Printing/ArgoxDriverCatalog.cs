using AutomationPlatform.Diagnostics.Printing.Identification;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>
/// PROVISÓRIO (fase 2): diz se um equipamento identificado é a Argox OS-214 plus, o único modelo com pacote de
/// driver combinado até agora. Compara pelo texto do modelo porque, hoje, o <c>CatalogId</c> só vem preenchido
/// quando a identificação veio da tabela VID/PID (<see cref="IdentificationSource.UsbVidPid"/>) — e o caso real
/// validado no ensaio veio pelo IEEE 1284, que nunca preenche <c>CatalogId</c>.
/// <para>Substituir pela fase 3: uma consulta de verdade ao catálogo de pacotes do Server.Api
/// (<c>GET /api/catalogo/drivers/{modeloId}</c>), por <c>CatalogId</c> quando ele existir e por texto quando não.</para>
/// </summary>
internal static class ArgoxDriverCatalog
{
    public static bool Matches(OrphanUsbDevice device) =>
        device.Identified
        && device.ModelText.Contains("argox", StringComparison.OrdinalIgnoreCase)
        && device.ModelText.Contains("os-214", StringComparison.OrdinalIgnoreCase);
}
