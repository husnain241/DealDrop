using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DealDrop.Infrastructure.Persistence.Configurations;

internal sealed class DealDropUserConfiguration : IEntityTypeConfiguration<DealDropUser>
{
    public void Configure(EntityTypeBuilder<DealDropUser> builder)
    {
        builder.ToTable("users");
        builder.HasKey(user => user.Id).HasName("pk_users");

        builder.Property(user => user.Id).HasColumnName("id").HasColumnType("uuid");
        builder.Property(user => user.Email).HasColumnName("email").HasMaxLength(256).IsRequired();
        builder.Property(user => user.NormalizedEmail).HasColumnName("normalized_email").HasMaxLength(256).IsRequired();
        builder.Property(user => user.UserName).HasColumnName("user_name").HasMaxLength(256).IsRequired();
        builder.Property(user => user.NormalizedUserName).HasColumnName("normalized_user_name").HasMaxLength(256).IsRequired();
        builder.Property(user => user.PasswordHash).HasColumnName("password_hash").IsRequired();
        builder.Property(user => user.FullName).HasColumnName("full_name").IsRequired();
        builder.Property(user => user.IsActive).HasColumnName("is_active").IsRequired();
        builder.Property(user => user.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(user => user.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(user => user.DeactivatedAt).HasColumnName("deactivated_at").HasColumnType("timestamptz").IsRequired(false);

        builder.Property(user => user.EmailConfirmed).HasColumnName("email_confirmed").IsRequired();
        builder.Property(user => user.SecurityStamp).HasColumnName("security_stamp").IsRequired(false);
        builder.Property(user => user.ConcurrencyStamp).HasColumnName("concurrency_stamp").IsRequired(false);
        builder.Property(user => user.PhoneNumber).HasColumnName("phone_number").IsRequired(false);
        builder.Property(user => user.PhoneNumberConfirmed).HasColumnName("phone_number_confirmed").IsRequired();
        builder.Property(user => user.TwoFactorEnabled).HasColumnName("two_factor_enabled").IsRequired();
        builder.Property(user => user.LockoutEnd).HasColumnName("lockout_end").HasColumnType("timestamptz").IsRequired(false);
        builder.Property(user => user.LockoutEnabled).HasColumnName("lockout_enabled").IsRequired();
        builder.Property(user => user.AccessFailedCount).HasColumnName("access_failed_count").IsRequired();

        builder.HasIndex(user => user.NormalizedEmail).HasDatabaseName("ux_users_normalized_email").IsUnique();
        builder.HasIndex(user => user.NormalizedUserName).HasDatabaseName("ux_users_normalized_user_name").IsUnique();
    }
}

internal sealed class RoleConfiguration : IEntityTypeConfiguration<IdentityRole<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityRole<Guid>> builder)
    {
        builder.ToTable("roles");
        builder.HasKey(role => role.Id).HasName("pk_roles");

        builder.Property(role => role.Id).HasColumnName("id").HasColumnType("uuid");
        builder.Property(role => role.Name).HasColumnName("name").HasMaxLength(256).IsRequired();
        builder.Property(role => role.NormalizedName).HasColumnName("normalized_name").HasMaxLength(256).IsRequired();
        builder.Property(role => role.ConcurrencyStamp).HasColumnName("concurrency_stamp").IsRequired(false);

        builder.HasIndex(role => role.NormalizedName).HasDatabaseName("ux_roles_normalized_name").IsUnique();
    }
}

internal sealed class UserRoleConfiguration : IEntityTypeConfiguration<IdentityUserRole<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityUserRole<Guid>> builder)
    {
        builder.ToTable("user_roles");
        builder.HasKey(role => new { role.UserId, role.RoleId }).HasName("pk_user_roles");

        builder.Property(role => role.UserId).HasColumnName("user_id").HasColumnType("uuid");
        builder.Property(role => role.RoleId).HasColumnName("role_id").HasColumnType("uuid");

        builder.HasOne<DealDropUser>().WithMany().HasForeignKey(role => role.UserId)
            .HasConstraintName("fk_user_roles_users").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<IdentityRole<Guid>>().WithMany().HasForeignKey(role => role.RoleId)
            .HasConstraintName("fk_user_roles_roles").OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(role => role.UserId).HasDatabaseName("ux_user_roles_user_id").IsUnique();
        builder.HasIndex(role => role.RoleId).HasDatabaseName("ix_user_roles_role_id");
    }
}

