## Why

Subscription offers (Blackstone subscription, Crusade daily shipments, Elder Shop and guild credit shipments, HRE daily bonus, Welcome Back stamina) were valued at their up-front rewards only: their `subscription_*` reward was unpriced. Severyn asked (Dec 16) to include the total of all days' deliveries.

## What Changes

- The compiler reads `gameconfig/subscriptions.json` (added to the datamine allowlist, same pin) and expands each `subscription_*` reward into its daily rewards times its `duration` in days, with `via` set to the subscription id and a new nullable `days` field on the reward.
- A subscription with no duration fails the build. One missing from the file stays a `subscription_*` reward, unpriced.
- New price rules: `legEcPerObjective` (unpriced, depends on the run) and `sharedInGuild_*` (unpriced, paid to the buyer's guild members).
- 1.45: the $2.99 Blackstone subscription goes from 200 to 2,000 BS; Crusade shipments, Elder Shop and guild credit shipments, HRE daily bonus and HRE weekly pass, LE daily delivery and Welcome Back offers gain their daily deliveries.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `offers-dataset`: subscriptions are expanded into their daily deliveries over their duration.

## Impact

- `OffersDenormalizer.cs`, `GameCatalogCompiler.cs`, `Offers.cs` (`GameCatalogOfferReward.Days`), `blackstone-prices.json`, datamine `files.txt`/`files.sha256` + `raw/gameconfig/subscriptions.json`, OpenAPI artifact.
