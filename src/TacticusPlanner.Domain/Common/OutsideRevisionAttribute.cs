namespace TacticusPlanner.Domain.Common;

/// <summary>
/// Marks a property of an <see cref="IRevisionedEntity"/> that a background writer keeps up to date and the player
/// never edits: a save that changes only such properties leaves the revision as it is, so an editor the player has
/// open does not go stale.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class OutsideRevisionAttribute : Attribute;
