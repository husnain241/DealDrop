using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DealDrop.Infrastructure.Persistence.Configurations;

internal sealed class DealInventoryConfiguration : IEntityTypeConfiguration<DealInventory>
{
    public void Configure(EntityTypeBuilder<DealInventory> builder)
    {
        builder.ToTable("deal_inventory", table =>
        {
            table.HasCheckConstraint("ck_deal_inventory_nonnegative",
                "total_stock >= 0 AND available_stock >= 0 AND held_stock >= 0 AND sold_stock >= 0");
            table.HasCheckConstraint("ck_deal_inventory_balance",
                "total_stock = available_stock::bigint + held_stock + sold_stock");
        });
        builder.HasKey(inventory => inventory.DealId).HasName("pk_deal_inventory");

        builder.Property(inventory => inventory.DealId).HasColumnName("deal_id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(inventory => inventory.TotalStock).HasColumnName("total_stock").IsRequired();
        builder.Property(inventory => inventory.AvailableStock).HasColumnName("available_stock").IsRequired();
        builder.Property(inventory => inventory.HeldStock).HasColumnName("held_stock").IsRequired();
        builder.Property(inventory => inventory.SoldStock).HasColumnName("sold_stock").IsRequired();
        builder.Property(inventory => inventory.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz").IsRequired();

        builder.HasOne<Deal>().WithOne().HasForeignKey<DealInventory>(inventory => inventory.DealId)
            .HasConstraintName("fk_deal_inventory_deals").OnDelete(DeleteBehavior.Restrict);
    }
}
