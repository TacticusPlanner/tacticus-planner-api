## ADDED Requirements

### Requirement: Players can save the XP they earn

User settings SHALL carry `xpIncome` with two nullable parts, both null by default:

- `xpPerDay`: the XP a day the player typed. Zero counts no XP. Null leaves it to `calculator`, and the income is not known when that is null too.
- `calculator`: the player's answers in the XP income calculator. The API SHALL only store them: the client works out the XP, because part of it depends on the roster.

An update SHALL replace both parts together. An update whose `xpIncome` is null SHALL keep them. Amounts below zero or above what the calculator offers SHALL be rejected with 400.

#### Scenario: Default is not known

- **WHEN** a profile with no stored settings requests its user settings
- **THEN** `xpIncome` has null `xpPerDay` and null `calculator`

#### Scenario: A typed amount keeps the answers

- **WHEN** an update sends `xpPerDay` 25,000 with calculator answers
- **THEN** later reads return both

#### Scenario: Older client omits the income

- **GIVEN** a profile with saved calculator answers
- **WHEN** an update without `xpIncome` is saved
- **THEN** later reads still return the answers
