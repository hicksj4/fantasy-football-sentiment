import { RefreshBluesky } from "@/components/RefreshBluesky";
import { TeamEmblem } from "@/components/TeamEmblem";
import { DashboardTable } from "@/components/DashboardTable";
import { SleeperNote } from "@/components/SleeperActivity";
import { PostSource } from "@/components/PostSource";
import { getTrends, type ResolutionFlag } from "@/lib/api";
import { HighlightCards } from "@/components/HighlightCards";
import { MetricCard } from "@/components/MetricCard";
import { PlayerSearch } from "@/components/PlayerSearch";
import { SentimentEvidence } from "@/components/SentimentEvidence";
import { getJson, type AnalysisSnapshot, type DashboardHighlights, type DashboardPlayer, type TeamSummary } from "@/lib/api";
import Link from "next/link";

type PageProps = {
  searchParams: Promise<{ snapshot?: string }>;
};

export default async function Home({ searchParams }: PageProps) {
  const params = await searchParams;
  const snapshotKey = params.snapshot ?? "latest";

  const snapshots = await getJson<AnalysisSnapshot[]>("/api/snapshots");
  const gameWeeks = snapshots.filter(row => row.status === "Processed" && row.key.startsWith("bluesky-nfl-"));
  const available = snapshots.some(row =>
    row.status === "Processed" && (snapshotKey === "latest" || row.key === snapshotKey ||
      (snapshotKey === "bluesky" && gameWeeks.length > 0))
  );
  if (!available) {
    return (
      <main>
        <section className="panel">
          <h1>Discussion snapshot unavailable</h1>
          <p>Collect Bluesky posts and replies from kickoff through the postgame window for the most recent NFL week.</p>
          <RefreshBluesky />
        </section>
      </main>
    );
  }

  const snapshot = await getJson<AnalysisSnapshot>(`/api/snapshots/${snapshotKey}`);
  const base = `/api/snapshots/${snapshot.key}`;
  const [highlights, impactPlayers, positive, negative, allPlayers, teams, trends, flags] = await Promise.all([
    getJson<DashboardHighlights>(`${base}/highlights`),
    getJson<DashboardPlayer[]>(`${base}/players?sort=impact&limit=10`),
    getJson<DashboardPlayer[]>(`${base}/players?sort=positive`),
    getJson<DashboardPlayer[]>(`${base}/players?sort=negative`),
    getJson<DashboardPlayer[]>(`${base}/players?sort=most-discussed`),
    getJson<TeamSummary[]>(`${base}/teams`),
    getTrends(snapshot.key),
    getJson<ResolutionFlag[]>(`${base}/flags`)
  ]);

  const topImpact = impactPlayers[0];
  const isBluesky = snapshot.key.startsWith("bluesky-nfl-");
  const processedAt = snapshot.processedAt ? new Date(snapshot.processedAt).toLocaleString("en-US", { timeZone: "UTC", dateStyle: "short", timeStyle: "short" }) + " UTC" : "Pending";

  return (
    <main>
      <header className="terminal-header snapshot-terminal-header">
        <div>
          <p className="eyebrow">FANTASY FOOTBALL SENTIMENT TERMINAL</p>
          <h1 className="terminal-title">Fantasy football discussion</h1>
          <p className="snapshot-subtitle">{isBluesky
            ? "Posts and replies from kickoff through the postgame window. Dates show games with sampled discussion in Eastern time."
            : "Offline discussion sample."}</p>
        </div>
      </header>

      <div className="dashboard-controls snapshot-controls">
        <section className="snapshot-banner" aria-label="Selected snapshot">
          <div>
            <span>{isBluesky ? "BLUESKY" : "OFFLINE"}</span>
            <strong>{snapshot.name}</strong>
          </div>
          <div>
            <span>SNAPSHOT</span>
            <strong>{snapshot.status}</strong>
          </div>
        </section>
        <div>
          <PlayerSearch snapshotKey={snapshot.key} />
          <RefreshBluesky />
        </div>
      </div>

      {gameWeeks.length > 1 && (
        <nav aria-label="Saved NFL weeks" className="time-filters">
          {gameWeeks.map(week => (
            <Link key={week.key} href={`/?snapshot=${week.key}`} aria-current={week.key === snapshot.key ? "page" : undefined}>
              {week.season} {week.key.includes("-3-") ? "Postseason " : ""}Week {week.week}
            </Link>
          ))}
        </nav>
      )}

      <HighlightCards highlights={highlights} snapshotKey={snapshot.key} />

      <section className="metrics-grid">
        <MetricCard label="Posts and replies" value={snapshot.totalComments} detail={`${snapshot.totalPosts} threads`} />
        <MetricCard label="Player mentions" value={snapshot.totalPlayerMentions} detail={`${snapshot.uniquePlayersMentioned} players`} />
        <MetricCard
          label="Top discussion impact"
          value={topImpact ? `#${topImpact.discussionImpactRank}` : "—"}
          detail={topImpact ? `${topImpact.name} • ${topImpact.discussionImpactPercentile.toFixed(0)}th percentile` : "No data"}
        />
        <MetricCard label="Processed" value={processedAt} detail={`${snapshot.commentsPerSecond.toFixed(1)} comments/sec`} />
      </section>

      <div className="ranking-guide">
        <p>Rank score weights average sentiment by the number of scored comments. A single opinion carries less weight than repeated praise or criticism.</p>
        <SleeperNote trends={trends} />
      </div>
      <section className="dashboard-grid">
        <DashboardTable title="Positive Sentiment" rows={positive} mode="positive" trends={trends} snapshotKey={snapshot.key} />
        <DashboardTable title="Negative Sentiment" rows={negative} mode="negative" trends={trends} snapshotKey={snapshot.key} />
        <DashboardTable title="Discussion Impact" rows={impactPlayers} mode="compact" trends={trends} snapshotKey={snapshot.key} />
        <DashboardTable title="Most Discussed" rows={allPlayers.slice(0, 8)} mode="compact" trends={trends} snapshotKey={snapshot.key} />
      </section>

      {flags.length > 0 && (
        <details className="panel flag-review">
          <summary>Flagged for review · {flags.length} comments</summary>
          <p>Unclear references are excluded from player scores. Explicit names elsewhere in a comment can still count.</p>
          <div>
            {flags.map(flag => (
              <article key={flag.sourceId}>
                <strong>{flag.resolutionIssue}</strong>
                <p>{flag.body}</p>
                <time dateTime={flag.createdAt}>{new Date(flag.createdAt).toUTCString()}</time>
                <PostSource post={{ ...flag, postTitle: "Discussion" }} />
              </article>
            ))}
          </div>
        </details>
      )}
      <div className="all-players-table">
        <DashboardTable title="All Snapshot Players" rows={allPlayers} trends={trends} snapshotKey={snapshot.key} />
      </div>

      <section className="panel">
        <div className="panel-heading">
          <h2>Team Sentiment</h2>
          <span>{teams.length} teams</span>
        </div>
        <div className="team-grid">
          {teams.map((team) => (
            <Link className="team-row" href={`/teams/${team.team}?snapshot=${snapshot.key}`} key={team.team}>
              <strong><TeamEmblem team={team.team} size={36} />{team.team}</strong>
              <span>{team.mentions} mentions</span>
              <SentimentEvidence
                value={team.sentiment}
                hasScoredSentiment={team.hasScoredSentiment}
                scoredMentionCount={team.scoredMentionCount}
                totalMentionCount={team.totalMentionCount || team.mentions}
              />
              <span>{(team.buzz * 100).toFixed(1)}% share</span>
            </Link>
          ))}
        </div>
      </section>
    </main>
  );
}
