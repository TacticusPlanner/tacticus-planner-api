## ADDED Requirements

### Requirement: A subscription pays its daily delivery every day it runs

A `subscription_<id>` reward found in `gameconfig/subscriptions.json` SHALL be expanded into each of that subscription's daily rewards, with an amount of the daily amount times its `duration` in days, `via` set to the subscription id and `days` set to the duration. A subscription without a duration SHALL fail the build; one missing from the file SHALL stay unexpanded and be priced by its rule.

#### Scenario: Blackstone subscription

- **WHEN** a product pays `gems:200` and `subscription_gems001:1`, and that subscription delivers `gems:60` for 30 days
- **THEN** its rewards are 200 Blackstone and 1,800 Blackstone with `days` 30, and its value is 2,000 Blackstone

#### Scenario: Unknown subscription

- **WHEN** a product pays a subscription that `subscriptions.json` does not list
- **THEN** that reward is served as itself, unpriced
