## 1. Preference

- [x] 1.1 Add `PlanRaidableOnly = 1L << 3` to `UserPreferences`, the `UserPreference` value and its `Bits` row; extend `UserPreferencesTests` and verify every `UserPreference` value round-trips through `ToFlags` and `ToList`
- [x] 1.2 Extend `UserSettingsEndpointTests` with the four spec scenarios (default off, on beside another flag, off, null keeps it) and verify they pass

## 2. Contract

- [x] 2.1 Rebuild under an en-US locale to regenerate `artifacts/openapi/TacticusPlanner.Api.json` and verify the diff holds only the new enum value
- [x] 2.2 Check that the companion `plan-raidable-only-setting` change in `tacticus-planner-apps` uses exactly the name `PlanRaidableOnly`

## 3. Gates

- [x] 3.1 Run `dotnet format TacticusPlanner.slnx --verify-no-changes --no-restore`, `dotnet build TacticusPlanner.slnx -c Release --no-restore` and `dotnet test TacticusPlanner.slnx -c Release --no-build`, and verify all pass
