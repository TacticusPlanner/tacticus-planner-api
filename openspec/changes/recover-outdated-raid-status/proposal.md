## Why

`GET guild/raid-status` answered 502 for guilds whose stored raid observation no longer fits the game catalog. In prod, 16-23 Dec 2026: 24 times for 13 users, after none in the three weeks before. The likely trigger is the 1.45 datamine (v2.11.0), which moved bosses in the season configs. The web client refreshes on its own only after a successful read or the "no observation yet" 409, so a 502 also kept it from asking for the refresh that would have fixed the guild.

Companion apps change: none. The deployed client already answers that 409 with one automatic refresh.

## What Changes

- `GET guild/raid-status` answers a stored observation it can't project with the same 409 `guildRaidNotReady` as a guild with no observation yet, instead of 502.
- `POST guild/raid-status/refresh` answers 503 instead of 502 when it could only return such an observation: inside the one-minute cooldown, or when Tacticus is unavailable. Data freshly read from Tacticus that can't be used stays 502.

## Capabilities

### Modified Capabilities

- `guild-raid-current-status`: an outdated stored observation counts as not observed yet.

## Impact

- `GuildRaidStatusService`, `GetMyGuildRaidStatusEndpoint`.
- OpenAPI artifact: `GET guild/raid-status` no longer lists 502. No database, migration or infra change.
