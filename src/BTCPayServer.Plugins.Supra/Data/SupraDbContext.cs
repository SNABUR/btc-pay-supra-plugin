using BTCPayServer.Abstractions.Contracts;
using Microsoft.EntityFrameworkCore;

namespace BTCPayServer.Plugins.Supra.Data;

[PluginDatabase("Supra_Migrations")]
public class SupraDbContext(DbContextOptions<SupraDbContext> options)
    : BasePluginDbContext<SupraDbContext>(options)
{
    public SupraDbContext() : this(new DbContextOptions<SupraDbContext>()) { }

    public DbSet<SupraAddress> Addresses { get; set; }
    public DbSet<SupraStoreSettings> Settings { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("SupraPlugin");
        modelBuilder.Entity<SupraAddress>()
            .HasIndex(a => new { a.StoreId, a.Address }).IsUnique();
        modelBuilder.Entity<SupraAddress>()
            .HasIndex(a => new { a.StoreId, a.InvoiceId })
            .IsUnique()
            .HasFilter("\"InvoiceId\" IS NOT NULL");
        // Two transactions must not claim the same free address in the same instant.
        modelBuilder.Entity<SupraAddress>().Property(a => a.InvoiceId).IsConcurrencyToken();
        modelBuilder.Entity<SupraStoreSettings>().HasKey(s => s.StoreId);
    }
}
