using System.Security.Cryptography;
using System.Text;
using AutomationPlatform.Server.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace AutomationPlatform.Server.Api.Ingestion;

/// <summary>Um cliente como aparece na configuração do servidor (seção "Clients").</summary>
public sealed class ClientOptions
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>A chave que a instalação desse cliente envia no cabeçalho <c>X-Installation-Key</c>.</summary>
    public string Key { get; set; } = "";
}

/// <summary>Chaves de instalação: só o hash vai para o banco, e a comparação leva o mesmo tempo acerte ou erre.</summary>
public static class ClientKeys
{
    public const string Header = "X-Installation-Key";

    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    public static bool Matches(string key, string storedHash)
    {
        var given = Encoding.ASCII.GetBytes(Hash(key));
        var stored = Encoding.ASCII.GetBytes(storedHash);
        return CryptographicOperations.FixedTimeEquals(given, stored);
    }

    /// <summary>
    /// Deixa o banco igual à configuração: cria e atualiza quem está nela, desativa quem saiu (sem apagar,
    /// porque os chamados antigos continuam apontando para o cliente).
    /// </summary>
    public static async Task SyncAsync(AppDbContext db, IEnumerable<ClientOptions> configured, CancellationToken ct = default)
    {
        var wanted = configured
            .Where(c => !string.IsNullOrWhiteSpace(c.Code) && !string.IsNullOrWhiteSpace(c.Key))
            .GroupBy(c => c.Code.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);

        var existing = await db.Clients.ToListAsync(ct);
        foreach (var client in existing)
        {
            if (wanted.Remove(client.Code, out var option))
            {
                client.Name = string.IsNullOrWhiteSpace(option.Name) ? client.Code : option.Name.Trim();
                client.KeyHash = Hash(option.Key);
                client.Active = true;
            }
            else client.Active = false;
        }

        foreach (var (code, option) in wanted)
            db.Clients.Add(new Client
            {
                Code = code,
                Name = string.IsNullOrWhiteSpace(option.Name) ? code : option.Name.Trim(),
                KeyHash = Hash(option.Key)
            });

        await db.SaveChangesAsync(ct);
    }
}
