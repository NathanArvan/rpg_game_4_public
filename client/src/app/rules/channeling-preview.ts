/**
 * Channeling, as the planning screen previews it (3M.5, SPRINT_3M M16–M18, LEY_LINES.md §8): what standing on a ley cell
 * would do for a combatant, in words. Mirrors the server's Channeling maths (server/src/RpgGame.Rules/Ley.cs): power for an
 * action (an ability tagged with an aspect in the cell counts that aspect's power + 1, max 4), affinities × power, summed,
 * cooldown reduction capped at 2, and when an ability's channeled effects trigger. A combatant's `channelingPowerBonus` (H2.1,
 * SPRINT_H2_1 T7: Ley-Touched) adds to the power while it Channels, max 4; every function takes it, default 0. The numbers come from the affinities and
 * the map the server sent; nothing is hard-coded but the caps. Pure: no Angular.
 */
import { AbilityDto, ActiveConditionDto, ConditionModifiersDto, LeyAffinityDto } from '../contracts/hub-contracts.generated';
import { LeyCell } from './ley-field';

/** Highest power an action can count (RulesConfig.MaxLeyPower). */
export const MAX_LEY_POWER = 4;
/** Most rounds Channeling takes off a cooldown (RulesConfig.MaxLeyCooldownReduction). */
export const MAX_LEY_COOLDOWN_REDUCTION = 2;
/** Id of the derived Channeling condition (never stored by the server). */
export const CHANNELING_ID = 'channeling';

/** A Channeling power with a combatant's bonus (Ley-Touched): only while Channeling (power 1+), max 4 (`Channeling.WithBonus`). */
export function withBonus(power: number, bonus = 0): number {
  return power <= 0 || bonus === 0 ? power : Math.min(MAX_LEY_POWER, power + bonus);
}

/**
 * The power Channeling a cell gives an action: the cell's, or for an ability sharing an aspect there, that + 1 (max 4);
 * then the combatant's bonus.
 */
export function powerFor(cell: LeyCell, ability?: Pick<AbilityDto, 'tags'> | null, bonus = 0): number {
  let power = cell.power;
  if (ability)
    for (const aspect of cell.aspects)
      if (ability.tags.includes(aspect.name)) power = Math.max(power, Math.min(MAX_LEY_POWER, aspect.power + 1));
  return withBonus(power, bonus);
}

/** Whether an ability's channeled effects would trigger on this cell (the server's ChanneledTriggers). */
export function channeledTriggers(ability: AbilityDto, cell: LeyCell | undefined, bonus = 0): boolean {
  const block = ability.channeled;
  if (!block || !cell) return false;
  if (block.aspect && !cell.aspects.some(a => a.name === block.aspect)) return false;
  return powerFor(cell, ability, bonus) >= block.minPower;
}

const signed = (n: number) => (n > 0 ? `+${n}` : `${n}`);
const kindWord = (kind: string) => (kind === 'melee' ? 'melee ' : kind === 'ranged' ? 'ranged ' : '');

/**
 * What a combatant's affinities give at a power, one phrase per thing they change, summed across affinities (two that
 * change the same thing add up): "+3 melee damage", "+2 ranged accuracy", "+2 Dodge", "-1 cooldown", "+2 healing".
 */
export function describeAffinityBonus(affinities: readonly LeyAffinityDto[], power: number): string[] {
  if (power <= 0 || affinities.length === 0) return [];
  const totals = new Map<string, number>();
  const add = (label: string, n: number) => { if (n) totals.set(label, (totals.get(label) ?? 0) + n * power); };
  for (const a of affinities) {
    const m: ConditionModifiersDto = a.perPower;
    add(`${kindWord(m.attackKind)}damage`, m.damageDealt);
    add(`${kindWord(m.attackKind)}accuracy`, m.accuracy);
    add(`Dodge${m.attackKind !== 'any' ? ` (${m.attackKind})` : ''}`, m.dodge);
    add('movement', m.movement);
    add('AP', m.ap);
    if (m.damageTaken?.flat) add('damage taken per hit', m.damageTaken.flat);
    if (m.damageTaken?.percent) add('% damage taken', m.damageTaken.percent);
    if (m.periodic) add(m.periodic.kind === 'heal' ? 'healing each round' : 'damage each round', m.periodic.bonus);
    add('healing', a.healingDone);
  }
  const parts = [...totals].map(([label, n]) => label.startsWith('%') ? `${signed(n)}${label}` : `${signed(n)} ${label}`);
  const cut = Math.min(MAX_LEY_COOLDOWN_REDUCTION, affinities.reduce((n, a) => n + a.cooldownReduction, 0) * power);
  if (cut > 0) parts.push(`-${cut} ${cut === 1 ? 'round' : 'rounds'} off cooldowns`);
  return parts;
}

