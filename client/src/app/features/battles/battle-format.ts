import { BattleCombatant, BattleReport, BattleStats, Swing } from './battle.model';

/** Pure numbers and wording for the battle report (H2.2b, SPRINT_H2_2B V1–V3). */

export type Side = 'party' | 'enemy';

/** Shown where there's nothing to divide by. */
export const NONE = '–';

/** "63%", or "–" when nothing was rolled. */
export function percent(part: number, whole: number): string {
  return whole === 0 ? NONE : `${Math.round(part * 100 / whole)}%`;
}

/** "5 / 8", or '' when nothing was rolled: a battle has few rolls, so a percentage always shows its counts (V3). */
export function counts(part: number, whole: number): string {
  return whole === 0 ? '' : `${part} / ${whole}`;
}

export const decimal = (n: number | null): string => n === null ? NONE : n.toFixed(1);

/** "1 hit", "3 hits". */
export function plural(n: number, one: string, many = `${one}s`): string {
  return `${n} ${n === 1 ? one : many}`;
}

/** The battle's outcome: from the party's side for someone who fought in it, from above for the GM. */
export function outcomeLabel(winningSide: string, fought: boolean): string {
  switch (winningSide) {
    case 'party': return fought ? 'Victory' : 'Party wins';
    case 'enemy': return fought ? 'Defeat' : 'Enemies win';
    case 'draw': return 'Draw';
    case 'retreat': return 'Retreat';
    default: return 'Abandoned';
  }
}

export function outcomeTone(winningSide: string): 'win' | 'loss' | 'draw' {
  return winningSide === 'party' ? 'win' : winningSide === 'enemy' ? 'loss' : 'draw';
}

// ----- Highlights (V1) -----

export interface Highlight {
  label: string;
  names: string;
  value: number;
}

/** The party's best numbers, up to three: "Most damage: Kestrel, 31". A tie names everyone; a best of 0 isn't one. */
export function highlights(party: readonly BattleCombatant[]): Highlight[] {
  const best = (label: string, of: (s: BattleStats) => number): Highlight | null => {
    const value = Math.max(0, ...party.map(c => of(c.stats)));
    if (value === 0) return null;
    return { label, value, names: party.filter(c => of(c.stats) === value).map(c => c.name).join(' and ') };
  };
  return [
    best('Most damage', s => s.damageDealt),
    best('Most healing', s => s.healingDone),
    best('Biggest hit', s => s.biggestHit),
    best('Most attacks dodged', s => s.missesAgainst),
  ].filter(h => h !== null).slice(0, 3);
}

// ----- Both sides compared (V3) -----

export interface SideTotals {
  damageDealt: number;
  attacksRolled: number;
  hits: number;
  expectedHits: number;
  attacksWasted: number;
  healingDone: number;
  falls: number;
}

export const wastedCount = (s: BattleStats): number => s.attacksWasted.reduce((sum, w) => sum + w.count, 0);

export function sideTotals(combatants: readonly BattleCombatant[], side: Side): SideTotals {
  const stats = combatants.filter(c => c.side === side).map(c => c.stats);
  const sum = (of: (s: BattleStats) => number) => stats.reduce((total, s) => total + of(s), 0);
  return {
    damageDealt: sum(s => s.damageDealt),
    attacksRolled: sum(s => s.attacksRolled),
    hits: sum(s => s.hits),
    expectedHits: sum(s => s.expectedHits),
    attacksWasted: sum(wastedCount),
    healingDone: sum(s => s.healingDone),
    falls: sum(s => s.falls),
  };
}

// ----- The combatant table (V3) -----

export type SortKey = 'name' | 'dealt' | 'taken' | 'hit' | 'dodge' | 'd20' | 'healing' | 'falls';

/** What a column sorts by; null (nothing rolled) always goes last. */
function sortValue(c: BattleCombatant, key: SortKey): number | string | null {
  const s = c.stats;
  switch (key) {
    case 'name': return c.name;
    case 'dealt': return s.damageDealt;
    case 'taken': return s.damageTaken;
    case 'hit': return s.attacksRolled ? s.hits / s.attacksRolled : null;
    case 'dodge': return s.attacksAgainst ? s.missesAgainst / s.attacksAgainst : null;
    case 'd20': return s.d20Average;
    case 'healing': return s.healingDone;
    case 'falls': return s.falls;
  }
}

