# v1-planning-settings-import Specification

## Purpose

Defines the `planningSettings` part of the V1 profile import: which V1 raid settings it carries over to the account and the outcomes it reports.

## Requirements

### Requirement: The planning settings part carries over V1 daily energy

The `POST /api/v1/account/v1-import` selection SHALL include `planningSettings`, default `false`. When selected, the import SHALL set the account's `dailyEnergy` to V1 `dailyRaidsPreferences.dailyEnergy`, replacing the stored amount, and SHALL keep every other user setting. The settings revision SHALL advance.

#### Scenario: V1 energy replaces the account's

- **GIVEN** an account on 438 energy with XP-book rarity `Epic`
- **WHEN** the part is imported from a V1 profile on 638
- **THEN** the settings read 638 and `Epic`, and the part reports `Imported`

### Requirement: Amounts V2 does not offer become the closest tier

An amount that is not a supported tier SHALL become the closest supported tier, the lower one on a tie.

#### Scenario: An amount V2 doesn't offer

- **GIVEN** a V1 profile on 338 energy
- **WHEN** the part is imported
- **THEN** the settings read 378 and the part reports `Imported` with code `daily_energy_adjusted`

### Requirement: The part reports its outcome

The part SHALL report:

| Outcome | Status | Code |
|---|---|---|
| Energy set to V1's amount | `Imported` | null |
| Energy set to the closest supported amount | `Imported` | `daily_energy_adjusted` |
| Part not selected | `Skipped` | `not_selected` |
| No daily energy in the V1 profile | `Skipped` | `missing_planning_settings` |
| Daily energy is not a positive number | `Failed` | `invalid_planning_settings` |
| Settings changed during the import | `Failed` | `planning_settings_conflict` |

A skipped or failed part SHALL leave the stored settings unchanged and SHALL NOT fail any other part.

#### Scenario: Part not selected

- **WHEN** the import runs without `planningSettings` selected
- **THEN** the part reports `Skipped` with code `not_selected` and the stored energy is unchanged

#### Scenario: V1 profile without a daily energy

- **WHEN** the part is imported from a V1 profile with no `dailyRaidsPreferences`
- **THEN** it reports `Skipped` with code `missing_planning_settings` and the stored energy is unchanged

### Requirement: The planning settings part carries over V1 raid order and locations

When `planningSettings` is imported, the import SHALL also replace the account's raid settings with V1's:

- farm order "By total materials" turns `PlanCombineGoals` on, "By goals priority" turns it off
- strategy "Least energy, fewest raid tickets" turns `PlanFewerRaids` on, any other strategy turns it off
- strategy "Custom" sets `excludedRaidLocations` to the campaign types V1's matrix leaves out for each upgrade rarity and for shards, any other strategy empties it

A value V1 has not saved SHALL keep the account's. V1's Mythic Shard row is not imported.

#### Scenario: Custom matrix

- **GIVEN** a V1 profile on "Custom" whose Epic row allows every type but Mirror
- **WHEN** the part is imported
- **THEN** `excludedRaidLocations` lists `Epic` in `Mirror`

#### Scenario: A saved matrix that V1 does not use

- **GIVEN** a V1 profile with a saved matrix whose strategy is "Least energy"
- **WHEN** the part is imported
- **THEN** `excludedRaidLocations` is empty

### Requirement: V1 strategies that raid more than the cheapest locations are reported

A V1 profile on "All locations" SHALL import like "Least energy" and report `Imported` with code `all_locations_not_supported`, also when its daily energy was adjusted.

V1's "Custom" raids every location its matrix allows, while plans here raid the cheapest of them. A V1 profile on "Custom" SHALL report `Imported` with code `custom_uses_least_energy`, also when its daily energy was adjusted.

#### Scenario: All locations

- **WHEN** the part is imported from a V1 profile on "All locations"
- **THEN** it reports `Imported` with code `all_locations_not_supported`

#### Scenario: Custom

- **WHEN** the part is imported from a V1 profile on "Custom"
- **THEN** it reports `Imported` with code `custom_uses_least_energy`

### Requirement: The planning settings part carries over V1 XP income

When `planningSettings` is imported and the player set V1's `xpIncome`, the import SHALL replace the account's XP income:

- books per day above zero become `xpPerDay`, at the XP of V1's chosen book rarity; zero leaves `xpPerDay` null, so the answers decide
- the income answers become `calculator`, with V1's other books per week as XP; Crusade shop books, which V1 doesn't ask about, are zero
- V1's chosen book rarity becomes the account's `xpBookRarity`

A V1 profile whose XP income still holds only V1's defaults SHALL leave all three unchanged. Answers that are still V1's defaults SHALL leave the stored `calculator` unchanged. When V1 has neither books per day nor changed answers, but a book rarity other than its default, only `xpBookRarity` SHALL change.

#### Scenario: Typed books per day

- **GIVEN** a V1 profile with 2.5 Epic books per day
- **WHEN** the part is imported
- **THEN** `xpPerDay` is 6,250 and `xpBookRarity` is `Epic`

#### Scenario: V1's page was never used

- **GIVEN** an account with an XP income and a V1 profile with V1's default answers
- **WHEN** the part is imported
- **THEN** the account's XP income is unchanged

#### Scenario: Only the book rarity was changed

- **GIVEN** an account with an XP income and a V1 profile with V1's default answers that counts in Epic books
- **WHEN** the part is imported
- **THEN** `xpBookRarity` is `Epic` and the account's XP income is unchanged
