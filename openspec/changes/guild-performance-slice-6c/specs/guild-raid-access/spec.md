## MODIFIED Requirements

### Requirement: Guilds store a raid access level per role

Each registered guild SHALL store a raid access level for Officers and one for Members. A level SHALL be exactly one of `None`, `Own`, `OwnAndAggregates` or `WholeGuild`:

- `None`: no hits and no aggregates;
- `Own`: the caller's own hits and figures, and two guild figures to compare them with: the average per enemy, and each season's median performance index (see `guild-raid-history`). No other guild figure;
- `OwnAndAggregates`: the caller's own hits and figures, and the guild's aggregates;
- `WholeGuild`: every hit and every player's figures.

A guild that never set a level SHALL read Officers `WholeGuild` and Members `OwnAndAggregates`. Leaders and Co-Leaders SHALL always have `WholeGuild`; their level SHALL NOT be stored or settable.

#### Scenario: Newly registered guild

- **WHEN** a guild registers
- **THEN** its levels read Officers `WholeGuild` and Members `OwnAndAggregates`

#### Scenario: Guild registered before this change

- **GIVEN** a guild registered before the levels existed
- **WHEN** any of its members reads `GET guild`
- **THEN** its levels read the defaults
