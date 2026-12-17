import type { SleeperTrends } from "@/lib/api";

type Props = { trends?: SleeperTrends | null; playerId: number };

export function TrendValue({ trends, playerId, kind }: Props & { kind: "adds" | "drops" }) {
  const player = trends?.players[playerId];
  const entry = player?.[kind];
  const size = kind === "adds" ? trends?.addListSize : trends?.dropListSize;
  if (!entry) {
    const reason = size == null ? "Feed unavailable" : !player ? "Player not mapped" : `Outside top ${size}`;
    return <span className="trend-missing" title={reason} aria-label={reason}>{size == null || !player ? "N/A" : "—"}</span>;
  }
  return (
    <span className={`trend-value ${kind}`} title={`${entry.count.toLocaleString("en-US")} ${kind} in 24 hours · #${entry.rank} on Sleeper`}>
      {entry.count.toLocaleString("en-US")} <small>#{entry.rank}</small>
    </span>
  );
}

export function SleeperNote({ trends }: Pick<Props, "trends">) {
  if (trends === undefined) return null;
  const asOf = trends && new Date(trends.asOf).toLocaleString("en-US", { timeZone: "UTC", dateStyle: "medium", timeStyle: "short" });
  return (
    <p className="sleeper-note">
      <a href="https://docs.sleeper.com/#trending-players" target="_blank" rel="noopener noreferrer">Sleeper ↗</a>
      {" · "}NFL adds and drops over the last 24 hours{asOf && ` as of ${asOf} UTC`}. These counts are independent of the selected week.
      {" "}A dash means outside the published list. N/A means unavailable or unmapped.
    </p>
  );
}

export function SleeperActivity({ trends, playerId }: Props) {
  if (trends === undefined) return null;
  return (
    <section className="panel sleeper-activity" aria-label="Sleeper roster activity">
      <strong>Roster activity</strong>
      <span>Adds <TrendValue playerId={playerId} trends={trends} kind="adds" /></span>
      <span>Drops <TrendValue playerId={playerId} trends={trends} kind="drops" /></span>
      <SleeperNote trends={trends} />
    </section>
  );
}
