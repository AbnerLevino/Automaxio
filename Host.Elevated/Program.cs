using AutomationPlatform.Platform.Windows.Elevation;

// O executor elevado: aceita UM pedido da lista fixa, faz, e termina. Sem janela, sem menu, sem comando livre.
// O resultado volta pelo código de saída (ver ElevatedProtocol). A evidência (saída do pnputil, motivo de um 3010) vai para
// resultados\<pedido>.json DENTRO da pasta protegida deste executável, e só se ela continuar protegida (ElevatedResultFile).
// Quem mostra o aviso do administrador é o Windows, antes de este programa começar.
// A instalação de driver só lê o pacote da pasta drivers\ ao lado deste executável (ver DriverInstallParts).
var runner = new ElevatedActionRunner(
    new WmiServiceControl(), new WindowsElevationProbe(), DriverInstallParts.CreateDefault(), PrinterAdminParts.CreateDefault());
var (exitCode, report) = await runner.RunWithReportAsync(args, CancellationToken.None);
if (report is not null && ElevatedProtocol.Parse(args)?.RequestId is { } requestId)
    ElevatedResultFile.TryWrite(AppContext.BaseDirectory, requestId, report, new WindowsAclReader());
return exitCode;
