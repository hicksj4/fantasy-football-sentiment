// Original, unofficial team symbols. All paths use the same shield and a 40 × 42 grid.
import type { ReactNode } from "react";

type Emblem = [field: string, trim: string, symbol: ReactNode];

const emblems: Record<string, Emblem> = {
  ARI: ["#92213c", "#ffba41", <><path d="M9 29 14 8l8 5 5-2-1 7-5 7-6-2z"/><path fill="currentColor" d="m25 17 8 5-11 1z"/><circle cx="21" cy="17" r="2" fill="#231c29"/></>],
  ATL: ["#191b24", "#ef4053", <path d="m5 11 13 4 2-4 3 3 12-3-8 10-4-1-3 11-4-11-4 1z"/>],
  BAL: ["#401b6b", "#d9ba66", <path d="M9 31 15 13q4-5 16-4l-2 7-8 2 6 1-5 5-7 1z"/>],
  BUF: ["#1046a3", "#ff485b", <path d="M6 9q-2 10 8 10l2-3h8l2 3q10 0 8-10-6 9-10 3h-8Q12 18 6 9M12 20l5 10h6l5-10-8 3z"/>],
  CAR: ["#142535", "#24bdf4", <path d="M7 25 11 10l5-1zM13 30l6-20 6-1zM22 30l6-18 5-1z"/>],
  CHI: ["#12233f", "#ff783e", <><circle cx="10" cy="17" r="3"/><circle cx="16" cy="12" r="3"/><circle cx="24" cy="12" r="3"/><circle cx="30" cy="17" r="3"/><path d="M11 26q9-17 18 0 1 5-9 2-10 3-9-2"/></>],
  CIN: ["#ef7223", "#19171c", <path fill="currentColor" d="m6 9 12 15-3-12zM18 8l5 23 3-21zM34 12l-6 13 1-14z"/>],
  CLE: ["#512817", "#ff7935", <path d="M12 17a4 4 0 1 1 4-5l9 10a4 4 0 1 1 4 5 4 4 0 1 1-6 1L12 18a4 4 0 1 1 0-1"/>],
  DAL: ["#152d53", "#b8c9dc", <path d="m11 21 3-11 6 3 6-3 3 11zM5 20q15 7 30 0-3 11-15 7-12 4-15-7"/>],
  DEN: ["#142947", "#ff712b", <path fillRule="evenodd" d="m5 27 11-18 6 9 4-5 9 14zM12 20l4-2 4 2-4-7z"/>],
  DET: ["#09659d", "#c6d9e3", <path d="m7 13 8 5 5-10 5 10 8-5-4 12H11zm5 14h16v3H12z"/>],
  GB: ["#0b4437", "#ffc744", <><path fill="currentColor" d="M7 19 23 9q8 2 10 7L7 21zm0 5 26-5v8L7 30z"/><g fill="#0b4437"><circle cx="20" cy="15" r="2"/><circle cx="15" cy="26" r="1.6"/><circle cx="26" cy="24" r="2"/></g></>],
  HOU: ["#0a2a42", "#fb4857", <path d="M5 10q5 7 11 5l4-4 4 4q6 2 11-5-1 10-10 10l-3 11h-4l-3-11Q6 20 5 10"/>],
  IND: ["#15447e", "#c3d7ed", <path d="M9 10h7v5h-2v6a6 6 0 0 0 12 0v-6h-2v-5h7v11a11 11 0 0 1-22 0z"/>],
  JAX: ["#08636d", "#e8b44e", <path d="M7 12q13-7 26 0l-6 17-3-13-4 4-4-4-3 13z"/>],
  KC: ["#b71932", "#ffca48", <><path d="m9 24 4-13 7 6 7-6 4 13zM10 26h20v3H10z"/><path fill="currentColor" d="m20 7 3 4-3 4-3-4z"/></>],
  LAC: ["#065da8", "#ffdb48", <path fill="currentColor" d="M20 8h10l-9 10h9L11 32l6-11H9z"/>],
  LAR: ["#1643aa", "#ffd34d", <path d="M19 26a8 8 0 1 1-7-14l6-1v5h-6a4 4 0 1 0 3 6h-4v-3h8zm2 0a8 8 0 1 0 7-14l-6-1v5h6a4 4 0 1 1-3 6h4v-3h-8z"/>],
  LV: ["#171920", "#b8c1cd", <path d="m8 8 6 3 13 13 3-3 2 2-3 3 3 3-3 2-3-3-2 2-2-2 2-2L10 13zm24 0-6 3-5 6 3 3 6-7zM16 21l-3 3-3-3-2 2 3 3-3 3 3 2 3-3 2 2 2-2-2-2 3-2z"/>],
  MIA: ["#00767c", "#ff904d", <><circle cx="20" cy="15" r="6" fill="currentColor"/><path d="M6 19q7-4 14 0t14 0v4q-7 4-14 0T6 23zm3 7q5-3 11 0t11 0v3q-5 3-11 0T9 29z"/></>],
  MIN: ["#512681", "#ffd454", <path d="m5 8 8 8q7-6 14 0l8-8q0 10-7 12v6h-6l-2 5-2-5h-6v-6Q5 18 5 8"/>],
  NE: ["#142b4b", "#ff5260", <path d="m8 15 12-7 12 7h-4v11h3v3H9v-3h3V15zm8 2v9h8v-9z" fillRule="evenodd"/>],
  NO: ["#251f1b", "#dfc693", <path fill="currentColor" d="m14 12 15-4v15a5 4 0 1 1-4-4v-5l-7 2v10a5 4 0 1 1-4-4z"/>],
  NYG: ["#163884", "#ee404f", <path d="M7 28V17h6v11zm8 0V12h3V8h4v4h3v16zm12 0V15h6v13z"/>],
  NYJ: ["#095744", "#c2e6d4", <path d="m18 10 2-3 2 3 1 7 10 5v3l-10-2-1 4 3 3H15l3-3-1-4-10 2v-3l10-5z"/>],
  PHI: ["#08545c", "#b9c9cb", <path d="M6 9q10 8 28 4l-5 6H17l10 3-4 4-7-3 4 5-4 2z"/>],
  PIT: ["#202027", "#ffc43c", <path fill="currentColor" d="M6 23h4V11h4q6 12 12 0h4v12h4v4h-4v3h-4v-3H14v3h-4v-3H6zm8 0h12v-6q-6 8-12 0z" fillRule="evenodd"/>],
  SEA: ["#143352", "#96dc3d", <path d="M18 13 20 6l2 7 11 4-8 3h-2l3 11h-4l-2-9-2 9h-4l3-11h-2l-8-3z"/>],
  SF: ["#a0192c", "#e6bd80", <path d="M6 20Q9 7 22 11l3-4 3 3-3 4q5 5 5 13l-8-10L12 31l-4-3 11-13z"/>],
  TB: ["#762434", "#ff5945", <path fillRule="evenodd" d="M9 21a11 11 0 1 1 22 0l-5 3v5H14v-5zm4-5v6h5v-4zm14 0-5 2v4h5z"/>],
  TEN: ["#112d53", "#60caff", <><path fill="#ff565a" d="M7 20Q5 4 23 7l8 4-4 3Q14 8 7 20"/><path d="M11 25Q8 13 21 13q8 0 10 6l-12-1 2 11-7-5-2 4z"/><path fill="currentColor" d="m22 21 9 1-5 2v7l-3-2z"/></>],
  WAS: ["#691935", "#ffcb46", <path fill="currentColor" d="m7 10 13 6 13-6v5l-13 6-13-6zm2 9 11 5 11-5v5l-11 6-11-6z"/>]
};

const aliases: Record<string, string> = { WSH: "WAS", JAC: "JAX", LA: "LAR", OAK: "LV", SD: "LAC" };
const fallback: Emblem = ["#263546", "#9bb0c4", <path d="M9 29Q7 10 31 9q2 21-22 20" />];

export function TeamEmblem({ team, size = 24 }: { team: string; size?: number }) {
  const key = team.toUpperCase();
  const [field, trim, symbol] = emblems[aliases[key] ?? key] ?? fallback;
  return (
    <svg className="team-emblem" aria-hidden="true" width={size} height={size} viewBox="0 0 40 42" fill="#fff" color={trim}>
      <path d="M2 6 20 2l18 4v13q0 12-18 21Q2 31 2 19z" stroke="currentColor" strokeWidth="2.5" fill={field} />
      <path d="m10 30 10 5 10-5-10 8z" fill="currentColor" />
      {symbol}
    </svg>
  );
}
