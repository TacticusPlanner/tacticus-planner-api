## ADDED Requirements

### Requirement: A Whole guild caller can exclude players from the filter

The hits and summary reads SHALL accept `excludedPlayers`: guild player ids (the `playerId` a response names), one per value or comma-separated. Hits by an excluded player SHALL be dropped before the filter's figures are computed, so `enemies`, `overall`, `comps`, `players` and every `pi` and guild average SHALL be computed as if those hits did not exist, and the hits read SHALL leave them out. `totals`, `loops`, `availableBosses` and the automatic boss pick SHALL ignore the exclusion. An id that is a well-formed UUID but names no player with a hit in the season SHALL exclude nothing. A malformed id, or more than 100 distinct ids, SHALL answer 400. A non-empty `excludedPlayers` from a caller the read allows but whose effective level is not `WholeGuild` SHALL answer 400, whatever the ids, so a caller below `WholeGuild` cannot read another player's damage from the change in an average. Malformed filter values, a malformed id included, SHALL answer 400 before access is checked; otherwise a caller the read does not allow SHALL get the read's 403, with or without `excludedPlayers`. The applied `filter` SHALL echo `excludedPlayers` as the distinct ids sent, sorted; an empty list when none was sent.

#### Scenario: Excluding a player moves the guild average and PI

- **GIVEN** a filter whose hits on Legendary Mortarion are A 120, A 80, B 100 and C 40
- **WHEN** a `WholeGuild` caller reads the summary with `excludedPlayers=<C>`
- **THEN** the guild average on Legendary Mortarion is (120 + 80 + 100) ÷ 3 = 100, A's ratios are 1.2 and 0.8 with `pi` 1.0, B's ratio is 1.0 with `pi` 1.0, `players` has no row for C, and `filter.excludedPlayers` is `[<C>]`

#### Scenario: Without the exclusion

- **GIVEN** the same hits
- **WHEN** a `WholeGuild` caller reads the summary without `excludedPlayers`
- **THEN** the guild average is (120 + 80 + 100 + 40) ÷ 4 = 85, A's `pi` is (120 ÷ 85 + 80 ÷ 85) ÷ 2 = 1.1765, and `filter.excludedPlayers` is empty

#### Scenario: Season-wide sections ignore the exclusion

- **GIVEN** a season where C made 5 battle hits
- **WHEN** a `WholeGuild` caller reads the summary with `excludedPlayers=<C>`
- **THEN** `totals.battleHits` and `loops` still count C's hits

#### Scenario: The hits read leaves excluded hits out

- **WHEN** a `WholeGuild` caller reads hits with `excludedPlayers=<C>`
- **THEN** no returned hit has `player.playerId` C

#### Scenario: Below Whole guild

- **GIVEN** a verified Member of a guild with the default levels
- **WHEN** they read the summary or the hits with any non-empty `excludedPlayers`
- **THEN** the response is 400

#### Scenario: Malformed id

- **WHEN** a `WholeGuild` caller sends `excludedPlayers=kraken`
- **THEN** the response is 400

### Requirement: Player rows count their bombs

Each `players` row SHALL carry `bombs`: the number of the player's bomb hits that match the filter's boss pick and encounters, whatever its `damage` and `kills`, and that are not excluded. It SHALL follow the row's visibility: present on every row the level returns. A player whose only hits in the pick are bombs (or killing blows the filter leaves out) SHALL have no row: rows come from the filtered hits, and bombs are counted onto them.

#### Scenario: Battle filter still counts bombs

- **GIVEN** a Member with 16 battle hits and 3 bombs on the picked bosses, and 1 bomb on a boss outside the pick
- **WHEN** they read the summary with the default filter (`damage=Battle`)
- **THEN** their row has `hits` 16 and `bombs` 3

#### Scenario: Encounters filter applies to bombs

- **GIVEN** that Member's 3 bombs are 2 on main bosses and 1 on a prime
- **WHEN** they read the summary with `encounters=Boss`
- **THEN** their row has `bombs` 2
