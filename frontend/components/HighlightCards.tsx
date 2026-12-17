import { PostSource } from "@/components/PostSource";
import { TeamEmblem } from "@/components/TeamEmblem";
import Link from "next/link";
import type { DashboardHighlightPlayer, DashboardHighlights } from "@/lib/api";
import { ScorePill } from "@/components/ScorePill";

type HighlightCardsProps = {
  highlights: DashboardHighlights;
  snapshotKey: string;
};

type HighlightCardProps = {
  title: string;
  snapshotKey: string;
  player: DashboardHighlightPlayer | null;
  tone: "positive" | "discussion";
  minimumScored?: number;
};

export function HighlightCards({ highlights, snapshotKey }: HighlightCardsProps) {
  return (
    <section className="highlight-grid" aria-label="Sentiment highlights">
      <HighlightCard snapshotKey={snapshotKey} title="Most Discussed Player" player={highlights.mostDiscussed} tone="discussion" />
      <HighlightCard snapshotKey={snapshotKey} title="Top Positive Impact" player={highlights.positive} tone="positive" minimumScored={highlights.eligibility.minimumMentions} />
    </section>
  );
}

function HighlightCard({ title, player, tone, snapshotKey, minimumScored }: HighlightCardProps) {
  if (!player) {
    return (
      <article className={`highlight-card ${tone}`}>
        <div className="highlight-kicker">{title}</div>
        <div className="highlight-empty">
          <strong>{tone === "discussion" ? "No player mentions found." : "No qualifying positive impact."}</strong>
          {tone === "positive" && <span>Requires positive net impact and at least {minimumScored} scored comments.</span>}
        </div>
      </article>
    );
  }

  const influence = player.topInfluence;
  const scored = player.hasScoredSentiment;

  return (
    <article className={`highlight-card ${tone}`}>
      <div className="highlight-topline">
        <div>
          <div className="highlight-kicker">{title}</div>
          <Link className="highlight-name" href={`/players/${player.playerId}?snapshot=${encodeURIComponent(snapshotKey)}`}>
            {player.name}
          </Link>
          <div className="highlight-meta">{player.team} • {player.position}</div>
        </div>
        <TeamEmblem team={player.team} size={80} />
      </div>

      <p className="highlight-summary">
        {tone === "discussion"
          ? "Most mentions across all posts and replies, including unscored mentions."
          : `Highest net impact after weighting by likes, with at least ${minimumScored} scored comments.`}
      </p>

      <div className="highlight-stats">
        <div>
          <span>Mentions</span>
          <strong>{player.mentions}</strong>
          <small>{player.scoredMentionCount} scored</small>
        </div>
        <div>
          <span title="Average across scored comments">Sentiment</span>
          {scored ? <ScorePill value={player.sentiment} kind="change" /> : "—"}
        </div>
        <div>
          <span title="Average weighted by Bluesky likes">Community</span>
          {scored ? <ScorePill value={player.communitySentiment} kind="change" /> : "—"}
        </div>
        <div>
          <span>Net impact</span>
          {scored ? <ScorePill value={player.impact} kind="change" /> : "—"}
        </div>
      </div>

      <div className="influence-block">
        <div className="influence-heading">Most influential</div>
        {influence ? (
          <>
            <blockquote>{influence.commentExcerpt}</blockquote>
            <div className="influence-metrics">
              <span>{influence.likeCount} likes</span>
              <span>Sentiment {formatSigned(influence.sentiment)}</span>
              <span>
                Impact {formatSigned(influence.sentimentContribution)}
                <span
                  className="info-dot"
                  title="This is how much this comment contributes to the player's community sentiment after weighting by Bluesky likes."
                  aria-label="Impact explanation"
                >
                  i
                </span>
              </span>
            </div>
            <PostSource post={influence} />
          </>
        ) : (
          <p className="influence-empty">No qualifying comment in this window.</p>
        )}
      </div>
    </article>
  );
}

function formatSigned(value: number) {
  return `${value > 0 ? "+" : ""}${value.toFixed(2)}`;
}
