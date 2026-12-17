# Changelog

## Unreleased | Bluesky overhaul

This is a breaking change from the [original Reddit-based application](https://github.com/hicksj4/fantasy-football-sentiment/tree/4bb940da45176e43fe6e1f48314499e259e3cddb). Restrictions on collecting new discussion data prompted the switch to public Bluesky feeds.

| Area | Original system | Bluesky system |
| --- | --- | --- |
| Collection | Handpicked Reddit snapshots and Reddit integration code | Six public Bluesky feeds with on-demand collection and bounded thread expansion |
| Identity and context | Reddit post and comment IDs, subreddit and thread title | AT post URIs, feed labels and available parent links, with deduplication across feeds |
| Engagement | Displayed Reddit scores could increase or reduce a comment's influence | Likes increase influence with diminishing returns. Zero likes retain baseline weight |
| Storage | `fantasy_sentiment` on host port `55432` | `fantasy_bluesky` on host port `55433`, with a new schema, volume and migration history |
| API and dashboard | Vote-based fields and saved discussion samples | Like-based fields, source links and a manual refresh for the current sample |

### Upgrade notes

1. Keep the old database and its volume. Configure a separate database using the [setup instructions](README.md#quick-start). The new migration history does not convert the earlier schema.
2. Update dependent clients to use `sourceId`, `feedName`, `likeCount`, `likeWeight` and `likeEffect`. Use `sort=likes` when requesting mentions by popularity.
3. Bluesky now samples NFL kickoff through two hours after each game ends. Refreshes combine qualifying posts within a week and keep other weeks separate. The original rolling snapshot remains stored. See [collecting a week](README.md#collecting-a-week) for settings and coverage limits.

The application retains player attribution, target-specific sentiment analysis, fantasy actions and confidence filtering. The [archived datasets](reference/reddit/README.md) preserve the original evidence. Historical benchmark results apply to their labeled examples and do not establish accuracy on Bluesky.
