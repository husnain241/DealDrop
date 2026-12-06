using DealDrop.Domain.Deals;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DealDrop.Infrastructure.Persistence.Configurations;

internal sealed class DealConfiguration : IEntityTypeConfiguration<Deal>
{
    public void Configure(EntityTypeBuilder<Deal> builder)
    {
        builder.ToTable("deals", table =>
        {
            table.HasCheckConstraint("ck_deals_prices",
                "deal_price > 0 AND deal_price < original_price AND original_price <> 'NaN'::numeric");
            table.HasCheckConstraint("ck_deals_currency", """currency COLLATE "C" ~ '^[A-Z]{3}$'""");
            table.HasCheckConstraint("ck_deals_period", "end_at > go_live_at");
            table.HasCheckConstraint("ck_deals_limits", "customer_limit > 0 AND hold_duration_seconds > 0");
            table.HasCheckConstraint("ck_deals_status", "status IN ('Draft', 'Scheduled', 'Live', 'SoldOut', 'Ended')");
        });
        builder.HasKey(deal => deal.Id).HasName("pk_deals");

        builder.Property(deal => deal.Id).HasColumnName("id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(deal => deal.CreatedByUserId).HasColumnName("created_by_user_id").HasColumnType("uuid");
        builder.Property(deal => deal.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        builder.Property(deal => deal.Description).HasColumnName("description").IsRequired();
        builder.Property(deal => deal.ImageUrl).HasColumnName("image_url").IsRequired();
        builder.Property(deal => deal.OriginalPrice).HasColumnName("original_price").HasPrecision(18, 2).IsRequired();
        builder.Property(deal => deal.DealPrice).HasColumnName("deal_price").HasPrecision(18, 2).IsRequired();
        builder.Property(deal => deal.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
        builder.Property(deal => deal.GoLiveAt).HasColumnName("go_live_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(deal => deal.EndAt).HasColumnName("end_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(deal => deal.CustomerLimit).HasColumnName("customer_limit").IsRequired();
        builder.Property(deal => deal.HoldDurationSeconds).HasColumnName("hold_duration_seconds").IsRequired();
        builder.Property(deal => deal.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(deal => deal.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(deal => deal.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz").IsRequired();

        builder.HasOne<DealDropUser>().WithMany().HasForeignKey(deal => deal.CreatedByUserId)
            .HasConstraintName("fk_deals_creator").OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(deal => deal.CreatedByUserId).HasDatabaseName("ix_deals_creator");
        builder.HasIndex(deal => new { deal.Status, deal.GoLiveAt }).HasDatabaseName("ix_deals_status_go_live_at");
        builder.HasIndex(deal => new { deal.Status, deal.EndAt }).HasDatabaseName("ix_deals_status_end_at");
    }
}
