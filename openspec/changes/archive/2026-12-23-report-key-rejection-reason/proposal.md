## Why

`tacticus_account_connected` says that a submitted Tacticus key was rejected but not why, so we can't tell whether players need better help with copying the key, with its permissions or with a revoked key, or whether Tacticus was simply down.

## What Changes

- `tacticus_account_connected` with `outcome` `rejected` carries a `reason` from a fixed list: `malformed`, `refused`, `missing_scope`, `in_use`, `upstream_unavailable`. No part of the key is sent.
- Two submissions that reported nothing before are now reported as rejected: a key sent with a Tacticus user id another profile uses (`in_use`), and a key Tacticus was too unavailable to check (`upstream_unavailable`). The number of `rejected` events rises accordingly from this release on.
- A Tacticus error status (5xx, 429) during the key check now answers 503 `upstreamUnavailable`, like a timeout already did, instead of 500. Other responses do not change.

## Capabilities

### Modified Capabilities

- `product-analytics-events`: rejected Tacticus key submissions carry a reason.

## Impact

- `ProductEvents.cs`, the Tacticus key validator, `PUT account/tacticus-integration` and the V1 import.
- No contract, migration, catalog or client change.
