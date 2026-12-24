import {
  ActionStatsDto, BattleCombatantDto, BattleInsightDto, BattleListDto, BattleReportDto, BattleRoundCombatantDto, BattleRoundDto, BattleStatsDto,
  BattleSummaryDto, SwingDto, WastedCountDto,
} from '../../contracts/api-contracts.generated';

/**
 * The battle report as the server really sends it (H2.2b): the generated types mark every field optional and every string
 * nullable, so these put back which ones can be null.
 */
type Solid<T> = { [K in keyof T]-?: NonNullable<T[K]> };
type With<T, O> = Omit<Solid<T>, keyof O> & O;

export type ActionStats = Solid<ActionStatsDto>;
export type Swing = Solid<SwingDto>;
export type WastedCount = Solid<WastedCountDto>;
/** A line about a party character's choices (I1); `tone` is what it says about them. */
export type Insight = With<BattleInsightDto, { tone: 'good' | 'bad' | 'neutral' }>;
export type RoundCombatant = Solid<BattleRoundCombatantDto>;

export type BattleStats = With<BattleStatsDto, {
  /** Null without a roll. */
  d20Average: number | null;
  attacksWasted: WastedCount[];
  actions: ActionStats[];
  swings: Swing[];
}>;

/** One row of the report. "Unseen enemies" (`unseen`) has no profile, status or HP. */
export type BattleCombatant = With<BattleCombatantDto, {
  side: 'party' | 'enemy';
  profileId: string | null;
  profileName: string | null;
  status: string | null;
  startHp: number | null;
  endHp: number | null;
  maxHp: number | null;
  stats: BattleStats;
  /** Up to three, the most telling first; none for enemies. */
  insights: Insight[];
}>;

export type BattleRound = With<BattleRoundDto, { combatants: RoundCombatant[] }>;

type Place = { presetId: string | null; mapId: string | null; mapName: string | null };
export type BattleReport = With<BattleReportDto, Place & { combatants: BattleCombatant[]; roundDetails: BattleRound[] }>;
export type BattleSummary = With<BattleSummaryDto, Place>;
export type BattleList = With<BattleListDto, { battles: BattleSummary[] }>;
