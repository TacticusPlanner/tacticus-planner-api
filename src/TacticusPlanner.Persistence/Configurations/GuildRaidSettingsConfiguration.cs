using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TacticusPlanner.Domain.GuildRaids;

namespace TacticusPlanner.Persistence.Configurations;

public sealed class GuildRaidSettingsConfiguration : IEntityTypeConfiguration<GuildRaidSettings>
{
    private static readonly JsonSerializerOptions BossesJson = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<GuildRaidSettings> builder)
    {
        builder.ToTable("guild_raid_settings");
        builder.HasKey(entity => entity.GuildId);
        builder.Property(entity => entity.GuildId).HasVogenConversion().ValueGeneratedNever();
        builder.Property(entity => entity.Revision).IsConcurrencyToken();
        builder.Property(entity => entity.FirstPageLeaders).HasMaxLength(32).IsRequired();
        builder.Property(entity => entity.FirstPageMembers).HasMaxLength(32).IsRequired();
        // The defaults match the API's for a guild without a row: Officers see every page, Members all but Overview.
        builder.Property(entity => entity.HiddenPagesOfficers).HasColumnType("text[]").HasDefaultValueSql("'{}'").IsRequired();
        builder.Property(entity => entity.HiddenPagesMembers).HasColumnType("text[]").HasDefaultValueSql("'{Overview}'").IsRequired();
        // Defaults for the rows stored before these columns; a save always writes both.
        builder.Property(entity => entity.TeamMinimumPlayers).HasDefaultValueSql("3");
        builder.Property(entity => entity.ShowNames).HasDefaultValue(false);
        // A plain value converter, not an owned JSON collection: null (the automatic pick) and a list must stay apart.
        builder.Property(entity => entity.FilterBosses)
            .HasColumnType("jsonb")
            .HasConversion(
                bosses => bosses == null ? null : JsonSerializer.Serialize(bosses, BossesJson),
                json => json == null ? null : JsonSerializer.Deserialize<List<GuildRaidSettingsBossPick>>(json, BossesJson),
                new ValueComparer<IReadOnlyList<GuildRaidSettingsBossPick>?>(
                    (left, right) => left == null ? right == null : right != null && left.SequenceEqual(right),
                    bosses => bosses == null ? 0 : bosses.Aggregate(0, (hash, pick) => HashCode.Combine(hash, pick)),
                    bosses => bosses == null ? null : bosses.ToList()));
        builder.Property(entity => entity.FilterEncounters).HasMaxLength(32).IsRequired();
        builder.Property(entity => entity.FilterDamage).HasMaxLength(32).IsRequired();
        builder.Property(entity => entity.FilterKills).HasMaxLength(32).IsRequired();
        builder.Property(entity => entity.UpdatedByPlayerId)
            .HasConversion(
                id => id.HasValue ? id.Value.Value : (Guid?)null,
                value => value.HasValue ? Domain.Guilds.GuildPlayerId.From(value.Value) : null);
        builder.Property(entity => entity.CreatedAt).IsRequired();
        builder.Property(entity => entity.UpdatedAt).IsRequired();
        builder.HasOne(entity => entity.Guild).WithOne()
            .HasForeignKey<GuildRaidSettings>(entity => entity.GuildId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(entity => entity.UpdatedByPlayer).WithMany()
            .HasForeignKey(entity => entity.UpdatedByPlayerId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class GuildRaidModifierConfiguration : IEntityTypeConfiguration<GuildRaidModifier>
{
    public void Configure(EntityTypeBuilder<GuildRaidModifier> builder)
    {
        builder.ToTable("guild_raid_modifiers");
        // The encounter's position in the season is the key: one text per guild, season and encounter.
        builder.HasKey(entity => new
        {
            entity.GuildId,
            entity.SeasonNumber,
            entity.Difficulty,
            entity.Set,
            entity.EncounterIndex,
        });
        builder.Property(entity => entity.GuildId).HasVogenConversion().ValueGeneratedNever();
        builder.Property(entity => entity.Difficulty).HasConversion<string>().HasMaxLength(32);
        builder.Property(entity => entity.Text).HasMaxLength(GuildRaidModifier.MaxTextLength).IsRequired();
        builder.Property(entity => entity.CreatedAt).IsRequired();
        builder.Property(entity => entity.UpdatedAt).IsRequired();
        builder.HasOne(entity => entity.Guild).WithMany()
            .HasForeignKey(entity => entity.GuildId).OnDelete(DeleteBehavior.Cascade);
    }
}
