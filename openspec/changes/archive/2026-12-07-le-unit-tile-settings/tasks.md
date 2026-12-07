## 1. Preferences

- [x] 1.1 Add the nine `LegendaryEventTileHide*` flags (bits 3–11) to `UserPreferences` and `UserPreference`, and to the response's bit table.

## 2. V1 import

- [x] 2.1 Read `viewPreferences.lreTileShow*` into `V1UnitTileSettings` (only boolean keys; both portrait and name hidden keeps the portrait).
- [x] 2.2 Apply them onto the account's preferences when the `legendaryEventPlans` part is selected, keeping every other setting.

## 3. Tests

- [x] 3.1 Unit tests for the reader; integration tests for the import (copied, kept, not selected).
- [x] 3.2 `dotnet build`, `dotnet format --verify-no-changes`, targeted tests.
