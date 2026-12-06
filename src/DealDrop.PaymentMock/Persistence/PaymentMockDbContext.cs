using Microsoft.EntityFrameworkCore;

namespace DealDrop.PaymentMock.Persistence;

public sealed class PaymentMockDbContext(DbContextOptions<PaymentMockDbContext> options) : DbContext(options)
{
    public DbSet<Charge> Charges => Set<Charge>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("public");
        modelBuilder.ApplyConfiguration(new ChargeConfiguration());
    }
}
