using System.IO;
using System.Net;
using System.Text.Json;

namespace AutomationPlatform.Host.Desktop.Reporting;

/// <summary>Para onde e como esta instalação envia os relatórios. Null em <see cref="DesktopConfig.Reporting"/> = envio desligado.</summary>
public sealed record ReportingConfig(Uri Server, string ClientCode, string InstallationKey);

/// <summary>
/// A configuração da instalação, lida do arquivo <c>automaxion.config.json</c> ao lado do programa, com variáveis de
/// ambiente por cima. Sem arquivo e sem variáveis, nada é enviado e tudo funciona como antes.
/// <code>
/// { "servidor": "http://localhost:5180", "cliente": "LOJA-TESTE", "chave": "...", "inatividadeMinutos": 15 }
/// </code>
/// </summary>
public sealed record DesktopConfig(ReportingConfig? Reporting, TimeSpan InactivityLimit, string? Problem)
{
    public const string FileName = "automaxion.config.json";
    public static readonly TimeSpan DefaultInactivity = TimeSpan.FromMinutes(15);

    private sealed record FileShape(string? Servidor, string? Cliente, string? Chave, double? InatividadeMinutos, bool? PermitirHttpNaRede);

    public static DesktopConfig Load(string baseDirectory, Func<string, string?> environment)
    {
        FileShape file = new(null, null, null, null, null);
        var path = Path.Combine(baseDirectory, FileName);
        if (File.Exists(path))
        {
            try
            {
                file = JsonSerializer.Deserialize<FileShape>(File.ReadAllText(path),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
                    ?? file;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                return new DesktopConfig(null, DefaultInactivity, $"Não consegui ler {FileName}: {ex.Message}");
            }
        }

        var server = environment("AUTOMAXION_SERVIDOR") ?? file.Servidor;
        var client = environment("AUTOMAXION_CLIENTE") ?? file.Cliente;
        var key = environment("AUTOMAXION_CHAVE") ?? file.Chave;
        var allowHttp = environment("AUTOMAXION_DEV_HTTP") == "1" || file.PermitirHttpNaRede == true;
        var minutes = double.TryParse(environment("AUTOMAXION_INATIVIDADE_MIN"), System.Globalization.CultureInfo.InvariantCulture, out var m)
            ? m : file.InatividadeMinutos;
        var inactivity = minutes is > 0 ? TimeSpan.FromMinutes(minutes.Value) : DefaultInactivity;

        if (string.IsNullOrWhiteSpace(server) && string.IsNullOrWhiteSpace(client) && string.IsNullOrWhiteSpace(key))
            return new DesktopConfig(null, inactivity, null);   // envio não configurado: normal

        if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(client) || string.IsNullOrWhiteSpace(key))
            return new DesktopConfig(null, inactivity, "Configuração de envio incompleta: precisa de servidor, cliente e chave.");

        if (!Uri.TryCreate(server.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return new DesktopConfig(null, inactivity, $"Endereço do servidor inválido: {server}");

        // HTTP sem criptografia só para esta própria máquina; para a rede, só com a opção de desenvolvimento.
        if (uri.Scheme == "http" && !IsLoopback(uri) && !allowHttp)
            return new DesktopConfig(null, inactivity, "Servidor na rede sem HTTPS: use https:// (ou a opção de desenvolvimento permitirHttpNaRede).");

        return new DesktopConfig(new ReportingConfig(uri, client.Trim(), key.Trim()), inactivity, null);
    }

    private static bool IsLoopback(Uri uri) =>
        uri.IsLoopback || (IPAddress.TryParse(uri.Host, out var ip) && IPAddress.IsLoopback(ip));
}
