## Decisions

- **The version that added the character, not a release date.** The datamine shows when a character entered the game's
  files; when players could first get it is not in the data and is sometimes unclear (Obael entered in 1.44).
- **`major.minor`, not the full build.** Players speak of "1.45", and patches of one version belong together.
- **The raw version, not an `isNew` flag.** The client compares it with the manifest's `gameVersion`, so other uses (a
  "New" badge, a longer window) need no catalog change.
- **Every character is listed, with `null` for the older ones.** An optional entry would be forgotten on a bump, and the
  filter would silently miss the new character.

## Risks / Trade-offs

- One more line to add by hand on a bump that brings a character. The build error names the character and the file.
