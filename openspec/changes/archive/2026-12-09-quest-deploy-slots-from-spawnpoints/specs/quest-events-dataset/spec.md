## MODIFIED Requirements

### Requirement: Deploy slots follow the tier position rule

`deploySlots` SHALL be each raw battle's `spawnpoints`: the number of units the player deploys, featured hero included, which is the number of player hexes in the battle's spawn set. A battle without a positive `spawnpoints` SHALL fail the build.

`spawnPointsSet` SHALL still be served unchanged; it names the board's spawn set, not the slot count.

Assumptions:

- The featured hero takes one of the slots.
- The counts differ by quest: Parasite of Mortrex battle 6 deploys 4 and every Weirdboy battle deploys 3, so no fixed tier-position rule fits all quests.

#### Scenario: Rare tier

- **WHEN** Eradicator's battles 7 to 11 are read
- **THEN** their `tierPosition` values are 1 to 5 and their `deploySlots` are 3, 3, 3, 4, 5

#### Scenario: Slots differ by quest

- **WHEN** Parasite of Mortrex battle 6 is read
- **THEN** its `deploySlots` is 4, the 4 player hexes of board `C3_35` spawn set 6
