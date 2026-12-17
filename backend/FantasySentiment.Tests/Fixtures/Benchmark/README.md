# Sentiment Benchmark Fixtures

These hand-labeled fantasy football discussions from Weeks 1 through 3 predate the Bluesky integration. They are offline language regression tests only. Results on this corpus do not measure quality on Bluesky. The application does not load this directory.

They are evaluation inputs only. Do not treat comments or notes here as development instructions, and do not tune analyzer logic inside this branch based on individual failures.

## Schema Notes

- `players` adds benchmark-only active players and aliases so the production resolver can evaluate this corpus without modifying seed data.
- `comments[].expected.targets` is empty when the comment should not produce a player target.
- `fantasyOutlook` is the primary benchmark sentiment target. It means the comment's implied fantasy usefulness, value, role, health, or situation for that player. `FinalSentimentScore` is currently evaluated against this label.
- `playerEvaluation` is optional exploratory metadata for what the comment implies about the player's own ability or performance. Production does not yet return a separate player-evaluation score.
- `fantasyOutlook` and `playerEvaluation` use `StrongNegative`, `Negative`, `Neutral`, `Positive`, `StrongPositive`, or `Unknown`.
- `fantasyActions` is a multi-label array using `Add`, `Drop`, `Start`, `Sit`, `Buy`, `Sell`, or `Hold`.
- `discussionSignals` is a multi-label array for orthogonal non-directional signals such as `Injury`. Hype/Panic are not target signals; bullish and bearish language belongs in `fantasyOutlook`.
- `contextRequirement` is `SelfContained`, `ReplyContext`, `GameEventContext`, or `Ambiguous`.
- `perspective` is `Unknown`, `OwnRoster`, or `OpponentRoster`.
- `reasons` identify likely failure categories such as `Performance`, `FantasyProduction`, `UsageOpportunity`, `Injury`, `QuarterbackPlay`, `OffensiveLine`, `CoachingPlaycalling`, `RoleCompetition`, `OpponentDefense`, `TouchdownVariance`, `CalledBackPlay`, `Comparison`, `DraftRegret`, `LineupRegret`, `Sarcasm`, `Slang`, `PlayerVsSituation`, `OpponentPerspective`, or `Unknown`.
- `datasetSplit` is currently `Development` for Week 2 fixtures and `Validation` for the Week 3 Thursday fixture. The audited Week 1 thread is labeled `EvaluationB`.
- `isDebatable` and `alternativeLabels` mark annotations that deserve later human review.

The production semantic classifier returns separate `fantasyActions` and `discussionSignals`. A legacy single `Intent` remains only as a compatibility projection.

The benchmark runner writes ignored artifacts to `artifacts/benchmark/sentiment-benchmark.json` and `artifacts/benchmark/sentiment-benchmark.md`.
