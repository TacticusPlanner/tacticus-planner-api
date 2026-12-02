## ADDED Requirements

### Requirement: An attack can continue an earlier attack and say where it struck

An attack SHALL additionally be returned with:

- `previousAttackId` (string or null): another attack of the same war on the same defenders that this attack continues
- `row` (integer 0 to 4 or null) and `column` (integer 0 to 2 or null): the battlefield cell it struck, both or neither; row 0 is the Frontline trenches

Create and update SHALL accept the same three fields, all optional. When the earlier attack is undone, the later attack's `previousAttackId` SHALL become null.

A write SHALL be refused with `guildWarUnknownPreviousAttack` when `previousAttackId` is not another attack of the war, or when following its chain of earlier attacks leads back to the attack being updated. A write SHALL be refused with `guildWarPositionConflict` when the cell is in row 0 and the zone is not a Frontline trenches zone (or the reverse), when another attack of the war sits in that cell on a different zone kind (twin zones share a kind), or when the kind would fill more cells than the battlefield has copies of it. A war whose season left the catalog SHALL only keep an attack's stored cell. Both codes SHALL be checked after `guildWarUnknownUnit` and before `guildWarUnitDeployed`.

#### Scenario: The trenches sit in row 0

- **WHEN** an attack on `Armoury` is sent with row 0
- **THEN** it is refused with `guildWarPositionConflict`

#### Scenario: Twin zones fill two cells

- **GIVEN** attacks on `Bunker1` at row 1 column 0 and `Bunker2` at row 1 column 2
- **WHEN** an attack on `Bunker1` is sent at row 2 column 0
- **THEN** it is refused with `guildWarPositionConflict`

#### Scenario: Undo unlinks

- **GIVEN** a second attack whose `previousAttackId` is the first
- **WHEN** the first attack is undone
- **THEN** the second attack's `previousAttackId` is null

### Requirement: Enemy buffs carry a count and enemy units their Health

The enemy object SHALL additionally carry `buffs` (array of `{ id (string), count (integer 1 to 15) }`): each active buff and how many zones gave it. `buffIds` SHALL list the same buffs' ids. A write SHALL use `buffs` when sent, else `buffIds` with each buff at a count of 1; at most 30 buffs, each id once.

An enemy unit SHALL additionally carry `healthLeft` and `healthMax` (integers or null, sent together, `healthMax` 1 to 10,000,000, `healthLeft` 0 to `healthMax`), and its `state` MAY also be `killedEarlier` (killed in an earlier attack on the same defenders) or `untouched`.

#### Scenario: Buff ids alone

- **WHEN** an attack is logged with `buffIds: ["EnvArmourSupplies_Regional"]` and no `buffs`
- **THEN** it is returned with `buffs: [{ "id": "EnvArmourSupplies_Regional", "count": 1 }]`
