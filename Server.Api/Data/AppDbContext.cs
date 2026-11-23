using Microsoft.EntityFrameworkCore;

namespace AutomationPlatform.Server.Api.Data;

/// <summary>
/// O banco do painel. No Entity Framework, o DbContext faz o papel do EntityManager do JPA: cada DbSet é uma tabela,
/// e a estrutura nasce das migrations (pasta Migrations), como no Flyway.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<SupportEvent> SupportEvents => Set<SupportEvent>();
    public DbSet<Client> Clients => Set<Client>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Ticket>(t =>
        {
            t.HasIndex(x => x.ReportId).IsUnique();
            t.HasIndex(x => x.ReceivedAtUtc);
            t.HasIndex(x => new { x.ClientCode, x.MachineName, x.PrinterName });
            t.HasIndex(x => x.SupportStatus);
            // Enums gravados como texto: o arquivo do banco fica legível e não quebra se a ordem dos valores mudar.
            t.Property(x => x.AutomationResult).HasConversion<string>().HasMaxLength(32);
            t.Property(x => x.SupportStatus).HasConversion<string>().HasMaxLength(32);
            t.Property(x => x.ClientCode).HasMaxLength(64);
            t.Property(x => x.MachineName).HasMaxLength(256);
            t.Property(x => x.PrinterName).HasMaxLength(256);
            t.Property(x => x.AssignedTo).HasMaxLength(80);
            t.Property(x => x.PrinterCategory).HasConversion<string>().HasMaxLength(16);
            t.Property(x => x.DriverStatus).HasConversion<string>().HasMaxLength(32);
            t.HasIndex(x => x.PrinterCategory);
            t.HasMany(x => x.Events).WithOne().HasForeignKey(e => e.TicketId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<SupportEvent>(e =>
        {
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.Technician).HasMaxLength(80);
        });

        model.Entity<Client>(c =>
        {
            c.HasKey(x => x.Code);
            c.Property(x => x.Code).HasMaxLength(64);
            c.Property(x => x.Name).HasMaxLength(200);
        });
    }
}
