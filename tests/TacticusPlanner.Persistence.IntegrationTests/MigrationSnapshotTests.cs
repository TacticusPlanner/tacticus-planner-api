using Microsoft.EntityFrameworkCore;
using Xunit;

namespace TacticusPlanner.Persistence.IntegrationTests;

/// <summary>The committed migrations describe the current model. Needs no database: EF compares the model
/// snapshot with the model the configuration builds.</summary>
public sealed class MigrationSnapshotTests
{
    /// <summary>Fails when a model change has no migration, or a migration was generated against a stale
    /// snapshot (a rebase that kept the other branch's snapshot). Production startup refuses pending model
    /// changes, so this would otherwise first fail on deploy. Fix: <c>dotnet ef migrations add</c> on top of
    /// current main (see AGENTS.md "Database Migrations").</summary>
    [Fact]
    public void TheModelHasNoChangesMissingAMigration()
    {
        var options = new DbContextOptionsBuilder<PlannerDbContext>()
            .UseNpgsql()
            .UseSnakeCaseNamingConvention()
            .Options;
        using var db = new PlannerDbContext(
            options,
            new PostgresTestDatabase.PassthroughEncryption(),
            new PostgresTestDatabase.StaticProfile(null));

        Assert.False(db.Database.HasPendingModelChanges(), "The model has changes no migration records. Run `dotnet ef migrations add <Name> --project src/TacticusPlanner.Persistence --startup-project src/TacticusPlanner.Api` on top of current main.");
    }
}
