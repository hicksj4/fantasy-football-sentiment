# Fantasy Sentiment Terminal

A local dashboard for player sentiment in public fantasy football discussions on Bluesky. Select a player to see the posts and replies behind a ranking, the parent text when available, and the difference between ordinary and like-weighted sentiment.

## Bluesky overhaul

**This release is a complete overhaul of the original Reddit-based system.** It replaces the data source, collection workflow, database schema and engagement model. The dashboard now refreshes public Bluesky discussions on demand and links each scored post back to its source. The player resolver and fantasy football sentiment rules carry forward.

> [!IMPORTANT]
> **Breaking change for existing installations.** Start with a separate database and the new migration history. Keep the original database and volume intact. Historical Reddit scores and Bluesky likes measure different activity, so their weighted results should be evaluated separately.

See the [breaking changes](CHANGELOG.md) and [original handpicked Reddit data](reference/reddit/README.md). The [original implementation](https://github.com/hicksj4/fantasy-football-sentiment/tree/4bb940da45176e43fe6e1f48314499e259e3cddb) is available for comparison.

## Quick start

Use the .NET 10 SDK specified by `global.json`, PostgreSQL 17 (or Docker Desktop), and Node.js 24 with pnpm 11.19.0. Collection uses the public Bluesky AppView and requires no account or API key.

From the project root, create the configuration once. If these files already exist, keep your settings.

```powershell
if (!(Test-Path .env)) { Copy-Item .env.example .env }
if (!(Test-Path frontend/.env.local)) { Copy-Item frontend/.env.example frontend/.env.local }
```

Set the same local password in `FANTASY_POSTGRES_PASSWORD` and the `Password` field of `DATABASE_URL` in `.env`. The example uses a **new database** called `fantasy_bluesky` on host port `55433` with a separate Docker volume. This version starts a new EF migration history. Keep previous databases and volumes separate. Startup checks for an incompatible migration history and stops without converting those records.

```powershell
docker compose up -d postgres
dotnet restore backend/FantasySentiment.slnx
dotnet run --project backend/FantasySentiment.Api
```

With an existing PostgreSQL installation, create an empty database for this project and set `DATABASE_URL` accordingly. Skip the Compose command.

In a second terminal, start the dashboard.

```powershell
Set-Location frontend
pnpm install --frozen-lockfile
pnpm dev
```

Open [the dashboard](http://localhost:3000) or [the API health endpoint](http://localhost:5044/api/health). On first development startup the API migrates the database, seeds players and aliases, then collects the configured sample. Startup waits for this work. Subsequent launches reuse a complete snapshot.

## Collect and inspect a sample

Select **Refresh Bluesky sample** on the dashboard, or use the same endpoint from PowerShell.

```powershell
$api = "http://localhost:5044/api/snapshots/bluesky"
Invoke-RestMethod -Method Post -Uri "$api/process"
Invoke-RestMethod -Uri "$api/players?sort=impact&limit=10"
```

Each successful refresh **replaces** the current `bluesky` snapshot. Collection runs on demand. A feed provides a limited sample of recent discussion, so refreshing does not build a continuous archive. The dashboard reports the processing timestamp in UTC. Season and week fields for live samples use the ISO calendar.

### Public feeds

The `Bluesky.Feeds` map in [appsettings.json](backend/FantasySentiment.Api/appsettings.json) pairs display names with canonical AT URIs. The six defaults are [NFL/Fantasy Football](https://bsky.app/profile/shanephallam.draftcountdown.com/feed/aaabrt7bwxtjo), [Fantasy Football Players](https://bsky.app/profile/kentweyrauch.com/feed/aaacy3ccmerxy), [Fantasy Football](https://bsky.app/profile/josephmamone.hashtagfs.com/feed/fantasyfootball), [Fantasy Football Talk](https://bsky.app/profile/jpettice.bsky.social/feed/aaahqdlzmgr6g), [Fantasy Football Creators](https://bsky.app/profile/kentweyrauch.com/feed/aaaccahvous7c) and [NFL+](https://bsky.app/profile/parkermolloy.com/feed/aaai44jkavvrs).

The collector calls `app.bsky.feed.getFeed` with the feed URI and opaque pagination cursor. It expands conversations with `app.bsky.feed.getPostThread`, sharing the thread budget across feeds. Both requests use `https://public.api.bsky.app/xrpc/`. See the [Bluesky feed guide](https://bsky.network/docs/tutorials/viewing-feeds/) and [HTTP API reference](https://endpoints.bsky.app/).

| Root environment variable | Default | Effect |
| --- | ---: | --- |
| `BLUESKY_LOOKBACK_HOURS` | 72 | Only include text created within this many hours, from 1 to 720. |
| `BLUESKY_PAGE_SIZE` | 25 | Requested items per feed page, from 1 to 100. |
| `BLUESKY_MAX_PAGES` | 1 | Page limit per feed, from 1 to 50. |
| `BLUESKY_MAX_THREADS` | 12 | Conversation expansion limit for the entire run, from 0 to 500. Zero keeps only feed items and their embedded context. |
| `BLUESKY_REPLY_DEPTH` | 3 | Reply depth for expanded threads, from 1 to 10. |

The time window is a filter. Feed ordering, page limits, missing parents and thread truncation can reduce coverage. Each unique AT post URI counts once across feeds, reposts and replies. The first feed that surfaces a conversation supplies its dashboard label. A missing parent cannot supply a player attribution. The API stores the post URI, text, time, likes and available reply links.

If a page or thread fails, a usable sample is labeled partial. Rate limiting or an empty collection ends the request before existing records are replaced. Check the API logs for counts and feed errors. When first collection fails, the dashboard offers a retry.

## Reading the results

1. The snapshot processor resolves player names and aliases, then uses reply context for indirect references. It evaluates each player separately with VADER and football language rules.
2. Target confidence must reach 0.50 and semantic confidence must reach 0.45. A mention below either threshold still counts toward discussion volume and detected fantasy actions.
3. Sentiment averages scored mentions. Community sentiment weights each scored mention by its post’s like count. Zero or one like gives weight 1. Higher counts use `min(6, 1 + ln(likes) / 2)` by default. Like effect is the weighted average minus the ordinary average.
4. Discussion impact sums the absolute weighted contributions. Net impact adds signed contributions. Coverage reports the fraction of mentions scored and sample confidence reflects count and total weight.

News, links, promotions and analyst posts are included. Likes measure engagement and do not establish agreement. Check individual source posts before treating the scores as representative of fantasy managers.

## Offline mode and testing

Set `SNAPSHOT_DEFAULT_KEY=2026-week-4` for the bundled synthetic sample. Set `SNAPSHOT_PROCESS_ON_STARTUP=false` to require manual imports. To load the sample alongside live data, send `POST /api/snapshots/2026-week-4/process` and open [the synthetic view](http://localhost:3000/?snapshot=2026-week-4).

```powershell
dotnet test backend/FantasySentiment.Tests
Set-Location frontend
pnpm typecheck
pnpm build
```

Backend tests mock the public API and use EF Core in memory. Historical hand-labeled fixtures are confined to language regression testing. They cannot establish Bluesky accuracy. Generated benchmark reports live under `artifacts/benchmark/`.

## API

Use `bluesky`, an offline fixture key or `latest` for reads. The latest endpoint prefers a completed configured default.

| Method | Path | Returns |
| --- | --- | --- |
| GET | `/api/snapshots` | Available samples |
| GET | `/api/snapshots/{key}` | Processing time and counts |
| POST | `/api/snapshots/{key}/process` | Refreshed sample, or reuse with `?skipIfProcessed=true` |
| GET | `/api/snapshots/{key}/highlights` | Positive and negative highlights |
| GET | `/api/snapshots/{key}/players` | Rankings by impact, mentions, waiver activity and other sorts |
| GET | `/api/snapshots/{key}/players/{id}` | Player details and influential posts |
| GET | `/api/snapshots/{key}/players/{id}/mentions` | Evidence by disposition, sort, page and page size |
| GET | `/api/snapshots/{key}/teams` | Team summaries |
| GET | `/api/snapshots/{key}/teams/{team}` | Team details |
| GET | `/api/players?search=CMC` | Roster search |

Mention sorting accepts `influence`, `likes` and `confidence`. Post evidence includes `sourceId`, `feedName`, `likeCount` and `likeWeight`. The API uses `totalPosts` for conversation groups and `totalComments` for the text posts and replies analyzed.
