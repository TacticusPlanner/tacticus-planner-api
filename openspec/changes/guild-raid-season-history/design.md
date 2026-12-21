## Context

See proposal.md for why. The relevant code today:

- **Storage.**
  - `GuildRaidSeason` has a unique `(GuildId, SeasonNumber)` index and cascades from `Guild`.
  - `GuildRaidAttack` cascades from its season.
  - `GuildRaidAttackUnit` rows (about 6 per hit) cascade from their attack.
- **The ended-season read.** `GuildRaidEndedSeasonService` reads `GetGuildRaidBySeasonAsync`, maps entries with `GuildRaidEntryNormalizer.TryBuildPastAttack`, and stores and matches hits. It runs from `GuildRaidStatusService.RunFollowUpsAsync` after a successful refresh, followed by `GuildRosterRefreshService`.
- **The summary.** `GuildRaidSummaryCalculator.Compute` is pure over `GuildRaidAttack`s:
  - The enemy average is the mean damage per position.
  - A player's `pi` is the mean of per-hit ratios.
  - Loops need hit order and HP; comps and top hits need units.
- **Tokens.** `GuildRaidTokensEndpoint` groups battle and bomb counts per player per season in SQL over the newest 12 stored seasons.
- **Rules that constrain the design.**
  - `guild-member-verification` forbids background work. Anything periodic runs inside a refresh.
  - `GuildRaidRefreshCoordinator` already deduplicates per guild within one instance with a `Lazy<Task>` map.

## Goals / Non-Goals

**Goals:**

- One summary builder, used both to summarise stored hits and to summarise a loaded season, so the two can't disagree.
- Figures from summary rows equal to those from hits, for every filter the summary accepts.
- Storage bounded per guild: two seasons of hits and units, plus compact summary rows.

**Non-Goals:**

