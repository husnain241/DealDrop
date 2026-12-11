using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Orders;
using DealDrop.Domain.Payments;
using DealDrop.Domain.Reservations;
using DealDrop.Domain.Waitlist;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

namespace DealDrop.Infrastructure.Persistence;

public sealed class DealDropDbContext(DbContextOptions<DealDropDbContext> options)
    : IdentityDbContext<DealDropUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Deal> Deals => Set<Deal>();
    public DbSet<DealInventory> DealInventories => Set<DealInventory>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<WaitlistEntry> WaitlistEntries => Set<WaitlistEntry>();
    public DbSet<PaymentAttempt> PaymentAttempts => Set<PaymentAttempt>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<StockLedgerEntry> StockLedgerEntries => Set<StockLedgerEntry>();
    public DbSet<ReservationStatusHistory> ReservationStatusHistories => Set<ReservationStatusHistory>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        // Entity configurations define lookup indexes, with existing key indexes covering other foreign keys.
        configurationBuilder.Conventions.Remove(typeof(ForeignKeyIndexConvention));
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema("public");
        builder.ApplyConfigurationsFromAssembly(typeof(DealDropDbContext).Assembly);
    }
}