/** A sorted copy; equal rows keep their order, and "Unseen enemies" stays last. */
export function sortCombatants(rows: readonly BattleCombatant[], key: SortKey, descending: boolean): BattleCombatant[] {
  return [...rows].sort((a, b) => {
    if (a.unseen !== b.unseen) return a.unseen ? 1 : -1;
    const x = sortValue(a, key), y = sortValue(b, key);
    if (x === null || y === null) return x === y ? 0 : x === null ? 1 : -1;
    const order = typeof x === 'string' ? x.localeCompare(y as string) : x - (y as number);
    return descending ? -order : order;
  });
}

// ----- Rounds (V3) -----

export interface RoundDamage {
  round: number;
  party: number;
  enemy: number;
  /** Who dropped to 0 HP in it; someone who fell twice is named once. */
  partyFell: string[];
  enemyFell: string[];
}

export function roundDamage(report: Pick<BattleReport, 'combatants' | 'roundDetails'>): RoundDamage[] {
  const byId = new Map(report.combatants.map(c => [c.id, c]));
  return report.roundDetails.map(r => {
    const of = (side: Side) => r.combatants.filter(c => byId.get(c.id)?.side === side);
    const dealt = (side: Side) => of(side).reduce((sum, c) => sum + c.damageDealt, 0);
    const fell = (side: Side) => of(side).filter(c => c.falls > 0).map(c => byId.get(c.id)!.name);
    return { round: r.roundNumber, party: dealt('party'), enemy: dealt('enemy'), partyFell: fell('party'), enemyFell: fell('enemy') };
  });
}

/** The top of a whole-number axis from 0, and the step between its ticks (at most five). */
export function niceScale(max: number): { top: number; step: number } {
  const steps = [1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000];
  const step = steps.find(s => max <= s * 4) ?? Math.ceil(max / 4);
  return { step, top: Math.max(step, Math.ceil(max / step) * step) };
}

// ----- Details -----

const SWING_NAMES: Record<string, string> = {
  high_ground: 'High ground', ambush: 'Ambush', channeling: 'Channeling', conditions: 'Conditions', traits: 'Traits', reaction: 'Parry',
};

/** What each modifier decided (M6): "High ground turned 2 misses into hits". */
export function swingLines(swings: readonly Swing[]): string[] {
  return swings.flatMap(s => {
    const name = SWING_NAMES[s.modifier] ?? s.modifier;
    return [
      s.hitsGained && `${name} turned ${plural(s.hitsGained, 'miss into a hit', 'misses into hits')}`,
      s.hitsLost && `${name} turned ${plural(s.hitsLost, 'hit into a miss', 'hits into misses')}`,
      s.hitsAvoided && `${name} made ${plural(s.hitsAvoided, 'attack', 'attacks')} miss them`,
      s.hitsSuffered && `${name} let ${plural(s.hitsSuffered, 'attack', 'attacks')} hit them`,
    ].filter((line): line is string => !!line);
  });
}

const WASTED_REASONS: Record<string, string> = {
  target_defeated: 'target already down',
  out_of_melee_reach: 'out of reach',
  out_of_range: 'out of range',
  no_line_of_sight: 'no line of sight',
  no_targets: 'nobody in range',
  target_hidden: 'target hidden',
  target_escaped: 'target got away',
  not_channeling: 'not on a ley point',
};

/** "1 (no line of sight)", "3 (2 out of reach, 1 no line of sight)". */
export function wastedLabel(s: BattleStats): string {
  const reason = (id: string) => WASTED_REASONS[id] ?? id.replace(/_/g, ' ');
  const why = s.attacksWasted.length === 1
    ? reason(s.attacksWasted[0].reason)
    : s.attacksWasted.map(w => `${w.count} ${reason(w.reason)}`).join(', ');
  return `${wastedCount(s)} (${why})`;
}

const STATUS: Record<string, string> = { downed: 'Down', stable: 'Stable', dead: 'Dead', escaped: 'Escaped' };

/** "15 / 20 HP", "Dead", "Stable"; '' for unseen enemies. */
export function endLabel(c: BattleCombatant): string {
  if (c.status === null) return '';
  return STATUS[c.status] ?? `${c.endHp} / ${c.maxHp} HP`;
}
