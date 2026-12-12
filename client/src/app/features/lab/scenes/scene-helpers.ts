import { AttackResult, CombatantDto, PlanningCombatantDto, QueuedActionDto } from '../../../contracts/hub-contracts.generated';
import { makeAttack, makeEffect, makeMove, makePlanningCombatant, makeQueue, makeQueuedAction } from '../../../testing/builders';

/**
 * Small helpers for writing scenes: they fill in combatant names from the scene's cast, so a scene reads as a script.
 * `const s = scriptFor(cast)` then `s.walk('c1', [8, 10], [7, 11])`, `s.strike('c1', 'c3', { hit: true, … })`.
 */
export function scriptFor(cast: CombatantDto[]) {
  const names: Record<string, string> = Object.fromEntries(cast.map(c => [c.id, c.characterName]));
  return {
    names,
    queue: (id: string, maxAp: number, ...actions: Partial<QueuedActionDto>[]) =>
      makeQueue({ combatantId: id, combatantName: names[id], maxAp, actions: actions.map(a => makeQueuedAction(a)) }),
    walk: (id: string, ...cells: [number, number][]) =>
      makeMove({ combatantId: id, combatantName: names[id], path: cells.map(([x, y]) => ({ x, y })) }),
    strike: (attackerId: string, targetId: string, a: Partial<AttackResult>) =>
      makeAttack({ attackerId, attackerName: names[attackerId], targetId, targetName: names[targetId], ...a }),
    defends: (id: string) => makeEffect({ combatantId: id, effectType: 'defend', description: `${names[id]} defends` }),
  };
}

/** The planning rows for a cast (what `PlanningPhaseStarted` carries), with per-combatant extras (conditions, budgets…). */
export function planningRowsFor(cast: CombatantDto[], extras: Record<string, Partial<PlanningCombatantDto>> = {}): PlanningCombatantDto[] {
  return cast.map(({ characterId, ...c }) => makePlanningCombatant({ ...c, ...extras[c.id] }));
}

/** A map of `width` × `height` cells, each given by `cell(x, y)` (terrain codes, or heights). */
export function rows(width: number, height: number, cell: (x: number, y: number) => string): string[] {
  return Array.from({ length: height }, (_, y) => Array.from({ length: width }, (_, x) => cell(x, y)).join(''));
}

export function heightGrid(width: number, height: number, level: (x: number, y: number) => number): number[][] {
  return Array.from({ length: height }, (_, y) => Array.from({ length: width }, (_, x) => level(x, y)));
}
