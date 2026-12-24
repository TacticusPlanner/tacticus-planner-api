using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TacticusPlanner.Domain.ConnectedApps;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Persistence.Configurations;

/// <summary>AI apps players connected (<c>connected-apps</c>), found by the hash of the app's key.</summary>
public sealed class AppConnectionConfiguration : IEntityTypeConfiguration<AppConnection>
{
    public void Configure(EntityTypeBuilder<AppConnection> builder)
    {
        builder.ToTable("app_connections");
        builder.HasKey(entity => entity.Id);

        builder.Property(entity => entity.Id).HasVogenConversion().ValueGeneratedNever();
        builder.Property(entity => entity.ProfileId).HasVogenConversion().IsRequired();
        builder.Property(entity => entity.AppId).HasMaxLength(64).IsRequired();
        builder.Property(entity => entity.KeyHash).HasMaxLength(AppConnection.KeyHashLength).IsRequired();
        builder.Property(entity => entity.LastUsedAt).IsRequired();
        builder.Property(entity => entity.CreatedAt).IsRequired();
        builder.Property(entity => entity.UpdatedAt).IsRequired();

        builder.HasIndex(entity => entity.KeyHash)
            .IsUnique()
            .HasDatabaseName("ux_app_connections_key_hash");
        builder.HasIndex(entity => entity.ProfileId)
            .HasDatabaseName("ix_app_connections_profile_id");

        builder
            .HasOne<Profile>()
            .WithMany()
            .HasForeignKey(entity => entity.ProfileId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
