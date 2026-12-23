import { ClassTraitDto, CombatProfileAbilityDto, CombatProfileDto } from '../../contracts/api-contracts.generated';
import { CharacterSummary } from '../../state/character/character.model';

/** Pure wording for the character screen and the class picker (H2.1, SPRINT_H2_1 P3). */

/** A signed bonus: "+1", "−2", "+0". */
export function signed(n: number | undefined): string {
  const v = n ?? 0;
  return v < 0 ? `−${-v}` : `+${v}`;
}

/** A profile's numbers on one line: "24 HP · 4 AP · move 4 · dodge 10 · melee +1 · ranged −2 · d6". */
export function profileNumbers(p: CombatProfileDto | undefined): string {
  if (!p) return '';
  return `${p.maxHp} HP · ${p.maxAp} AP · move ${p.movementRange} · dodge ${p.dodge} · ` +
    `melee ${signed(p.meleeAccuracy)} · ranged ${signed(p.rangedAccuracy)} · ${p.baseDamage}`;
}

/** An ability's tooltip, like the ability bar's: "Volley — 4 AP, cooldown 3. Shoots up to three enemies." */
export function abilityTooltip(a: CombatProfileAbilityDto): string {
  const cooldown = (a.cooldown ?? 0) > 0 ? `, cooldown ${a.cooldown}` : '';
  return `${a.name} — ${a.apCost} AP${cooldown}. ${a.description ?? ''}`.trim();
}

/** A trait's line: "Keen Eyes: +2 vision, +1 perception." (stand-ins are marked in dev builds only). */
export function traitLine(t: ClassTraitDto, devBuild = false): string {
  const marker = devBuild && t.standIn ? ' [stand-in]' : '';
  return `${t.name}: ${t.description}${marker}`;
}

/** "Mira — Ranger 1". */
export function characterTitle(c: CharacterSummary): string {
  return `${c.name} — ${c.className} ${c.level}`;
}

/** "12 / 14". */
export function hpLabel(c: CharacterSummary): string {
  return `${c.currentHp} / ${c.maxHp}`;
}

/** HP as a percentage of max, for the bar (0–100). */
export function hpPercent(c: CharacterSummary): number {
  const max = c.maxHp ?? 0;
  return max <= 0 ? 0 : Math.round(Math.min(100, Math.max(0, (c.currentHp ?? 0) * 100 / max)));
}

/** "🩹 2 (−2 max HP)", or '' when uninjured. */
export function injuryLabel(c: CharacterSummary): string {
  const injuries = c.injuries ?? 0;
  if (injuries <= 0) return '';
  const lost = (c.uninjuredMaxHp ?? 0) - (c.maxHp ?? 0);
  return `🩹 ${injuries} (−${lost} max HP)`;
}

/** Whether a rest would change anything (hurt or injured). */
export function needsRest(c: CharacterSummary): boolean {
  return (c.currentHp ?? 0) < (c.maxHp ?? 0) || (c.injuries ?? 0) > 0;
}
