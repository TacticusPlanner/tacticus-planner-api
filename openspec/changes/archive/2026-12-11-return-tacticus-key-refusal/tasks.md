## 1. API

- [x] 1.1 `TacticusApiKeyRejection` (422, `tacticusApiKeyForbidden`, upstream 401/403)
- [x] 1.2 Player-data sync and roster-snapshot create answer a refused key with 422
- [x] 1.3 Guild register/sync/confirm/purge answer a refused key with 422 (`GuildSyncResult.UpstreamRejected.KeyForbidden`)
- [x] 1.4 Raid refresh answers `guildRaidTokenRejected` with 422 instead of 502
- [x] 1.5 422 is an expected client error in `TelemetryNoiseProcessor`

## 2. Tests

- [x] 2.1 Integration tests: player sync, roster snapshot, guild register (guild and raid scope), raid refresh
- [x] 2.2 Telemetry processor test for 422
