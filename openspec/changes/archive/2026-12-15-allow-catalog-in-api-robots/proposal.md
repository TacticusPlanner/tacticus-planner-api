## Why

The API's robots.txt disallowed every path. Google renders the web app's pages and obeys robots.txt for every request a page makes, so it could not load the game catalog: the rendered Library pages showed "Could not load game data" with the section title instead of the unit's.

## What Changes

- `/robots.txt` on the API allows `/api/v1/game-catalog/` and `/api/v1/feature-flags` (anonymous data the web app loads on start) and still disallows everything else.

## Impact

- `src/TacticusPlanner.Api/Http/RobotsTxt.cs`, its endpoint test, spec `api-robots-txt`.
