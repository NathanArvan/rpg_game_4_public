import { ActiveConditionDto } from '../contracts/hub-contracts.generated';
import { BattleGrid, Cell } from './pathfinder';
import { sees } from './vision';

/**
 * Hiding (3C PR 4, SPRINT_3C H1–H6) in words, for chips and tooltips. Pure: no Angular. The rules themselves live on the
 * server (enemies can't target a Hidden combatant; spotting is d20 + Perception ≥ 15, automatic when adjacent).
 */

/** The derived Hidden chip's condition id (never a real condition: Hidden is a combatant state). */
export const HIDDEN_ID = 'hidden';

/** The check a spotter makes (`RulesConfig.SpotDifficulty`). */
export const SPOT_DIFFICULTY = 15;

/** What Hidden does, for the chip's tooltip and the Hide button. */
export const HIDDEN_DESCRIPTION =
  `Enemies can't see or target it. Attacking, putting a condition on an enemy or a reaction firing gives it away ` +
  `(its first attack gets +2 to hit); an adjacent enemy spots it at once, others with d20 + Perception ≥ ${SPOT_DIFFICULTY}.`;

/** The Hidden chip (3C PR 4), shown like a condition but with no duration. */
export function hiddenChip(): ActiveConditionDto {
  return {
    condition: {
      id: HIDDEN_ID,
      name: 'Hidden',
      description: HIDDEN_DESCRIPTION,
      harmful: false,
      tags: [],
      modifiers: { accuracy: 0, dodge: 0, attackKind: 'any', damageDealt: 0, damageTaken: null, movement: 0, ap: 0, periodic: null, blocks: [] },
    },
    roundsLeft: 0,
    sourceId: null,
  };
}

/** Hide-type abilities (3C PR 4): tagged "stealth" (the client isn't sent an ability's effects, only its tags). */
export function isHideAbility(ability: { tags: readonly string[] }): boolean {
  return ability.tags.includes('stealth');
}

/**
 * The enemies, of those the planner knows about, that would see `cell` (a Hide there fails if any standing enemy sees it,
 * SPRINT_3C H2), by name. Uses the server's vision rule (rules/vision.ts). With fog on the planner may not know them all.
 */
export function watchersOf(grid: BattleGrid, cell: Cell, enemies: readonly { name: string; cell: Cell; range: number }[]): string[] {
  return enemies.filter(e => sees(grid, e.cell, e.range, cell)).map(e => e.name);
}

/** The Hide button's warning for those watchers: "⚠ Goblin can see you there — Hide will fail". Null for none. */
export function hideWarning(watchers: readonly string[]): string | null {
  if (watchers.length === 0) return null;
  const who = watchers.length === 1 ? `${watchers[0]} can` : watchers.length === 2 ? `${watchers[0]} and ${watchers[1]} can` : `${watchers.length} enemies can`;
  return `⚠ ${who} see you there — Hide will fail`;
}
