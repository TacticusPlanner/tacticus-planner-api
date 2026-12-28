## ADDED Requirements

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
