using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TacticusPlanner.Domain.PlayerData;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Persistence.Configurations;

public sealed class LinkSyncStateConfiguration : IEntityTypeConfiguration<LinkSyncState>
{
    public void Configure(EntityTypeBuilder<LinkSyncState> builder)
    {
        builder.ToTable("link_sync_states");
        builder.HasKey(entity => entity.Id);

        builder.Property(entity => entity.Id)
            .HasVogenConversion()
            .ValueGeneratedNever();

        builder.Property(entity => entity.Revision).IsConcurrencyToken();
        builder.Property(entity => entity.Source).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(entity => entity.LinkVersion).HasMaxLength(32);
        builder.Property(entity => entity.CreatedAt).IsRequired();
        builder.Property(entity => entity.UpdatedAt).IsRequired();

        builder.OwnsMany(entity => entity.Sections, section =>
        {
            section.ToJson("sections");
            section.Property(record => record.Name).HasConversion<string>();
        });

        // Deleted with its profile, so the account purge removes it.
        builder
            .HasOne<Profile>()
            .WithOne()
            .HasForeignKey<LinkSyncState>(entity => entity.Id)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
