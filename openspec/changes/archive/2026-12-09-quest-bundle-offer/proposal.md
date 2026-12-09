## Why

The quest page names the Quest Bundle but can't say what it costs or contains (Severyn, Dec 9 2026: make it a link to an offer card like Survival's). The datamine has the product.

## What Changes

- Each quest serves `bundle`: US price in cents, the purchase rewards (orbs of the hero's alliance, summoning tokens, quest tokens, raid tickets) and the extra hero shards per medal.

## Capabilities

### Modified Capabilities

- `quest-events-dataset`: new `bundle` field.

## Impact

`quest-events` gains an optional `bundle` object (OpenAPI `GameCatalogQuestBundle`); apps regenerates its schema.
