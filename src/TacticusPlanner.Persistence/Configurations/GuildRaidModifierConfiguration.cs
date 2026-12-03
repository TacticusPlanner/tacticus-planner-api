using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TacticusPlanner.Domain.GuildRaids;

namespace TacticusPlanner.Persistence.Configurations;

public sealed class GuildRaidModifierConfiguration : IEntityTypeConfiguration<GuildRaidModifier>
{
    public void Configure(EntityTypeBuilder<GuildRaidModifier> builder)
    {
        builder.ToTable("guild_raid_modifiers");
        // The encounter's position in the stored season is the key: one text per season and encounter.
        builder.HasKey(entity => new
        {
            entity.GuildRaidSeasonId,
            entity.Difficulty,
            entity.Set,
            entity.EncounterIndex,
        });
        builder.Property(entity => entity.GuildRaidSeasonId).HasVogenConversion().ValueGeneratedNever();
        builder.Property(entity => entity.Difficulty).HasConversion<string>().HasMaxLength(32);
        builder.Property(entity => entity.UnitSetId).HasMaxLength(128).IsRequired();
        builder.Property(entity => entity.Text).HasMaxLength(GuildRaidModifier.MaxTextLength).IsRequired();
        builder.Property(entity => entity.CreatedAt).IsRequired();
        builder.Property(entity => entity.UpdatedAt).IsRequired();
        builder.HasOne(entity => entity.Season).WithMany()
            .HasForeignKey(entity => entity.GuildRaidSeasonId).OnDelete(DeleteBehavior.Cascade);
    }
}
