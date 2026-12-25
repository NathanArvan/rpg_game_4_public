import { AbilityDto, PlannedActionEntry } from '../../contracts/hub-contracts.generated';
import { MELEE_REACH, apCost, entry } from './plan-queue';

/**
 * The basic attacks as abilities everyone has, so the ability bar, arming, target highlights and hints treat them like
 * any other. Client only: they're armed under their action type (`melee_attack`, `ranged_attack`), and queued as that
 * plain action, never as an `ability` ({@link armedEntry}). Clicking an enemy with nothing armed is still the shortcut.
 */

/** The targeting range of a basic ranged attack: it has none, only line of sight limits it. */
export const UNLIMITED_RANGE = 0;

const ICONS: Readonly<Record<string, string>> = { melee_attack: '⚔', ranged_attack: '🏹' };

export function isBasicAttack(id: string | null | undefined): boolean {
  return !!id && id in ICONS;
}

/** A basic attack's icon on its button; null for a real ability. */
export function basicAttackIcon(id: string): string | null {
  return ICONS[id] ?? null;
}

/** Melee Attack and Ranged Attack, costed from the combatant's own AP table (`costsFor`). */
export function basicAttacks(costs: Readonly<Record<string, number>>): AbilityDto[] {
  const attack = (id: string, name: string, tag: string, range: number, description: string): AbilityDto => ({
    id, name, description, apCost: apCost(id, costs), cooldown: 0, tags: [tag],
    targeting: { kind: 'combatant', filter: 'enemy', range, count: null, includeSelf: false },
    move: null, appliesConditions: [], activation: 'active', trigger: null, channeled: null, requiresChanneling: false,
  });
  return [
    attack('melee_attack', 'Melee Attack', 'melee', MELEE_REACH, 'A basic weapon attack. Use it as often as your AP allows.'),
    attack('ranged_attack', 'Ranged Attack', 'ranged', UNLIMITED_RANGE, 'A basic shot. Use it as often as your AP allows.'),
  ];
}

/** The queue entry for an armed button used on one target: the plain attack for a basic one, else the ability. */
export function armedEntry(ability: AbilityDto, targetCombatantId: string): PlannedActionEntry {
  return isBasicAttack(ability.id)
    ? entry(ability.id, { targetCombatantId })
    : entry('ability', { abilityId: ability.id, targetCombatantId });
}
