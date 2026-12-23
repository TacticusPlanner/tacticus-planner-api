## Why

Guild leaders can see what the guild did in a raid season, but not who can attack right now or whether players improve across seasons. This is the API half of Guild Raid Slice 6c (apps issue TacticusPlanner/tacticus-planner-apps#928, parent #925). It is built on the Slice 6b branch (`feat/guild-raid-tokens`, #336).

## What Changes

- **Readiness read:** `GET guild/raid/readiness` returns each current member's raid tokens, bomb and used raid comps, plus guild totals. Tokens are an estimate: the player's last sync, plus regeneration, minus the raid hits stored since, or without a sync a replay of the guild's stored hits, which can leave a range for new members. It also returns the tokens burned at the maximum in the newest season. Players who opted out read as not shared.
- **History read:** `GET guild/raid/history` returns each player's performance index (PI) per season for a filter, with the guild median and ranks, over the newest 12 stored seasons.
- **Current status:** the raid status gains `lastDefeated`, the boss killed last and when, so the Overview can say "Ghazghkull killed at 14:02".
- **Opt-out:** `GuildRaidHideReadiness`, stored until now, takes effect.
- **Hidden pages:** the history read answers 403 `guildRaidPageHidden` while History is hidden from the caller's role. The readiness read stays open, because Your overview uses it, and returns only the caller's own row and the totals to a role that doesn't see the Overview.

Every contract change is additive. Nothing derived is stored, and there is no migration.

### Confirmed decisions

Confirmed by the maintainer on 2026-12-22:

1. Readiness shows an **estimate** rather than the last synced values. The rules are checked against the stored hits and the one sync available, not against pairs of consecutive syncs (decided the same day; see task 1.1).
2. The Teams column and comp filter use **comps the player fielded in stored hits**, not what their roster could field. The opt-out only tells players about tokens and bombs, so sharing rosters would need new consent.
3. Readiness is **not a page of its own**: it would repeat the Overview's roster. Members get the guild's totals on Your overview instead.
4. This change covers **all of #928**. History works from the hits 6b already stores; the season history change (#342) only adds older seasons.

## Capabilities

### New Capabilities

- `guild-raid-readiness`: the readiness read, covering token and bomb estimates, sharing states, guild totals and used comps, by access level.
- `guild-raid-history`: the history read, covering PI, hits and rank per player per season and the guild median, by access level.

### Modified Capabilities

- `guild-raid-current-status`: the active season also carries the boss defeated last.
- `user-settings`: the readiness opt-out is honoured by the readiness read.
- `guild-raid-access`: `Own` also includes the guild's median PI per season, to compare one's own with.

## Impact

- **Code:** `src/TacticusPlanner.Api/Features/Guilds` (two endpoints, two calculators, the status projector, the page-access check). It reads `PlayerDataSnapshot`, `UserSettings`, `GuildRaidAttack` and the `guild-raid-meta` catalog comps.
- **Contract:** `artifacts/openapi` is regenerated.
- **Companion:** `guild-performance-slice-6c` in `tacticus-planner-apps`. The API applies first.
- **Order:** #336 merges first. If #342 merges before this, the history read must also cover summarised seasons (see design.md).
- **Privacy:** guildmates see an estimate of a linked player's tokens and bomb unless that player opted out. The companion change updates the privacy notice.
