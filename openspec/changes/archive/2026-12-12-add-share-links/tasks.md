## 1. Persistence

- [x] 1.1 `ShareLink` entity, `ShareLinkId` and `ShareLinkKind` in the domain; Vogen EF converter
- [x] 1.2 `ShareLinkConfiguration` (table, unique `(profile_id, kind)` and `token_hash`, cascade from profiles), encrypted `share_links.token` converter, profile query filter, `DbSet`
- [x] 1.3 Migration `AddShareLinks` (`dotnet ef migrations add AddShareLinks --project src/TacticusPlanner.Persistence --startup-project src/TacticusPlanner.Api`)

## 2. API

- [x] 2.1 Token helper (mint, shape check, SHA-256 hash) and `ShareLinkService` (get, replace, delete, resolve)
- [x] 2.2 `GET/POST/DELETE me/share-links/{kind}` with the roster precondition (409 `playerDataNotSynced`)
- [x] 2.3 Anonymous `GET shared/roster/{token}`: live roster, 404s, `no-store`, `noindex`, per-IP limit (`ShareLinks:PublicReadsPerMinute`)
- [x] 2.4 Verify the regenerated `artifacts/openapi` artifact; companion apps change `add-share-links`

## 3. Tests

- [x] 3.1 Pure tests: token shape and hash, client IP from `X-Forwarded-For`, unknown kind segment
- [x] 3.2 Integration tests: owner lifecycle, replace, turn off, not synced, anonymous 401, public read live roster and 404s, headers, rate limit, account purge

## 4. Gates

- [x] 4.1 `dotnet format TacticusPlanner.slnx --verify-no-changes --no-restore`, `dotnet build TacticusPlanner.slnx -c Release --no-restore`, targeted `dotnet test` for the new and touched tests (full suite in CI)
