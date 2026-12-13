## Why

`/robots.txt` on the API host answered 401 (the authenticated fallback policy), which crawlers read as "no rules", so search engines and AI crawlers may crawl and list API URLs. The public pages live on the web app, which now serves its own robots.txt and sitemap.

## What Changes

- The API serves `/robots.txt` without sign-in: `User-agent: *` / `Disallow: /`, as plain text, outside the OpenAPI document.

## Impact

- `src/TacticusPlanner.Api/Http/RobotsTxt.cs`, `Program.cs`; test in `RobotsTxtEndpointTests`.
