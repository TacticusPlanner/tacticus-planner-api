## ADDED Requirements

### Requirement: Seasons carry their dates

Every entry of the summary's `seasons` SHALL carry `startsAt` and `endsAt`, as UTC instants. The tokens read's `seasons` SHALL carry the same values (see `guild-raid-tokens`). They SHALL be computed from the catalog's `guild-raid-season` event definition, not from upstream data:

- `startsAt` = `recurrence.anchorUtc` + (season − `config.seasonNumberAtAnchor`) × `recurrence.intervalDays` days
- `endsAt` = `startsAt` + `recurrence.durationDays` days

The rule SHALL apply to any season number, before or after the anchor. With the catalog as shipped, the values are anchor 2026-10-21T10:00Z, season 112 at the anchor, a 14-day interval and a 13-day duration. Both SHALL be null when the catalog has no such definition, or when its recurrence is not `Fixed` or lacks one of these values. Nothing is stored: a catalog change to the definition moves every season's dates on the next read.

Assumption: raid seasons have kept a fixed 14-day cadence, so the dates projected back from the anchor match the in-game ones.

#### Scenario: Live season

- **WHEN** a caller reads a summary whose `seasons` lists 115
- **THEN** season 115 has `startsAt` 2026-10-21T10:00Z + 3 × 14 days = 2026-12-02T10:00Z and `endsAt` 2026-12-15T10:00Z

#### Scenario: Before the anchor

- **WHEN** a caller reads a summary whose `seasons` lists 110
- **THEN** season 110 has `startsAt` 2026-10-21T10:00Z − 2 × 14 days = 2026-09-23T10:00Z

#### Scenario: Catalog cannot place seasons

- **GIVEN** a catalog without the `guild-raid-season` definition
- **WHEN** a caller reads the summary
- **THEN** every entry of `seasons` has `startsAt` and `endsAt` null, and the read still answers 200