internal sealed class UserClaimConfiguration : IEntityTypeConfiguration<IdentityUserClaim<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityUserClaim<Guid>> builder)
    {
        builder.ToTable("user_claims");
        builder.HasKey(claim => claim.Id).HasName("pk_user_claims");

        builder.Property(claim => claim.Id).HasColumnName("id");
        builder.Property(claim => claim.UserId).HasColumnName("user_id").HasColumnType("uuid");
        builder.Property(claim => claim.ClaimType).HasColumnName("claim_type").IsRequired(false);
        builder.Property(claim => claim.ClaimValue).HasColumnName("claim_value").IsRequired(false);

        builder.HasOne<DealDropUser>().WithMany().HasForeignKey(claim => claim.UserId)
            .HasConstraintName("fk_user_claims_users").OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(claim => claim.UserId).HasDatabaseName("ix_user_claims_user_id");
    }
}

internal sealed class RoleClaimConfiguration : IEntityTypeConfiguration<IdentityRoleClaim<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityRoleClaim<Guid>> builder)
    {
        builder.ToTable("role_claims");
        builder.HasKey(claim => claim.Id).HasName("pk_role_claims");

        builder.Property(claim => claim.Id).HasColumnName("id");
        builder.Property(claim => claim.RoleId).HasColumnName("role_id").HasColumnType("uuid");
        builder.Property(claim => claim.ClaimType).HasColumnName("claim_type").IsRequired(false);
        builder.Property(claim => claim.ClaimValue).HasColumnName("claim_value").IsRequired(false);

        builder.HasOne<IdentityRole<Guid>>().WithMany().HasForeignKey(claim => claim.RoleId)
            .HasConstraintName("fk_role_claims_roles").OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(claim => claim.RoleId).HasDatabaseName("ix_role_claims_role_id");
    }
}

internal sealed class UserLoginConfiguration : IEntityTypeConfiguration<IdentityUserLogin<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityUserLogin<Guid>> builder)
    {
        builder.ToTable("user_logins");
        builder.HasKey(login => new { login.LoginProvider, login.ProviderKey }).HasName("pk_user_logins");

        builder.Property(login => login.LoginProvider).HasColumnName("login_provider").HasMaxLength(128).IsRequired();
        builder.Property(login => login.ProviderKey).HasColumnName("provider_key").HasMaxLength(128).IsRequired();
        builder.Property(login => login.ProviderDisplayName).HasColumnName("provider_display_name").IsRequired(false);
        builder.Property(login => login.UserId).HasColumnName("user_id").HasColumnType("uuid");

        builder.HasOne<DealDropUser>().WithMany().HasForeignKey(login => login.UserId)
            .HasConstraintName("fk_user_logins_users").OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(login => login.UserId).HasDatabaseName("ix_user_logins_user_id");
    }
}

internal sealed class UserTokenConfiguration : IEntityTypeConfiguration<IdentityUserToken<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityUserToken<Guid>> builder)
    {
        builder.ToTable("user_tokens");
        builder.HasKey(token => new { token.UserId, token.LoginProvider, token.Name }).HasName("pk_user_tokens");

        builder.Property(token => token.UserId).HasColumnName("user_id").HasColumnType("uuid");
        builder.Property(token => token.LoginProvider).HasColumnName("login_provider").HasMaxLength(128).IsRequired();
        builder.Property(token => token.Name).HasColumnName("name").HasMaxLength(128).IsRequired();
        builder.Property(token => token.Value).HasColumnName("value").IsRequired(false);

        builder.HasOne<DealDropUser>().WithMany().HasForeignKey(token => token.UserId)
            .HasConstraintName("fk_user_tokens_users").OnDelete(DeleteBehavior.Restrict);
    }
}
