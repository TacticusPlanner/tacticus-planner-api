## 1. Confirm with key

- [x] 1.1 `GuildSyncService.ConfirmWithKeyAsync`: fetch with the supplied key, require Leader/Co-Leader on the fresh roster and a registered guild, save the roster, verify a pending claim, refuse a rejected one, never store the key
- [x] 1.2 `POST guild/claim/confirm-with-key` endpoint, `upstream-slow`
- [x] 1.3 Integration tests and OpenAPI artifact
