# Fix goal creation refusals

## Why

`POST /goals` answered 400 `validation` for 42 players in 8 days. Two rules refuse requests the web form builds by itself:

- **Shop shards for a Machine of War.** The rule "`Shop` is Character-only" dates from when no shop sold Machine of War shards. The Rogue Trader shop now sells them for every Machine of War, and since web v2.11 the form preselects shop offers for a unit with no campaign shard node, so every Machine of War Unlock or Ascension goal was refused until the player switched Shops off.
- **A start below the synced roster.** The form fills its start from the roster it cached, which is older than the stored one after another device or the Link app syncs.

## What Changes

- Accept `Shop` entries with shard offers on Machine of War Unlock and Ascension goals (create and edit).
- Raise a Rank, Ascension or Ability start below the unit's current level to that level, and reject only a target that is not above it.

## Impact

- Specs: `goal-target-model`, `goal-creation`.
- Both changes only accept more, so the deployed web app is fixed by the API deploy alone.
- Companion `tacticus-planner-apps` change: after a create 400 the form syncs the roster and shows the new start.
