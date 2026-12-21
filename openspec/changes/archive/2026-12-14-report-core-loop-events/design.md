## Context

The API reports events through `IProductAnalytics`, one typed method per event that takes only the analytics id, so no call site can attach personal data. The new events need properties, and a property bag would undo that guarantee.

## Decisions

- **Typed event records, not a property bag.** `IProductAnalytics.Report(analyticsId, ProductEvent)` takes a `ProductEvent`, an abstract record whose constructor is `private protected`, so every event is one of the sealed records in `ProductEvents.cs`. A unit test checks that each record's constructor takes only enums and booleans. Counts and durations are bucketed before they reach an event.
- **Report after commit, never on the failure path of the operation itself.** Events are reported once the transaction has committed (or, for a rejected key, once the rejection is known), through `ProductEventReporter`, which wraps each call in `ProductAnalyticsReporter.TryReport`.
- **Setup completion is a transition, reported where it happens.** Setup is complete once the account has a Tacticus key and a chosen name (the client's `isAccountSetupComplete`). The name step reports it when the account already had a key; the key step (settings or V1 import) reports it when the account already had a name.
- **Only the first successful sync.** Syncs run on every visit; reporting each would cost far more events than it answers. The first success (no stored snapshot before) and every failure are reported.
- **Projects have no Completed status.** "Finished or dropped" is read from `project_archived` / `project_deleted` with `goals_completed` (`none`, `some`, `all`).
- **Not reported:** the Default project's creation, goals deleted together with their project (counted on `project_deleted`), goals and projects created by V1 import, and key refusals during goal or roster flows other than a sync.

## Risks / Trade-offs

- `is_first` for goals is "the account held no active, paused or completed goal", read from the per-type goal count creation already makes (no extra round trip), so a player who archived or deleted every goal gets a second `is_first`. Rare, and cheaper than a stored flag.
