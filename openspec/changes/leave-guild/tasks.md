## 1. Leave guild

- [x] 1.1 Extract `GuildClaimEvaluator.Unlink` from the stale-link path in `GuildSyncService`; verify the sync, register and member-verification integration tests still pass
- [x] 1.2 Add `DELETE guild/membership` (`LeaveGuildEndpoint`); verify integration tests for no auth (401), no profile (404), no guild (204), a member and a Leader whose key is rejected (204, no upstream call, guild kept), registering another guild afterwards, and relinking by the next sync
- [x] 1.3 Verify the regenerated `artifacts/openapi` document adds only the new operation, and coordinate the `tacticus-planner-apps` change `leave-guild`

## 2. Gates

- [x] 2.1 `dotnet format` on the changed files and `dotnet build` of the API and test projects
- [ ] 2.2 Full `dotnet test` (left to CI)
