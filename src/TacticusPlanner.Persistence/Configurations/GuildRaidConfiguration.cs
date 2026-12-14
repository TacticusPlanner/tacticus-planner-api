using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Persistence.Configurations;

public sealed class GuildRaidSyncStateConfiguration : IEntityTypeConfiguration<GuildRaidSyncState>
{
    public void Configure(EntityTypeBuilder<GuildRaidSyncState> builder)
    {
        builder.ToTable("guild_raid_sync_states");
        builder.HasKey(entity => entity.GuildId);
        builder.Property(entity => entity.GuildId).HasVogenConversion().ValueGeneratedNever();
        builder.Property(entity => entity.State).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(entity => entity.ObservedAt);
        builder.Property(entity => entity.LastAttemptedAt).IsRequired();
        builder.Property(entity => entity.EndedSeasonNumber);
        builder.Property(entity => entity.EndedSeasonAttemptedAt);
        builder.Property(entity => entity.EndedSeasonNotFoundCount).IsRequired();
        builder.Property(entity => entity.HistoryFloor);
        builder.Property(entity => entity.HistoryMissSeason);
        builder.Property(entity => entity.HistoryMissCount).IsRequired();
        builder.Property(entity => entity.ActiveSeasonId)
            .HasConversion(
                id => id.HasValue ? id.Value.Value : (Guid?)null,
                value => value.HasValue ? GuildRaidSeasonId.From(value.Value) : (GuildRaidSeasonId?)null);
        builder.Property(entity => entity.CreatedAt).IsRequired();
        builder.Property(entity => entity.UpdatedAt).IsRequired();
        builder.HasOne(entity => entity.Guild).WithOne()
            .HasForeignKey<GuildRaidSyncState>(entity => entity.GuildId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(entity => entity.ActiveSeason).WithMany()
            .HasForeignKey(entity => entity.ActiveSeasonId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class GuildRaidSeasonConfiguration : IEntityTypeConfiguration<GuildRaidSeason>
{
    public void Configure(EntityTypeBuilder<GuildRaidSeason> builder)
    {
        builder.ToTable("guild_raid_seasons");
        builder.HasKey(entity => entity.Id);
        builder.Property(entity => entity.Id).HasVogenConversion().ValueGeneratedNever();
        builder.Property(entity => entity.GuildId).HasVogenConversion().IsRequired();
        builder.Property(entity => entity.SeasonNumber).IsRequired();
        builder.Property(entity => entity.SeasonConfigId).HasMaxLength(128).IsRequired();
        builder.Property(entity => entity.ObservedAt).IsRequired();
        builder.Property(entity => entity.FinalizedAt);
        builder.Property(entity => entity.Detail).HasConversion<string>().HasMaxLength(32).IsRequired()
            .HasDefaultValue(GuildRaidSeasonDetail.Full);
        builder.Property(entity => entity.Source).HasConversion<string>().HasMaxLength(32).IsRequired()
            .HasDefaultValue(GuildRaidSeasonSource.Observed);
        // jsonb through a converter, not an owned JSON collection, so a summariser can set it with ExecuteUpdate.
        builder.Property(entity => entity.SummaryLoops)
            .HasColumnType("jsonb")
            .HasConversion(
                loops => loops == null ? null : JsonSerializer.Serialize(loops, RaidSettingsJson.Options),
                json => json == null ? null : JsonSerializer.Deserialize<List<GuildRaidSeasonLoop>>(json, RaidSettingsJson.Options),
                new ValueComparer<IReadOnlyList<GuildRaidSeasonLoop>?>(
                    (left, right) => (left == null && right == null) || (left != null && right != null && left.SequenceEqual(right)),
                    loops => loops == null ? 0 : loops.Aggregate(0, (hash, loop) => HashCode.Combine(hash, loop)),
                    loops => loops == null ? null : loops.ToList()));
        builder.Property(entity => entity.CreatedAt).IsRequired();
        builder.Property(entity => entity.UpdatedAt).IsRequired();
        builder.HasIndex(entity => new { entity.GuildId, entity.SeasonNumber }).IsUnique();
        builder.HasOne(entity => entity.Guild).WithMany()
            .HasForeignKey(entity => entity.GuildId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class GuildRaidAttackConfiguration : IEntityTypeConfiguration<GuildRaidAttack>
{
    public void Configure(EntityTypeBuilder<GuildRaidAttack> builder)
    {
        builder.ToTable("guild_raid_attacks");
        builder.HasKey(entity => entity.Id);
        builder.Property(entity => entity.Id).HasVogenConversion().ValueGeneratedNever();
        builder.Property(entity => entity.GuildRaidSeasonId).HasVogenConversion().IsRequired();
        builder.Property(entity => entity.ContentHash).HasMaxLength(64).IsRequired();
        builder.Property(entity => entity.TacticusUserIdHash)
            .HasConversion(hash => hash.Value, value => TacticusUserIdHash.From(value))
            .HasMaxLength(32)
            .IsRequired();
        builder.Property(entity => entity.TacticusUserIdSuffix).HasMaxLength(4);
        builder.Property(entity => entity.EncounterType).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(entity => entity.UnitSetId).HasMaxLength(128).IsRequired();
        builder.Property(entity => entity.Difficulty).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(entity => entity.DamageType).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(entity => entity.CompletedAt).IsRequired();
        // Read whole with its attack, never queried inside; add a GIN index if unit-level queries appear.
        builder.OwnsMany(entity => entity.Units, units =>
        {
            units.ToJson("units");
            units.Property(unit => unit.Kind).HasConversion<string>();
        });
        builder.HasIndex(entity => new { entity.GuildRaidSeasonId, entity.ContentHash }).IsUnique();
        builder.HasIndex(entity => new
        {
            entity.GuildRaidSeasonId,
            entity.TacticusUserIdHash,
            entity.CompletedAt,
        });
        builder.HasOne(entity => entity.Season).WithMany(entity => entity.Attacks)
            .HasForeignKey(entity => entity.GuildRaidSeasonId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class GuildRaidSeasonSummaryRowConfiguration : IEntityTypeConfiguration<GuildRaidSeasonSummaryRow>
{
    public void Configure(EntityTypeBuilder<GuildRaidSeasonSummaryRow> builder)
    {
        builder.ToTable("guild_raid_season_summaries");
        builder.HasKey(entity => entity.Id);
        builder.Property(entity => entity.Id).HasVogenConversion().ValueGeneratedNever();
        builder.Property(entity => entity.GuildRaidSeasonId).HasVogenConversion().IsRequired();
        builder.Property(entity => entity.TacticusUserIdHash)
            .HasConversion(hash => hash.Value, value => TacticusUserIdHash.From(value))
            .HasMaxLength(32)
            .IsRequired();
        builder.Property(entity => entity.TacticusUserIdSuffix).HasMaxLength(4);
        builder.Property(entity => entity.Difficulty).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(entity => entity.EncounterType).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(entity => entity.UnitSetId).HasMaxLength(128).IsRequired();
        builder.Property(entity => entity.BossId).HasMaxLength(128);
        builder.Property(entity => entity.DamageType).HasConversion<string>().HasMaxLength(32).IsRequired();
        // Compact text rather than jsonb objects: the units are most of a row (design decision 1).
        builder.Property(entity => entity.BestTeam).HasMaxLength(1024).IsRequired();
        // Rows are read and deleted by season only. A season's rows are written once, in the transaction that flips
        // it to Summary or inserts it, so no unique index guards them.
        builder.HasIndex(entity => entity.GuildRaidSeasonId);
        builder.HasOne(entity => entity.Season).WithMany(entity => entity.SummaryRows)
            .HasForeignKey(entity => entity.GuildRaidSeasonId).OnDelete(DeleteBehavior.Cascade);
    }
}
