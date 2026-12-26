import { AbilityDto, CombatantStaminaDto, PlannedActionEntry, StaminaRulesDto } from '../contracts/hub-contracts.generated';
import { Combatant } from '../state/encounter/encounter.model';
import { costsFor, entryCost, isMoveType } from '../state/encounter/plan-queue';

/**
 * The stamina rules in the planner (stamina prototype, docs/roadmap/SPRINT_STAMINA_PROTOTYPE.md): what the queued actions
 * cost and what the end of the round gives back. Pure. It mirrors the server's StaminaMath; the shared numbers come from the
 * server (`PlanningPhaseStarted.staminaRules`), each ability's cost on the ability. Only a forecast: it never blocks a plan.
 */
export interface StaminaForecast {
  before: number;
  /** After the queued actions, before any enemy does anything. At 0 or less: Winded. */
  after: number;
  /** What the end of the round gives back. */
  recovered: number;
  /** Queued attacks that won't happen because the character is Winded by then. */
  lostAttacks: number;
}

function abilityOf(action: PlannedActionEntry, abilities: readonly AbilityDto[]): AbilityDto | undefined {
  return action.type === 'ability' ? abilities.find(a => a.id === action.abilityId) : undefined;
}

export function forecastStamina(
  combatant: Combatant, queue: readonly PlannedActionEntry[], rules: StaminaRulesDto, apCosts: Readonly<Record<string, number>>,
): StaminaForecast | null {
  const stamina = combatant.stamina;
  if (!stamina) return null;
  const costs = costsFor(combatant, apCosts);
  let left = stamina.current;
  let effortAp = 0;
  let lostAttacks = 0;
  for (const action of queue) {
    const basicAttack = action.type === 'melee_attack' || action.type === 'ranged_attack';
    const ability = abilityOf(action, combatant.abilities);
    if ((basicAttack || ability?.stamina?.isAttack) && left <= 0) {
      lostAttacks++; // Winded by then; the AP counts as rest
      continue;
    }
    // Hold Fast gives stamina back as its tick starts.
    left = Math.min(stamina.max, left + (ability?.stamina?.restores ?? 0));
    // A prepared reaction pays only if it fires, so it's not in the forecast.
    const cost = basicAttack ? rules.attackCost : ability && ability.activation !== 'prepared' ? ability.stamina?.cost ?? 0 : 0;
    left = Math.max(-rules.debtLimit, left - cost);
    if (basicAttack || isMoveType(action.type) || ability?.stamina?.isEffort) effortAp += entryCost(action, costs, combatant.abilities);
  }
  const rested = Math.max(0, combatant.maxAp - effortAp);
  const end = Math.min(stamina.max, left + rules.recovery + rules.recoveryPerAp * rested);
  return { before: stamina.current, after: left, recovered: Math.max(0, end - left), lostAttacks };
}

/** "Stamina 12 → 6, then +2 at the end of the round". */
export function forecastLine(f: StaminaForecast): string {
  return `Stamina ${f.before === f.after ? f.before : `${f.before} → ${f.after}`}, then +${f.recovered} at the end of the round`;
}

/** What the plan costs you when it empties your stamina, or queues attacks you're too tired for; null when neither. */
export function forecastWarning(f: StaminaForecast, rules: StaminaRulesDto): string | null {
  const lost = f.lostAttacks === 1 ? "1 queued attack won't" : `${f.lostAttacks} queued attacks won't`;
  if (f.after > 0) return f.lostAttacks > 0 ? `You're Winded at first: ${lost} happen` : null; // queued before a Hold Fast
  const winded = `You'll be Winded: no defence, +${rules.windedDamage} damage taken`;
  if (f.lostAttacks === 0) return winded;
  return `${winded}. ${lost} happen`;
}

/** Tooltip lines about a combatant's stamina values: "Stamina 7/12 · Defence 15 (block: −3 damage, ranged too) · …". */
export function staminaTitle(s: CombatantStaminaDto, current: number): string {
  const defence = s.defenceKind === 'block'
    ? `block: −${s.blockValue} damage${s.blocksRanged ? ', ranged too' : ', melee only'}`
    : `dodge: ${s.dodgeCost} stamina each`;
  return [
    `Stamina ${current}/${s.max}${current <= 0 ? ' (Winded: no attacks, no defence)' : ''}`,
    `Defence ${s.defence} (${defence})`,
    s.poise ? `Poise ${s.poise}` : '',
    s.armour ? `Armour ${s.armour}` : '',
  ].filter(Boolean).join(' · ');
}

/** Width of an HP or stamina bar in percent; debt (below 0) is an empty bar. */
export function barPercent(current: number, max: number): number {
  return max > 0 ? Math.max(0, Math.min(100, (current / max) * 100)) : 0;
}
