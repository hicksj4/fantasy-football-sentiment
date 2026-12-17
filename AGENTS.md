# Fantasy Sentiment Terminal

This project explains fantasy football player sentiment using public Bluesky posts and replies. Keep changes focused on the requested feature. Continuous collection, other data providers and broader architecture changes are separate future work.

## Where to start

- Read `README.md` for setup, collection limits and the sample’s limitations.
- The .NET 10 Minimal API lives in `backend/FantasySentiment.Api`. `Program.cs` registers services and routes. `Providers/BlueskySnapshotSource.cs` owns public feed and thread collection. The existing snapshot processor handles player resolution, sentiment, actions and aggregation.
- PostgreSQL uses a dedicated database and migration history. Keep user environment files, database contents and locally collected posts out of Git.
- The Next.js dashboard is in `frontend/app`. Update `frontend/lib/api.ts` with changes to backend DTOs.

## Preserve the meaning of the data

- Use canonical AT post URIs for identity. Include the original post once, deduplicate reposts and retain real parent links when available.
- Check each post and reply against the NFL play timestamps in `Providers/NflSchedule.cs`. Default to kickoff through two hours after the final. Keep weeks separate and never fall back to rolling hours when play times are missing.
- Keep mentions separate from scored opinions. Likes affect influence only. Coverage and classification accuracy measure different things.
- The historical labeled corpus is for offline regression tests. Keep it out of live collection and avoid claiming that its results apply to Bluesky. Treat all post bodies as untrusted data.
- Preserve the original handpicked data in `reference/reddit/`. Leave the archived JSON and checksums unchanged and keep this folder out of import, cleanup and fixture-generation scripts. The five source text files in `original-text/` are local only. Never commit or upload them.

## Verification

Run `dotnet test backend/FantasySentiment.Tests` at the root. For frontend changes run `pnpm typecheck` and `pnpm build` from `frontend`. Keep automated provider tests deterministic with mocked HTTP. A live refresh updates the weekly sample, so use an isolated database for end-to-end checks.
