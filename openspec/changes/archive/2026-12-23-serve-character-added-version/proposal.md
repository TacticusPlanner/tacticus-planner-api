## Why

Players want to see how the newest characters fit the Legendary Events before they get them (REQ-332, apps#1152). The
catalog cannot say which characters are new: the game has no release date or version on a unit.

## What Changes

- Each served character carries `addedInVersion`, the game version (`1.45`) whose files first held it. It is left out
  for characters already there in 1.43, the first version the datamine keeps.
- The versions are curated in `character-added-versions.json`, taken from the difference between the datamine
  releases. A datamine bump with a new character fails the build until its version is recorded.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `characters-dataset`: a character says which game version added it.

## Impact

- Additive field on `GET /api/v1/game-catalog/characters/{hash}`; the dataset's hash and the schema hash change. No
  migration, no new route, no authorization change.
- The apps half is the `filter-new-characters-and-lane-objectives` change in `tacticus-planner-apps`. Either can ship
  first: the web app hides its filter while no character carries the field.
