using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TacticusPlanner.Domain.ShareLinks;

namespace TacticusPlanner.Persistence.Configurations;

/// <summary>
/// Read-only share links (<c>share-links</c>): one per profile and kind, found by the token's hash. The token
/// column is encrypted by <see cref="PlannerDbContext"/>; the kind is stored by name so a new kind needs no
/// migration.
/// </summary>
public sealed class ShareLinkConfiguration : IEntityTypeConfiguration<ShareLink>
{
    public void Configure(EntityTypeBuilder<ShareLink> builder)
    {
        builder.ToTable("share_links");
        builder.HasKey(entity => entity.Id);

        builder.Property(entity => entity.Id)
            .HasVogenConversion()
            .ValueGeneratedNever();
        builder.Property(entity => entity.ProfileId)
            .HasVogenConversion()
            .IsRequired();
        builder.Property(entity => entity.Kind).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(entity => entity.Token).IsRequired();
        builder.Property(entity => entity.TokenHash)
            .HasConversion(hash => hash.Value, value => ShareLinkTokenHash.From(value))
            .HasMaxLength(ShareLinkTokenHash.Length)
            .IsRequired();
        builder.Property(entity => entity.IssuedAt).IsRequired();
        builder.Property(entity => entity.CreatedAt).IsRequired();
        builder.Property(entity => entity.UpdatedAt).IsRequired();

        builder.HasIndex(entity => new { entity.ProfileId, entity.Kind })
            .IsUnique()
            .HasDatabaseName("ux_share_links_profile_id_kind");
        builder.HasIndex(entity => entity.TokenHash)
            .IsUnique()
            .HasDatabaseName("ux_share_links_token_hash");

        builder
            .HasOne(entity => entity.Profile)
            .WithMany()
            .HasForeignKey(entity => entity.ProfileId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
