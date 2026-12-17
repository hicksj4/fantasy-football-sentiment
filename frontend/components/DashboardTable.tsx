import Link from "next/link";
import type { DashboardPlayer, SleeperTrends } from "@/lib/api";
import { TrendValue } from "@/components/SleeperActivity";
import { SentimentEvidence } from "@/components/SentimentEvidence";
import { TeamEmblem } from "@/components/TeamEmblem";

type DashboardTableProps = {
  title: string;
  rows: DashboardPlayer[];
  mode?: "default" | "positive" | "negative" | "compact";
  trends?: SleeperTrends | null;
  snapshotKey?: string;
};

export function DashboardTable({ title, rows, mode = "default", snapshotKey, trends }: DashboardTableProps) {
  const ranked = mode === "positive" || mode === "negative";
  const compact = mode !== "default";
  return (
    <section className={`panel player-table ${mode}`}>
      <div className="panel-heading">
        <h2>{title}</h2>
        <span>{rows.length} tracked</span>
      </div>
      <div className={`table-wrap ${ranked ? "ranking" : ""}`} tabIndex={0} role="region" aria-label={title}>
        <table>
          <thead>
            <tr>
              {ranked && <th>#</th>}
              <th>Player</th>
              {!compact && <><th>Team</th><th>Pos</th></>}
              {!ranked && <th>Mentions</th>}
              {!compact && <th>Share</th>}
              {ranked ? <th title="Average sentiment × scored mentions ÷ (scored mentions + 5)">Rank score</th> : <th>Sentiment</th>}
              {!compact && <th>Community</th>}
              {!ranked && <th>Impact</th>}
              {trends !== undefined && <><th>Adds · 24h</th><th>Drops · 24h</th></>}
            </tr>
          </thead>
          <tbody>
            {rows.map((row, index) => (
              <tr key={row.playerId}>
                {ranked && <td className="rank-number">{index + 1}</td>}
                <td>
                  <Link href={`/players/${row.playerId}${snapshotKey ? `?snapshot=${snapshotKey}` : ""}`}>{row.name}</Link>
                  {compact && <small className="player-meta team-label"><TeamEmblem team={row.team} />{row.team} · {row.position}</small>}
                </td>
                {!compact && <><td>
                  <Link className="team-label" href={`/teams/${row.team}${snapshotKey ? `?snapshot=${snapshotKey}` : ""}`}><TeamEmblem team={row.team} />{row.team}</Link>
                </td>
                <td>{row.position}</td></>}
                {!ranked && <td>{row.mentions}</td>}
                {!compact && <td>{(row.discussionShare * 100).toFixed(1)}%</td>}
                <td>
                  {ranked ? (
                    <span className="score-with-note">
                      <strong className="rank-score">{formatSigned(row.rankingScore)}</strong>
                      <small>Avg {formatSigned(row.sentiment)} · {row.scoredMentionCount}/{row.mentions} scored</small>
                    </span>
                  ) : <SentimentEvidence
                    value={row.sentiment}
                    hasScoredSentiment={row.hasScoredSentiment}
                    scoredMentionCount={row.scoredMentionCount}
                    totalMentionCount={row.totalMentionCount || row.mentions}
                  />}
                </td>
                {!compact && <td>
                  <SentimentEvidence
                    value={row.communitySentiment}
                    hasScoredSentiment={row.hasScoredSentiment}
                    scoredMentionCount={row.scoredMentionCount}
                    totalMentionCount={row.totalMentionCount || row.mentions}
                  />
                </td>}
                {!ranked && <td>
                  <Link
                    className="impact-rank"
                    href={`/players/${row.playerId}${snapshotKey ? `?snapshot=${snapshotKey}` : ""}`}
                    title="How much weighted sentiment-bearing discussion this player generated relative to other players."
                  >
                    <strong>#{row.discussionImpactRank || "—"}</strong>
                    <span>{row.discussionImpactPercentile.toFixed(0)}th pct</span>
                  </Link>
                </td>}
                {trends !== undefined && <>
                  <td><TrendValue trends={trends} playerId={row.playerId} kind="adds" /></td>
                  <td><TrendValue trends={trends} playerId={row.playerId} kind="drops" /></td>
                </>}
              </tr>
            ))}
          </tbody>
        </table>
        {rows.length === 0 && <p className="no-ranking">No qualifying scores in this sample.</p>}
      </div>
    </section>
  );
}

function formatSigned(value: number) {
  return `${value > 0 ? "+" : ""}${value.toFixed(3)}`;
}
