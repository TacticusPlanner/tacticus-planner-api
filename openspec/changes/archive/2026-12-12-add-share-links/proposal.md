## Why

Players want to show their roster to people outside their guild, usually when asking for advice on Discord. V1 had a share link; V2 has none ([REQ-277](https://tacticusplanner.userjot.com/feedback/p/share-my-roster-with-a-read-only-link), [apps#992](https://github.com/TacticusPlanner/tacticus-planner-apps/issues/992)). 44 of 207 players (22%) in the December 2026 V2 survey picked shareable rosters as a top-3 feature to add next.

The mechanism is built for more than rosters: a share link has a kind, and the roster is the first kind. Another kind (a team, a goal plan) adds a kind value, its own public read endpoint and its own payload, and reuses the token, storage, owner endpoints and rate limit.

Companion apps change: `add-share-links` in `tacticus-planner-apps` (Share roster dialog on My Game › Collection and a public read-only roster page).

## What Changes

- New `share_links` table: one link per profile and kind, holding a random token (encrypted at rest) and its SHA-256 lookup hash. Deleted with the profile.
- Owner endpoints, signed in: `GET me/share-links/{kind}` reads the link, `POST me/share-links/{kind}` makes a new link (replacing any old one, which stops working at once), `DELETE me/share-links/{kind}` turns it off.
- Public endpoint, no sign-in: `GET shared/roster/{token}` returns the owner's live synced roster (characters and MoWs), in-game name and last sync time. Unknown, malformed and turned-off tokens all answer 404. Answers are `Cache-Control: no-store` and `X-Robots-Tag: noindex`, and limited per client IP.
- A roster link can be made only once player data has synced (409 `playerDataNotSynced`).

## Capabilities

### New Capabilities

- `share-links`: per-profile, per-kind read-only share links, and the public read for the roster kind.

## Impact

- Domain `ShareLinks/ShareLink.cs`; persistence configuration, encrypted `share_links.token` converter, profile query filter, one migration.
- API `Features/ShareLinks/` (token helper, service, owner endpoints, public roster endpoint, per-IP limit reusing `UpstreamRateLimiter`).
- OpenAPI artifact: four new operations. No infra change.
