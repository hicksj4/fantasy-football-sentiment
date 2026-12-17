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

Open [the dashboard](http://localhost:3000) or [the API health endpoint](http://localhost:5044/api/health). On first development startup the API migrates the database, seeds players and aliases, then collects the configured sample. Startup waits for this work. Subsequent launches reuse a complete snapshot for the selected week.

## Collect and inspect a sample

Select **Refresh latest NFL week** on the dashboard, or use the same endpoint from PowerShell.

```powershell
$api = "http://localhost:5044/api/snapshots/bluesky"
Invoke-RestMethod -Method Post -Uri "$api/process"
Invoke-RestMethod -Uri "$api/players?sort=impact&limit=10"
```

### Which comments count

- A post or reply counts if its own creation time falls between a game's opening kickoff and **three hours after the recorded end of that game**, inclusive. Live games stop at the time of collection. Overlapping windows count a post once. Pregame text, gaps between windows and later reactions are excluded, including from parent attribution.
- The collector skips posts with URLs, linked text in Bluesky facets or legacy entities, and external preview cards, including cards attached to quotes. It checks each reply separately. A clean reply can qualify even if the parent contains a link. The excluded parent's text cannot supply the target.
- Collection uses the public ESPN NFL [scoreboard](https://site.api.espn.com/apis/site/v2/sports/football/nfl/scoreboard) and [play logs](https://site.api.espn.com/apis/site/v2/sports/football/nfl/summary?event=401873109). These endpoints are an external dependency. If the schedule or required play timestamps are unavailable, collection stops without widening the window. No ESPN account is needed.
- The collector compares timestamps in UTC and groups games by kickoff date in US Eastern time. A night game's postgame period can cross midnight. Overtime, Saturday games, holidays and rescheduled games follow the play log. Any qualifying NFL game opens a window for all six feeds. This time filter does not establish that a post discusses a specific matchup or that a mentioned player was on the field.
- The dashboard lists the game dates represented in the sample. A missing date among started games, or a failed feed or thread request, marks the result partial. A represented date can still have incomplete coverage.

### Collecting a week

On refresh, `bluesky` looks for the most recent started regular-season or postseason game today or in the preceding 14 days. It collects that NFL week, even if the next week's schedule is already displayed. For example, [2026 Week 14](https://www.nfl.com/schedules/2026/by-week/week-14) had games on December 10, 13 and 14. A Wednesday refresh still targets Week 14 until Week 15 starts.

**Refresh during or shortly after each game day.** The app runs on demand and optionally at startup. It does not poll in the background. A successful refresh rechecks previously sampled posts from that week, adds newly available ones, uses fresh like counts when available and rebuilds the rankings. Each week has its own snapshot. The former rolling sample stays in the database and is excluded from game-week reads.

To request a specific week, use `bluesky-nfl-{season}-{type}-{two-digit week}`. ESPN uses type `2` for the regular season and `3` for the postseason. Older posts may already have disappeared from feeds.

```powershell
$week = "bluesky-nfl-2026-2-14"
Invoke-RestMethod -Method Post -Uri "http://localhost:5044/api/snapshots/$week/process"
Start-Process "http://localhost:3000/?snapshot=$week"
```

### Public feeds

The `Bluesky.Feeds` map in [appsettings.json](backend/FantasySentiment.Api/appsettings.json) pairs display names with canonical AT URIs. The six defaults are [NFL/Fantasy Football](https://bsky.app/profile/shanephallam.draftcountdown.com/feed/aaabrt7bwxtjo), [Fantasy Football Players](https://bsky.app/profile/kentweyrauch.com/feed/aaacy3ccmerxy), [Fantasy Football](https://bsky.app/profile/josephmamone.hashtagfs.com/feed/fantasyfootball), [Fantasy Football Talk](https://bsky.app/profile/jpettice.bsky.social/feed/aaahqdlzmgr6g), [Fantasy Football Creators](https://bsky.app/profile/kentweyrauch.com/feed/aaaccahvous7c) and [NFL+](https://bsky.app/profile/parkermolloy.com/feed/aaai44jkavvrs).

The collector calls `app.bsky.feed.getFeed` with the feed URI and opaque pagination cursor. It expands conversations with `app.bsky.feed.getPostThread`, sharing the thread budget across feeds. Both requests use `https://public.api.bsky.app/xrpc/`. See the [Bluesky feed guide](https://bsky.network/docs/tutorials/viewing-feeds/) and [HTTP API reference](https://endpoints.bsky.app/).

| Root environment variable | Default | Effect |
| --- | ---: | --- |
| `BLUESKY_POSTGAME_MINUTES` | 180 | Minutes after each recorded end of game, from 0 to 360. |
| `BLUESKY_PAGE_SIZE` | 100 | Requested items per feed page, from 1 to 100. |
| `BLUESKY_MAX_PAGES` | 40 | Page limit per feed, from 1 to 50. Stops early after two consecutive pages entirely before the first kickoff. |
| `BLUESKY_MAX_THREADS` | 12 | Conversation expansion limit for the entire run, from 0 to 500. Zero keeps only feed items and their embedded context. |
| `BLUESKY_REPLY_DEPTH` | 3 | Reply depth for expanded threads, from 1 to 10. |

For an existing installation, remove `BLUESKY_LOOKBACK_HOURS` from `.env`, set `BLUESKY_POSTGAME_MINUTES=180` and update the page size and page limit to match the table. Restart the API. Startup applies the additive `GameEvidenceAndSleeper` migration. If startup processing is enabled, the selected week is rebuilt when the saved postgame duration is missing or different. Refresh other saved weeks separately.

The first refresh after upgrading rechecks older records with `app.bsky.feed.getPosts` in batches of 25 if they are missing from current feeds. This catches preview cards that older snapshots stored only as plain text. Unavailable or deleted records cannot be verified and are left out. A failed verification request stops the refresh. Subsequent refreshes can reuse screened records.

Feed ordering, page limits, missing parents and thread truncation can reduce coverage. Each unique AT post URI counts once across feeds, reposts and replies. The first feed that surfaces a conversation supplies its dashboard label. A missing parent cannot supply a player attribution. The API stores the post URI, text, time, likes and available reply links.

If a page or thread fails, a usable sample is labeled partial. Rate limiting or an empty collection ends the request before existing records are replaced. Check the API logs for counts and feed errors. When first collection fails, the dashboard offers a retry.

## How player references are resolved

1. `SleeperService` matches the local catalog to the [Sleeper player directory](https://docs.sleeper.com/#players) by position and normalized full name or full-name alias. It preserves local IDs, stores the Sleeper ID, and adds rostered quarterbacks, running backs, receivers, tight ends and kickers. The roster supplements the curated seed. Newly discovered players require a full name unless a curated alias is already shared. A directory outage leaves existing players available.
2. `PlayerMentionDetector` indexes candidate aliases once per roster. It reserves the longest matching text spans first. In “Tucker Kraft” the word “Tucker” is already occupied, so it cannot create a second target for Tre Tucker. Two separate names such as “Tai Felton and Cody White” remain two targets. A likely unfamiliar name next to a short alias is treated as uncertain.
3. For a shared short name, the resolver checks team abbreviations and nicknames from the weekly schedule. A single matching team gives the attribution method `TeamContext` with confidence 0.85. When there are exactly two eligible surname candidates, timing can break a tie only if one team is within its game or postgame window. This yields `GameWindow` with confidence 0.70. Common ambiguous surnames are excluded from timing alone. “Love is awesome” can resolve to Jordan Love if only Green Bay qualifies. If both Green Bay and Arizona qualify, the same text is flagged. An explicit full name takes precedence regardless of game time.
4. The resolver keeps uncertain references out of the affected players' mentions and scores, including when an unrelated parent would otherwise supply a target. A reply cannot inherit an identification based only on timing. Independent named targets can still count. Expand **Flagged for review** to inspect the evidence and candidates. Generic posts with no player signal are skipped quietly.

5. The full name “Isaiah Likely” remains a normal match. The surname alone needs capitalization and player context such as “Likely caught” or “start Likely”. Probability phrases such as “more likely that” and “least likely to” are ignored.

These confidence values express rule strength. They are not calibrated probabilities. Team assignments use the available roster and may be inaccurate for old weeks or recently traded players. Time alone cannot confirm that someone played. Ordinary language that resembles a name can still be ambiguous.

Once a player is identified, the sentiment analyzer checks for statements directed at that player. In “A is a better player than B” it assigns +0.60 to A and −0.60 to B. A direct “worse than” comparison reverses those signs. Doubting a player will see another snap and rejecting a player's fit can override praise elsewhere in a sentence. The same fit rule can apply to a reply with an inherited target. These rules cover specific constructions and can still miss indirect language or sarcasm.

## Sleeper adds and drops

The dashboard, team tables and player pages show [Sleeper trending players](https://docs.sleeper.com/#trending-players) for the **last 24 hours**, even while viewing an older week. The API requests the top 100 [adds](https://api.sleeper.app/v1/players/nfl/trending/add?lookback_hours=24&limit=100) and [drops](https://api.sleeper.app/v1/players/nfl/trending/drop?lookback_hours=24&limit=100) independently. The number is Sleeper's count and the rank is within its NFL list. A dash means the player is outside that list. N/A means the feed or player mapping is unavailable. Neither case is counted as zero.

Only public player metadata and trend counts come from Sleeper. The app caches the directory under `backend/FantasySentiment.Api/artifacts/sleeper/` for one day and the two trend feeds in memory for 15 minutes. The timestamp shows when the trend lists were fetched. Changes in roster activity have no effect on sentiment. The [Sleeper API terms](https://docs.sleeper.com/) describe free noncommercial use and how to inquire about commercial access.

## Reading the results

**Positive Sentiment** and **Negative Sentiment** sort by `rankingScore = average sentiment × scored count / (scored count + 5)`. This pulls small samples toward zero on both sides. An average of +0.956 from one scored comment ranks at +0.159. An average of +0.688 from seven scored comments ranks at +0.401. The five neutral observations are a ranking choice only. The displayed average and actual counts stay unchanged. Ties use scored count and then player name. Neutral and unscored players remain in **All Snapshot Players**.

**Most Discussed Player** counts all resolved mentions and breaks ties by discussion impact. **Top Positive Impact** selects the highest positive net impact among players with at least two scored comments by default. It can differ from the leader in the positive table because likes affect impact. When upgrading an existing local `.env`, check `DASHBOARD_HIGHLIGHT_MINIMUM_MENTIONS=2`, `DASHBOARD_HIGHLIGHT_MINIMUM_SAMPLE_STRENGTH=0` and `DASHBOARD_HIGHLIGHT_EXCLUDE_LOW_CONFIDENCE=false`. These settings control the highlight only. The scoring thresholds below still apply.

Player pages mark scored comments with a yellow **Scored** pill. Green indicates a positive contribution and red indicates a negative contribution. Neutral and mention-only comments have no directional tint. The team shields are original, unofficial SVG illustrations in [TeamEmblem.tsx](frontend/components/TeamEmblem.tsx).

1. The snapshot processor resolves player names and aliases, then uses reply context for indirect references. It evaluates each player separately with VADER and football language rules.
2. Target confidence must reach 0.50 and semantic confidence must reach 0.45. A mention below either threshold still counts toward discussion volume and detected fantasy actions.
3. Sentiment averages scored mentions. Community sentiment weights each scored mention by its post’s like count. Zero or one like gives weight 1. Higher counts use `min(6, 1 + ln(likes) / 2)` by default. Like effect is the weighted average minus the ordinary average.
4. Discussion impact sums the absolute weighted contributions. Net impact adds signed contributions. Coverage reports the fraction of mentions scored and sample confidence reflects count and total weight.

Link-free news, promotions and analyst posts can still qualify. Likes measure engagement and do not establish agreement. Check individual source posts before treating the scores as representative of fantasy managers.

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

Use `bluesky` for the newest saved NFL week, a specific week key, an offline fixture key or `latest` for reads. The latest endpoint prefers a completed configured default.

| Method | Path | Returns |
| --- | --- | --- |
| GET | `/api/snapshots` | Available samples |
| GET | `/api/snapshots/{key}` | Processing time and counts |
| POST | `/api/snapshots/{key}/process` | Refreshed sample, or reuse with `?skipIfProcessed=true` |
| POST | `/api/snapshots/{key}/rescore` | Reevaluate a saved week using its explicit key, such as `bluesky-nfl-2026-2-14`. Rechecks the NFL schedule and retains saved posts, likes and reply links. Returns 409 if the saved sample or game windows fail validation. |
| GET | `/api/snapshots/{key}/highlights` | Most discussed player and top positive impact. The API retains the negative field for older clients. |
| GET | `/api/snapshots/{key}/players` | All ranked rows unless limited. Use `sort=positive`, `negative`, `most-discussed` or `impact` |
| GET | `/api/snapshots/{key}/flags` | Ambiguous player references, candidates, timestamps and source IDs |
| GET | `/api/sleeper/trends` | Current add and drop counts and ranks keyed by local player ID, fetch time and list sizes |
| GET | `/api/snapshots/{key}/players/{id}` | Player details and influential posts |
| GET | `/api/snapshots/{key}/players/{id}/mentions` | Evidence by disposition, sort, page and page size |
| GET | `/api/snapshots/{key}/teams` | Team summaries |
| GET | `/api/snapshots/{key}/teams/{team}` | Team details |
| GET | `/api/players?search=CMC` | Roster search |

Mention sorting accepts `influence`, `likes` and `confidence`. Post evidence includes `sourceId`, `feedName`, `likeCount` and `likeWeight`. The API uses `totalPosts` for conversation groups and `totalComments` for the text posts and replies analyzed.
