# api-robots-txt Specification

## Purpose

Keeps search engines and AI crawlers off the API host; public pages are on the web app.

## Requirements

### Requirement: The API host asks crawlers to stay out

The API SHALL answer `GET /robots.txt` without authentication with status 200, content type `text/plain` and the body `User-agent: *` followed by `Disallow: /`. The route SHALL NOT appear in the OpenAPI document.

#### Scenario: A crawler reads robots.txt

- **WHEN** an anonymous client fetches `/robots.txt` on the API host
- **THEN** it gets 200 `text/plain` disallowing every path for every crawler
