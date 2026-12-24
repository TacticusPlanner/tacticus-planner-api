using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using TacticusPlanner.Domain.Common;

namespace TacticusPlanner.Persistence.Interceptors;

public sealed class EntityMetadataInterceptor(TimeProvider timeProvider)
    : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result
    )
    {
        UpdateEntities(eventData.Context);

        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default
    )
    {
        UpdateEntities(eventData.Context);

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void UpdateEntities(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();

        var ownedChanges = TouchOwnersOfChangedOwnedEntities(context);

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            // Read before UpdatedAt is set below, so only the writer's own changes count.
            var revisionChange = entry.State == EntityState.Added
                || ChangesRevisionedValues(entry, ownedChanges);

            if (entry.Entity is BaseEntity entity)
            {
                if (entry.State == EntityState.Added)
                {
                    entity.CreatedAt = now;
                }

                entity.UpdatedAt = now;
            }

            if (entry.Entity is IRevisionedEntity revisionedEntity && revisionChange)
            {
                revisionedEntity.Revision = entry.State == EntityState.Added
                    ? 1
                    : revisionedEntity.Revision + 1;
            }
        }
    }

    /// <summary>
    /// Whether a modified entry changes anything its revision guards. False only when every change is marked
    /// <see cref="OutsideRevisionAttribute"/> (a background sync's values): its changed properties, and the owned
    /// values it holds through such a property. An entry touched by hand with nothing else changed (only
    /// <c>UpdatedAt</c> marked) is a revision.
    /// </summary>
    private static bool ChangesRevisionedValues(EntityEntry entry, OwnedChanges owned)
    {
        if (owned.Revisioned.Contains(entry.Entity))
        {
            return true;
        }

        var changed = entry.Properties
            .Where(property => property.IsModified
                && property.Metadata.Name is not (nameof(BaseEntity.UpdatedAt) or nameof(IRevisionedEntity.Revision)))
            .ToArray();
        return changed.Length == 0
            ? !owned.OutsideRevision.Contains(entry.Entity)
            : changed.Any(property =>
                property.Metadata.PropertyInfo?.IsDefined(typeof(OutsideRevisionAttribute), inherit: true) != true);
    }

    /// <summary>Root owners of changed owned values: those whose change counts for their revision, and those changed
    /// only through a navigation marked <see cref="OutsideRevisionAttribute"/> (an owner can be in both).</summary>
    private sealed record OwnedChanges(HashSet<object> Revisioned, HashSet<object> OutsideRevision);

    /// <summary>
    /// A change to an owned entity (a JSON column such as a plan's entries or a goal's target) leaves its owner
    /// row Unchanged, so the loop above would skip the owner's <c>UpdatedAt</c> and revision bump. Marks the
    /// root owner of every added, modified or deleted owned entity as modified, so a jsonb-only change is a real
    /// revision without each writer touching the row by hand. A change through a navigation marked
    /// <see cref="OutsideRevisionAttribute"/> touches <c>UpdatedAt</c> but not the revision.
    /// </summary>
    private static OwnedChanges TouchOwnersOfChangedOwnedEntities(DbContext context)
    {
        var changes = new OwnedChanges(
            new HashSet<object>(ReferenceEqualityComparer.Instance),
            new HashSet<object>(ReferenceEqualityComparer.Instance));
        var entries = context.ChangeTracker.Entries().ToArray();
        var changedOwned = entries
            .Where(entry => entry.Metadata.IsOwned()
                && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToArray();

        foreach (var owned in changedOwned)
        {
            if (FindRootOwner(entries, owned) is not ({ } owner, var navigation))
            {
                continue;
            }

            var outside = navigation?.PropertyInfo?.IsDefined(typeof(OutsideRevisionAttribute), inherit: true) == true;
            (outside ? changes.OutsideRevision : changes.Revisioned).Add(owner.Entity);

            if (owner.State != EntityState.Unchanged)
            {
                continue;
            }

            if (owner.Entity is BaseEntity)
            {
                owner.Property(nameof(BaseEntity.UpdatedAt)).IsModified = true;
            }
            else if (owner.Entity is IRevisionedEntity)
            {
                owner.Property(nameof(IRevisionedEntity.Revision)).IsModified = true;
            }
        }

        return changes;
    }

    /// <summary>Follows the ownership chain up to the first non-owned entry, matching each owner by key, and returns
    /// it with its navigation to the chain (the root owner's property that holds the owned value).</summary>
    private static (EntityEntry Owner, INavigation? Navigation)? FindRootOwner(
        IReadOnlyList<EntityEntry> entries, EntityEntry owned)
    {
        var current = owned;
        INavigation? navigation = null;
        while (current.Metadata.IsOwned())
        {
            var ownership = current.Metadata.FindOwnership();
            if (ownership is null)
            {
                return null;
            }

            var keyValues = ownership.Properties
                .Select(property => current.Property(property.Name).CurrentValue
                    ?? current.Property(property.Name).OriginalValue)
                .ToArray();
            var principalKey = ownership.PrincipalKey.Properties;
            var owner = entries
                .FirstOrDefault(entry => entry.Metadata == ownership.PrincipalEntityType
                    && principalKey.Select((property, index) =>
                            Equals(entry.Property(property.Name).CurrentValue, keyValues[index]))
                        .All(match => match));
            if (owner is null)
            {
                return null;
            }

            navigation = ownership.PrincipalToDependent;
            current = owner;
        }

        return (current, navigation);
    }
}
