## Context

V1 stored one plain share token per user and put the username in the link (`/sharedRoster?username=..&shareToken=..`). V2 keeps rosters per profile in `player_data_snapshots` (characters and MoWs chunks) and already serves a stored roster as `RosterSnapshotResponse` for personal snapshots and Legendary Event run records. The companion apps change is `add-share-links` in `tacticus-planner-apps`; the shared contract is the four endpoints below.

## Decisions

### One table for every kind

`share_links(id uuid pk, profile_id fk → profiles on delete cascade, kind text, token text encrypted, token_hash bytea(32), issued_at, created_at, updated_at)`, unique `(profile_id, kind)` and unique `token_hash`. `kind` is stored as the C# enum name (`Roster`) and appears in routes as a kebab-case segment (`roster`), so adding a kind is an enum value plus a route mapping, with no migration.

### Token

16 bytes from `RandomNumberGenerator`, base64url without padding (22 characters). The lookup is by `token_hash`, the 32 raw bytes of the token's SHA-256 behind the Domain value object `ShareLinkTokenHash` (like the other lookup hashes): a keyed hash is not needed for a 128-bit random value, and a plain hash survives column-encryption key rotation. The token itself is also kept, encrypted with the column-encryption service bound to `share_links.token`, so the owner can copy the same link again later. The public route checks the token's shape before touching the database.

### Owner endpoints

`GET/POST/DELETE me/share-links/{kind}`. `POST` always mints a new token and replaces the row's token in place (same id; `issued_at` moves to now, `created_at` stays the row's creation time). `ShareLink.Issue(token, now)` is the only writer of the token, its hash and `issued_at`, so the hash cannot disagree with the token; the contract's `createdAt` is `issued_at`, so "make a new link" and "create" are one operation. `DELETE` is idempotent (204 whether or not a link existed). An unknown kind segment is 404. Kind preconditions sit in the service: the roster kind needs a synced `player_data_snapshots` row (409 `playerDataNotSynced`, the issue code personal snapshots already use).

### Public read per kind

Each kind has its own anonymous endpoint and payload; the roster one is `GET shared/roster/{token}` → `SharedRosterResponse(playerName, syncedAt, roster: RosterSnapshotResponse)`. The roster is built from the live chunks with `RosterSnapshotFactory.Create(characters, mows, syncedAt)`, so the client reuses its snapshot mapping. The read bypasses the profile query filter (`IgnoreQueryFilters`) only after the token resolves to a profile, and reads nothing but the characters, MoWs and player-details columns. Inventory, goals, teams, progress, guild, identifiers and keys are never read.

The resolver is shared: `ShareLinkService.ResolveAsync(token, kind)` returns the owner profile id or null, so a future kind's endpoint is a lookup plus its own projection.

### Abuse and caching

The public endpoint takes a permit from its own `PublicShareReadLimiter` (a `PartitionedRateLimiter` with a fixed window per client, 60 per minute, configurable as `ShareLinks:PublicReadsPerMinute`), kept apart from `UpstreamRateLimiter` so anonymous traffic never contends with the per-profile upstream limits, and answers 429 with `Retry-After`. The client address is the rightmost `X-Forwarded-For` entry (the one Azure Container Apps' ingress appends) or the connection's remote address; IPv4 (and IPv4-mapped IPv6) counts per address, IPv6 per /64 prefix, since one IPv6 host usually owns a whole /64. State is per replica. Every answer, 404 included, carries `Cache-Control: no-store` so turning a link off is immediate, and `X-Robots-Tag: noindex`.

## Migration

One migration creating `share_links` and its indexes. No backfill. V1 share tokens are not imported (they lived in the V1 database with the username in the link).

## Staging transfer

Share links are not part of the staging transfer bundle: a production token copied to staging would be a second live link the owner never made.

## Risks

- The token in a link can be passed on. That is the feature: the owner can make a new link or turn it off.
- A per-replica limit is looser than a global one; the 128-bit token already makes guessing pointless, so the limit only protects the database from bursts.