const title = (id: string) => id.charAt(0).toUpperCase() + id.slice(1);

/** The cell's ley points by name: "Heart", "Grove + Stream". */
export function leyCellName(cell: LeyCell): string {
  return cell.points.map(p => title(p.id)).join(' + ');
}

/**
 * A ley cell for its tooltip: "Heart — raw ley energy, power 3"; "Grove — life, power 2 · Stream — water, power 1". An
 * aspect an opposed one overwhelms there says so.
 */
export function leyCellDescription(cell: LeyCell): string {
  return cell.points.map(p => {
    const what = p.aspect ? `${p.aspect}, power ${p.power}` : `raw ley energy, power ${p.power}`;
    const gone = p.aspect && !cell.aspects.some(a => a.name === p.aspect) ? ' (overwhelmed here)' : '';
    return `${title(p.id)} — ${what}${gone}`;
  }).join(' · ');
}

/**
 * The action bar's line for where the queue leaves a combatant: "⚡ Channeling Heart (Ravager): +3 melee damage". Null off
 * a ley cell. Without affinities: "⚡ On Heart — no ley affinities, no bonus".
 */
export function channelingLine(cell: LeyCell | undefined, affinities: readonly LeyAffinityDto[], powerBonus = 0): string | null {
  if (!cell) return null;
  if (affinities.length === 0) return `⚡ On ${leyCellName(cell)} — no ley affinities, no bonus`;
  const bonus = describeAffinityBonus(affinities, withBonus(cell.power, powerBonus));
  return `⚡ Channeling ${leyCellName(cell)} (${affinities.map(a => a.name).join(', ')}): ${bonus.join(', ') || 'no bonus'}`;
}

/**
 * Lines an ability's tooltip adds on a ley cell: the bonus at the power for this ability when its aspect raises it, and
 * the channeled effects that would trigger. Empty off a ley cell.
 */
export function abilityChannelingNotes(
  ability: AbilityDto, cell: LeyCell | undefined, affinities: readonly LeyAffinityDto[], powerBonus = 0,
): string[] {
  if (!cell) return ability.channeled ? [`⚡ ${ability.channeled.description} (not on a ley point)`] : [];
  const notes: string[] = [];
  const power = powerFor(cell, ability, powerBonus);
  const bonus = describeAffinityBonus(affinities, power);
  if (bonus.length > 0)
    notes.push(`⚡ Channeling ${leyCellName(cell)}${power > withBonus(cell.power, powerBonus) ? ` (power ${power} for its aspect)` : ''}: ${bonus.join(', ')}`);
  if (ability.channeled)
    notes.push(channeledTriggers(ability, cell, powerBonus) ? `⚡ Channeled: ${ability.channeled.description}` : `⚡ ${ability.channeled.description} (not here)`);
  return notes;
}

/** The movement or AP Channeling adds to a budget: "+2 Channeling", or '' for none. */
export function channelingBudgetNote(
  cell: LeyCell | undefined, affinities: readonly LeyAffinityDto[], field: 'movement' | 'ap', powerBonus = 0,
): string {
  if (!cell) return '';
  const n = affinities.reduce((sum, a) => sum + a.perPower[field], 0) * withBonus(cell.power, powerBonus);
  return n ? `${signed(n)} Channeling` : '';
}

/**
 * The derived Channeling condition as a chip (3M.5): standing on a ley cell with affinities. Never stored, no duration:
 * it comes and goes as the combatant steps on and off. Null when there's nothing to show.
 */
export function channelingChip(
  cell: LeyCell | undefined, affinities: readonly LeyAffinityDto[], powerBonus = 0,
): ActiveConditionDto | null {
  if (!cell || affinities.length === 0) return null;
  const bonus = describeAffinityBonus(affinities, withBonus(cell.power, powerBonus));
  return {
    condition: {
      id: CHANNELING_ID,
      name: `Channeling: ${affinities.map(a => a.name).join(', ')}`,
      description: `${leyCellDescription(cell)}. ${bonus.join(', ') || 'No bonus'}.`,
      harmful: false,
      tags: [],
      modifiers: { accuracy: 0, dodge: 0, attackKind: 'any', damageDealt: 0, damageTaken: null, movement: 0, ap: 0, periodic: null, blocks: [] },
    },
    roundsLeft: 0,
    sourceId: null,
  };
}
