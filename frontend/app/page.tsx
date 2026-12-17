import { RefreshBluesky } from "@/components/RefreshBluesky";
import { DashboardTable } from "@/components/DashboardTable";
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

  const [snapshot, highlights, impactPlayers, waivers, panic, mostDiscussed, allPlayers, teams] = await Promise.all([
    getJson<AnalysisSnapshot>(`/api/snapshots/${snapshotKey}`),
    getJson<DashboardHighlights>(`/api/snapshots/${snapshotKey}/highlights`),
    getJson<DashboardPlayer[]>(`/api/snapshots/${snapshotKey}/players?sort=impact&limit=10`),
    getJson<DashboardPlayer[]>(`/api/snapshots/${snapshotKey}/players?sort=waivers&limit=8`),
    getJson<DashboardPlayer[]>(`/api/snapshots/${snapshotKey}/players?sort=panic&limit=8`),
    getJson<DashboardPlayer[]>(`/api/snapshots/${snapshotKey}/players?sort=most-discussed&limit=8`),
    getJson<DashboardPlayer[]>(`/api/snapshots/${snapshotKey}/players?sort=most-discussed&limit=100`),
    getJson<TeamSummary[]>(`/api/snapshots/${snapshotKey}/teams`)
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

      <section className="dashboard-grid">
        <DashboardTable title="Discussion Impact" rows={impactPlayers} snapshotKey={snapshot.key} />
        <DashboardTable title="Waiver / Add Buzz" rows={waivers} mode="waiver" snapshotKey={snapshot.key} />
        <DashboardTable title="Drop / Sit / Sell Buzz" rows={panic} mode="panic" snapshotKey={snapshot.key} />
        <DashboardTable title="Most Discussed" rows={mostDiscussed} snapshotKey={snapshot.key} />
      </section>

      <div className="all-players-table">
        <DashboardTable title="All Snapshot Players" rows={allPlayers} snapshotKey={snapshot.key} />
      </div>

      <section className="panel">
        <div className="panel-heading">
          <h2>Team Sentiment</h2>
          <span>{teams.length} teams</span>
        </div>
        <div className="team-grid">
          {teams.map((team) => (
            <Link className="team-row" href={`/teams/${team.team}?snapshot=${snapshot.key}`} key={team.team}>
              <strong>{team.team}</strong>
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
