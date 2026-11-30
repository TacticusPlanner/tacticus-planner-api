# Local memory profiling

Reproduces prod's API memory behaviour on a dev machine, to find what grows the managed heap. Not part of the
solution, CI or the deployed image.

- **`TacticusPlanner.ProfilingHost`**: the real API pipeline (`Program.cs`, production environment, real EF/Npgsql,
  the real Refit Tacticus client, response compression) on Kestrel, with a throwaway `postgres:18-alpine` container.
  Only sign-in is swapped: the `X-Profiling-User` header names the user. The `Profiling` launch profile sets the same
  runtime knobs as the API's Dockerfile (`DOTNET_PROCESSOR_COUNT=1`, `DOTNET_GCHeapHardLimit` 640 MiB,
  `DOTNET_GCConserveMemory=5`, workstation concurrent GC) and turns diagnostics on, which the image turns off.
- **`TacticusPlanner.ProfilingLoad`**: a fake Tacticus API (`GET /api/v1/player`) and an open-loop load generator.
  The fake serves the sample response from `tacticus-planner-docs/api/openapi/player response.json` with prod's
  upstream latency (median ~210 ms, p95 ~1.3 s), and changes a player's data on about half of the syncs so both the
  unchanged and the changed-chunk write paths run. The generator provisions users (account, Tacticus key, first
  sync), then replays prod's read and sync mix. It runs in its own process so its allocations stay out of the traces.

Nothing leaves the machine: analytics and App Configuration are off and the Tacticus client points at the fake.

## Prerequisites

- Docker (for Postgres), the .NET SDK from `global.json`.
- `dotnet tool install -g dotnet-counters`, `dotnet-trace`, `dotnet-gcdump`.
- [PerfView](https://github.com/microsoft/perfview/releases) to read `.nettrace` GC traces on Windows.

## Run

Two terminals, from `tools/profiling`:

```powershell
# 1. API (prints its PID and the GC limits it sees)
dotnet run -c Release --project TacticusPlanner.ProfilingHost --launch-profile Profiling

# 2. Fake Tacticus API + load
dotnet run -c Release --project TacticusPlanner.ProfilingLoad -- --users 50 --rps 30 --minutes 40
```

The first line the host prints must read `1 processors, server GC False, concurrent True, GC available memory 640 MB`.
If it doesn't, the launch profile wasn't applied.

| Load option | Default | Meaning |
|---|---|---|
| `--api` | `http://localhost:5180` | ProfilingHost URL (host: `--port`) |
| `--stub-port` | `5181` | Fake Tacticus API port (host: `--tacticus-url`) |
| `--users` | `50` | Users provisioned and spread across requests |
| `--rps` | `30` | Requests per second, open loop |
| `--minutes` | `30` | Run length |
| `--mix` | `prod` | `prod`, `sync` (sync only) or `reads` (everything but sync) |
| `--change-rate` | `0.5` | Chance a sync sees changed player data |
| `--player-json` | docs sample | Another player response to serve |
| `--stub-only` | | Only the fake Tacticus API, no load |

Host options: `--connection-string` uses an existing database instead of the container. `--telemetry` turns on
prod's Azure Monitor exporter (noise processor, 50 traces/s sampling, batching) with the ProfilingLoad stub as its
ingestion and live-metrics endpoint, and statsbeat off, so prod's telemetry path runs without anything leaving the
machine. The load run prints how many telemetry items the stub received.

**Scale.** Prod gained about 30 MiB of gen2 fragmentation per day at roughly 100k requests per day. At 30 req/s,
40 minutes is about 72k requests, so expect a similar order of growth. More concurrency than prod promotes more
in-flight objects, so compare runs with each other, not with prod's absolute numbers.

## Measure

Use the PID the host prints (`dotnet-counters ps` lists it too).

1. **Trend.** `dotnet-counters monitor -p <pid> --counters System.Runtime`, or record it for later:
   `dotnet-counters collect -p <pid> --counters System.Runtime --refresh-interval 10 --format csv -o run.csv`.
   Watch `dotnet.gc.last_collection.heap.fragmentation.size[gen2]` against `heap.size[gen2]`: prod shows the
   fragmentation climbing while size minus fragmentation (live data) stays flat.
2. **Live heap.** `dotnet-gcdump collect -p <pid>` after provisioning and again at the end. If live types grow, that
   is a leak; prod's metrics say they don't.
3. **What dies in gen2.** Under load, `dotnet-trace collect -p <pid> --profile gc-verbose --duration 00:05:00`. Open
   the `.nettrace` in PerfView: *GCStats* for the per-GC table (gen2 kinds: background vs blocking/compacting), and
   *GC Heap Alloc Ignore Free (Coarse Sampling) Stacks* for which call stacks allocate the objects that survive.
4. **Attribute it.** Repeat with `--mix sync` and `--mix reads` at the same rate to see which traffic drives it.

## Gaps against prod

- Writes (about 8% of prod: goals, Legendary Event plans, event shop plans) aren't generated; their request bodies
  aren't modelled yet. Users have no goals or projects, so those reads return small bodies.
- Windows, not the Linux container; the GC and its limits are the same, native memory and the working set aren't.
- Telemetry export runs only with the host's `--telemetry`.
- Sign-in uses a header, so JWT validation and its allocations are skipped.
