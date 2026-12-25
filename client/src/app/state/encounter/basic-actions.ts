import { AbilityDto, PlannedActionEntry } from '../../contracts/hub-contracts.generated';
import { MELEE_REACH, apCost, entry } from './plan-queue';

/**
 * The basic attacks and Stabilize as abilities everyone has, so the ability bar, arming, target highlights and hints
 * treat them like any other. Client only: they're armed under their action type (`melee_attack`, `ranged_attack`,
 * `stabilize`), and queued as that plain action, never as an `ability` ({@link armedEntry}). Clicking an enemy, or a
 * downed ally in reach, with nothing armed is still the shortcut.
 */

/** The targeting range of a basic ranged attack: it has none, only line of sight limits it. */
export const UNLIMITED_RANGE = 0;

export const STABILIZE = 'stabilize';

const ICONS: Readonly<Record<string, string>> = { melee_attack: '⚔', ranged_attack: '🏹', [STABILIZE]: '✚' };

export function isBasicAction(id: string | null | undefined): boolean {
  return !!id && id in ICONS;
}

export function isBasicAttack(id: string | null | undefined): boolean {
  return isBasicAction(id) && id !== STABILIZE;
}

/** A basic action's icon on its button; null for a real ability. */
export function basicActionIcon(id: string): string | null {
  return ICONS[id] ?? null;
}

function basicAction(
  costs: Readonly<Record<string, number>>, id: string, name: string, tags: string[], filter: string, range: number, description: string,
): AbilityDto {
  return {
    id, name, description, apCost: apCost(id, costs), cooldown: 0, tags,
    targeting: { kind: 'combatant', filter, range, count: null, includeSelf: false },
    move: null, appliesConditions: [], activation: 'active', trigger: null, channeled: null, requiresChanneling: false, stamina: null,
  };
}

/**
 * Melee Attack and Ranged Attack, costed from the combatant's own AP table (`costsFor`).
 * @param attackStamina what each costs with the stamina rules; null without them.
 */
export function basicAttacks(costs: Readonly<Record<string, number>>, attackStamina: number | null = null): AbilityDto[] {
  const attacks = [
    basicAction(costs, 'melee_attack', 'Melee Attack', ['melee'], 'enemy', MELEE_REACH, 'A basic weapon attack. Use it as often as your AP allows.'),
    basicAction(costs, 'ranged_attack', 'Ranged Attack', ['ranged'], 'enemy', UNLIMITED_RANGE, 'A basic shot. Use it as often as your AP allows.'),
  ];
  return attackStamina === null ? attacks : attacks.map(a => ({ ...a, stamina: { cost: attackStamina, isAttack: true, isEffort: true, restores: 0 } }));
}

/** Stabilize (3B.5). Offered to party characters only: monsters die at 0 HP. */
export function stabilizeAction(costs: Readonly<Record<string, number>>): AbilityDto {
  return basicAction(costs, STABILIZE, 'Stabilize', [], 'downed_ally', MELEE_REACH, 'Stops a downed ally from bleeding out. They stay down.');
}

/** The queue entry for an armed button used on one target: the plain action for a basic one, else the ability. */
export function armedEntry(ability: AbilityDto, targetCombatantId: string): PlannedActionEntry {
  return isBasicAction(ability.id)
    ? entry(ability.id, { targetCombatantId })
    : entry('ability', { abilityId: ability.id, targetCombatantId });
}