- "View full season" (fetch, compute, don't store). That's the next change, `guild-raid-full-season-view`.
- Downloading a season to the device, or importing one. That's later.
- Re-summarising when the catalog's boss mapping changes. Summary rows keep the boss id from when they were built.

## Decisions

### 1. Summary row grain and storage

The new entity `GuildRaidSeasonSummaryRow` maps to the table `guild_raid_season_summaries`, with a foreign key to `GuildRaidSeason` that cascades on delete.

Each row has:
- **Player:** `TacticusUserIdHash` and `TacticusUserIdSuffix`.
- **Key:** `Difficulty`, `Set`, `EncounterIndex`, `EncounterType`, `UnitSetId`, `BossId`, `DamageType`, `IsKill`, and the team (the sorted hero ids and the Machine of War id, as comps key a team). The team isn't a column: every hit of a row used it, so it is read from `BestTeam`.
- **Values:** `Hits int`, `Damage long`, `MaxDamage int`, and `BestTeam` (text: the highest hit's units as `GuildRaidTeamCode`, for example `h0:120000:ultraTitus,h1:125000:ultraCalgar,m0:5000:ultraLandRaider`; a unit id's `,` and `%` are written `%2C` and `%25`).

The season also gets `SummaryLoops` (jsonb, null on a `Full` season): its loops as computed from the hits.

The only index is on the season: rows are read, summed and deleted by season. No unique index guards the key. A season's rows are written once, in the transaction that flips it to `Summary` (which takes the season's row lock first) or that inserts a loaded season (guarded by the seasons' unique `(GuildId, SeasonNumber)` index), and the builder groups by the key.

Why this grain: each part of the summary filter is a predicate on one of these columns.
- The boss pick filters by `BossId` and `Difficulty`.
- Encounters filter by `EncounterType`.
- Damage filters by `DamageType`.
- Kills filter by `IsKill`.
- Excluded players filter by the player.
- Comps and the team minimum group by the team.

`pi` decomposes exactly: Σ over a player's hits of `d/avg(e)` equals Σ over enemies of `damage(p,e)/avg(e)`, and `avg(e)` = Σ damage ÷ Σ hits per position. So hits, damage and max per row is enough. A top hit is a row's max with its `BestTeam`, the player's highest hit on that enemy. Loops need each hit's order and HP but ignore the filter, so they are kept once per season as computed.

Size, measured on one 39-player guild: about 490 rows per season (1.6 per player per enemy), plus about 1.5 KB of loops. A first version stored the units as jsonb objects (about 420 B of a 680 B row) with a team column and a 10-column unique index (about 150 KB per season), about 500 KB per season in all, against about 1 MB for a full season. The compact team text (about 130 B) and the season-only index bring it to about 250 KB.

The leaderboard keeps one hit per player per enemy (each row's highest); a full season can list one player twice on a card. Keeping each row's top 3 hits would add about 40 KB per season with the compact text; not done, and the web says what a summarised card holds.

*Alternative:* a JSON blob per season. Rejected: the tokens read and the summary want SQL grouping and filtering, and JSON makes the unique merge and the cascade harder.

### 2. Season detail and source

`GuildRaidSeason` gains two columns:
- `Detail`, either `Full` or `Summary`, stored by name, default `Full`.
- `Source`, either `Observed` or `Loaded`, default `Observed`.

The rule "two newest are kept in full" counts only `Observed` seasons. A loaded season is created with `Detail = Summary`, `Source = Loaded` and `FinalizedAt = now`.

`NotLoaded` is not stored. It's computed from the recorded list and the floor at read time (decision 6).

### 3. One builder, one past-season reader

- `GuildRaidSeasonSummaryBuilder.Build(IEnumerable<GuildRaidAttack>)` returns the rows. It's pure, and `IsKill` means `RemainingHp == 0`.
- `GuildRaidPastSeasonReader` takes over the fetch-and-map half of `GuildRaidEndedSeasonService`. It requests the season, checks the season number and the config id, and maps entries, skipping and counting bad ones. It returns an outcome together with the mapped attacks.
- The ended-season service keeps storing hits from those attacks, unchanged.
- The load endpoint passes the attacks to the builder and stores only the rows.

### 4. Summarising inside a refresh

`GuildRaidSeasonSummarizer.RunIfDueAsync(guildId)` becomes a follow-up in `RunFollowUpsAsync`, after the ended-season read and before the roster refresh. It runs with or without an active season.

1. It picks the oldest `Observed`, `Full` season with `FinalizedAt` set that isn't one of the guild's two newest `Observed` seasons.
2. In one execution-strategy transaction, it loads that season's attacks without their units, builds the rows, and inserts them.
3. It flips the season with a conditional update, `Detail = Full` to `Summary`. Only the instance whose update changes a row continues; any other rolls back, so two instances can't summarise the same season twice.
4. It deletes the attacks with `ExecuteDelete`, and the units go with them by cascade.

There's one season per refresh. After deploy, a guild with deep history converges over a few refreshes.

*Alternative:* summarise in the migration with SQL. Rejected: it would need a second, SQL implementation of the builder, and it would hold a long migration lock in production.

### 5. Load endpoint

`POST guild/raid/seasons/{season}/load` (`LoadGuildRaidSeasonEndpoint`):

- **Checks:** it resolves the caller and guild as the summary endpoint does, and applies the same access checks. It carries `UpstreamRateLimit.Fast` (10 a minute per profile), not `Slow` (10 an hour): a new guild's first Tokens visit loads up to 10 seasons in a row, one upstream call each.
- **Already stored:** it answers 200 from the store.
- **Not loadable:** it answers 404 when the season isn't in the computed `NotLoaded` set.
- **One request per season:** a `GuildRaidSeasonLoadCoordinator`, a `Lazy<Task>` map keyed by (guild, season) like `GuildRaidRefreshCoordinator`, deduplicates within an instance. Across instances, the unique `(GuildId, SeasonNumber)` index decides. The losing insert catches the unique violation and answers with the stored row; the cost of a race is at most one duplicate upstream read.
- **Players:** found players are recorded through `GuildPlayerRegistry.AddAsync` after the commit, on a best-effort basis.
- **Misses:** the sync state gains `HistoryFloor int?`, `HistoryMissSeason int?` and `HistoryMissCount int`.
  - A 404 for the same season as the last miss increments the count. A 404 for another season restarts it at 1.
  - A third 404, or an `Empty` outcome, sets the floor to that season and clears the miss.

Tracking one missed season at a time is enough: the web loads newest first, so misses arrive at the bottom of the history, one season at a time.

### 5a. Loading the history in one request

`POST guild/raid/seasons/load-history` (`LoadGuildRaidHistoryEndpoint`) serves Tokens. A first version had the web call the single-season load once per missing season. On the local stack that ran into our own rate limit (10 loads a minute per profile) during a new guild's first Tokens visit, and the web had to plan, sequence, cancel and retry the loads itself. Tacticus has no multi-season read, so the upstream cost is the same either way: one request per season.

- **Loop:** it reads the loadable list and the stored count afresh before each season (a load can move the floor, and another caller may store seasons meanwhile), skips seasons it already tried in this request, and stops at 12 stored seasons (`GuildRaidSeasonHistory.Kept`) or when nothing is left.
- **Per season:** it goes through `GuildRaidSeasonLoadCoordinator`, so it shares an upstream read with a concurrent single-season load of the same season, and records misses and the floor as decision 5 does.
- **Failures:** `NotFound` is skipped and reported. Any other failure stops the loop and is reported in the 200 body (`failedAt`, `failureIssueCode`), so the web keeps what loaded and offers Retry.
- **Rate limit:** `UpstreamRateLimit.Fast`, counted once per request. A request lasts about one second per season (seen live: 0.65–0.97 s), so a new guild's first visit takes 8–11 seconds.
- **No key:** it answers 409 `guildRaidNotReady` only when there is a season to load.

The single-season load stays for the season picker, where picking one season is one Tacticus read.

### 6. Listing loadable seasons

`GuildRaidSeasonHistory.Loadable(stored, newest, servedList, floor)` is pure and returns the numbers.
- With no stored season, there are none.
- Otherwise it's the 11 numbers directly below the newest, plus any number below the newest in the served list. 11 matches the window V1 kept, and with the newest season it fills Tokens's 12 columns.

The served list only adds. A first version let a list with a number below the newest replace the 11, assuming the list names every season Tacticus serves. On the local stack the list held only the current and the previous season while Tacticus served older ones, so the API refused seasons it could have loaded. Where the history ends is left to the floor.

In both cases it drops numbers already stored, and those at or below the floor.

The summary endpoint appends these to `seasons` as `NotLoaded`, with `final` true and dates from `GuildRaidSeasonCalendar`. `Guild.RaidSeasonsServed` (`int[]?`) is written by `GuildSyncService.SaveRosterAsync` in the roster's own save.

### 7. Reading summaries

- **Summary endpoint:** `GuildRaidSummaryCalculator` gets a second entry point over summary rows.
  - The figure code is reworked to accumulate (hits, damage sum, max) per key. A hit is then simply a row with one hit, so the `Full` and `Summary` paths share every formula.
  - Rows are also split by team (the same key comps group by) and keep the highest hit's units (`BestTeam`, compact text). So comps and the team minimum work from rows exactly as from hits, under any filter.
  - On the `Summary` path, `topHits` are built from the rows: per enemy (and overall), each player's highest `MaxDamage` among the rows in the filter, ranked, up to `TopHitCount` (5), with that row's units and the player and team shaped by level as today.
  - Loops need each hit's order, time and HP, which rows don't keep. They ignore the filter, so they are stored as computed: `GuildRaidSeason.SummaryLoops` (jsonb) is written in the summarising transaction and when a season is loaded, and the `Summary` path returns them. No other derived figure (averages, PI) is stored: those depend on the filter and come out of the rows.
  - Splitting by team costs more rows per season (one per team a player used on an enemy), still far fewer than hits.
  - The pi formula becomes Σ `damage/avg` ÷ hits. For hits that's algebraically equal to the mean of ratios, and tests compare with a 1e-9 tolerance.
- **Tokens endpoint:** it unions two groupings:
  - attacks grouped by player for `Full` seasons
  - summary rows summed by player and damage type for `Summary` seasons
- **Hits endpoint:** it answers 409 `guildRaidSeasonSummarized` after the access checks.

### 8. Companion web change (`tacticus-planner-apps`, `guild-raid-season-history`)

- **Season picker:**
  - It shows `Summary` seasons with a badge.
  - It shows `NotLoaded` seasons. Picking one calls load with a loading state, then opens it.
  - On a `Summary` season, Damage shows "Detail isn't kept for this season" instead of the hit list, the comps and the top-hit lineups. Loops shows that message too.
- **Tokens:** it calls `load-history` once per visit, showing placeholder columns for the `NotLoaded` seasons in its window while it runs. It refetches when it answers, and offers Retry when the answer reports `failedAt`.
- **API pin:** it pins `api.ref` to this change's API commit.

## Risks / Trade-offs

- **The first refreshes after deploy delete hits in production, and it can't be undone.** → Only final seasons outside the two newest are touched, and only after their summary rows commit in the same transaction. "View full season" (next change) fetches the detail again while Tacticus serves it. Before deploying, take a database backup of `guild_raid_attacks` if the history matters.
- **Rolling back the code leaves `Summary` seasons with no hits, and the old web shows them empty.** → They stay correct once the code returns. If a rollback has to last, a follow-up could hide `Summary` seasons in the old code path.
- **Floating-point difference between the two pi formulas.** → Both paths use the aggregated formula after the rework, so the results are identical. The tests guard the equality against the old mean-of-ratios with a tolerance.
- **A season with zero hits in the middle of a guild's history would set the floor early.** → That's unlikely, and it only hides older seasons.
- **Opening Tokens can trigger up to 11 loads at once for a new guild.** → The web loads one at a time, and the endpoint is rate-limited and deduplicated per season. After that, every season is stored for good.
- **Boss ids in summary rows are frozen at build time.** → The boss of a position doesn't change within a season, and rows are built from the season's own unit sets.

## Migration Plan

1. One EF migration, generated on top of main:
   - the `guild_raid_season_summaries` table and its index
   - `Detail` and `Source` on `guild_raid_seasons`, defaulting to `Full` and `Observed`
   - `RaidSeasonsServed` on `guilds`
   - `HistoryFloor`, `HistoryMissSeason` and `HistoryMissCount` on `guild_raid_sync_states`

   No data is converted in the migration itself.
2. Ship together with the 6b API (#336) and both web changes, in one release.
3. After deploy, refreshes summarise old seasons gradually. Watch the summariser's log lines and the size of `guild_raid_attacks`.
4. Rollback: see the risks above. The migration only adds columns and a table, so it's safe to leave in place.
