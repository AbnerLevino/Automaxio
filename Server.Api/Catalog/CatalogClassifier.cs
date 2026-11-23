using AutomationPlatform.Server.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace AutomationPlatform.Server.Api.Catalog;

/// <summary>Aplica o catálogo a um chamado: modelo, categoria e situação do driver.</summary>
public static class CatalogClassifier
{
    /// <returns>true = algo mudou.</returns>
    public static bool Apply(Ticket ticket, PrinterCatalog catalog)
    {
        var c = catalog.Classify(ticket.PrinterName, ticket.DriverName, ticket.DriverVersion);
        var before = (ticket.PrinterBrand, ticket.PrinterModel, ticket.PrinterCategory, ticket.OnlySantaCatarina, ticket.ApprovedDriverVersion, ticket.DriverStatus);

        ticket.PrinterBrand = c.Model?.Brand;
        ticket.PrinterModel = c.Model?.Model;
        ticket.PrinterCategory = c.Model?.Category;
        ticket.OnlySantaCatarina = c.Model?.OnlySantaCatarina ?? false;
        ticket.ApprovedDriverVersion = c.Model?.ApprovedVersion;
        ticket.DriverStatus = c.DriverStatus;

        return before != (ticket.PrinterBrand, ticket.PrinterModel, ticket.PrinterCategory, ticket.OnlySantaCatarina, ticket.ApprovedDriverVersion, ticket.DriverStatus);
    }

    /// <summary>
    /// Reclassifica todos os chamados com o catálogo atual (chamado ao iniciar o servidor): quando o suporte informa
    /// uma versão homologada ou corrige um padrão de reconhecimento, os chamados antigos passam a refletir isso.
    /// </summary>
    public static async Task<int> ReclassifyAllAsync(AppDbContext db, PrinterCatalog catalog, CancellationToken ct = default)
    {
        var changed = 0;
        foreach (var ticket in await db.Tickets.ToListAsync(ct))
            if (Apply(ticket, catalog)) changed++;
        if (changed > 0) await db.SaveChangesAsync(ct);
        return changed;
    }
}
