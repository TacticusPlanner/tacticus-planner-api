# api-robots-txt Specification

## Purpose

Keeps search engines and AI crawlers off the API host, except the public data the web app needs to render; public pages are on the web app.

## Requirements

### Requirement: The API host asks crawlers to stay out

The API SHALL answer `GET /robots.txt` without authentication with status 200 and content type `text/plain`. The body SHALL be `User-agent: *`, then `Allow: /api/v1/game-catalog/` and `Allow: /api/v1/feature-flags` (the anonymous data the web app loads while a crawler renders its pages), then `Disallow: /`. The route SHALL NOT appear in the OpenAPI document.

#### Scenario: A crawler reads robots.txt

- **WHEN** an anonymous client fetches `/robots.txt` on the API host
- **THEN** it gets 200 `text/plain` that allows the game catalog and feature flags paths and disallows every other path for every crawler
