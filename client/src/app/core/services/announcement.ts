import {
  AttackResult, AttackRollDto, BleedoutResultDto, CallOutResult, ConditionResult, EscapeResultDto, ExpiredConditionDto, HealResult, HideResult,
  PeriodicResultDto, ReactionResult, SpottedResult,
} from '../../contracts/hub-contracts.generated';
import { describeDuration } from '../../features/encounter/condition-chips/condition-format';
import { wastedLabel } from './playback-timeline';

/** The d20 + Perception a spot check has to reach (RulesConfig.SpotDifficulty, 3C PR 4). */
export const SPOT_DIFFICULTY = 15;

/**
 * The centre-of-the-map card playback shows for one exchange (an attack, a heal, a reaction), before it lands and before
 * its line goes into the log. Pure: words only, built from the round's results. Rendered by PlaybackAnnouncementComponent.
 */
export interface Announcement {
  /** Who does what to whom: "Mira → Goblin · Power Strike". */
  title: string;
  /** The attack roll, each modifier named: "d20 14 + 3 accuracy + 2 high ground = 19". */
  roll?: string;
  /** What it had to beat: "Dodge 13 + 4 Parry = 17". */
  vs?: string;
  /** The result, in big letters: HIT, MISS, +6 HP, ⚡ PARRY, "out of reach". */
  outcome: string;
  /** What the result means: "6 damage (4 + 2 charge)", "Goblin is at 0 HP". */
  detail?: string;
  tone: AnnouncementTone;
  /**
   * One column per target of an ability that attacks several at once (Twin Shot, Cleave, Volley), shown side by side
   * under the title, in place of `roll` / `vs` / `detail`.
   */
  targets?: AnnouncementTarget[];
}

/** One target of a multi-target attack on its card: "Goblin", HIT, "d20 14 + 3 accuracy = 17 vs Dodge 12", "6 damage". */
export interface AnnouncementTarget {
  name: string;
  outcome: string;
  roll?: string;
  vs?: string;
  detail?: string;
  tone: AnnouncementTone;
}

export type AnnouncementTone = 'hit' | 'miss' | 'heal' | 'buff' | 'debuff' | 'wasted' | 'fall';

/** One named part of a roll or of damage: "+ 2 high ground". */
export interface RollPart {
  label: string;
  value: number;
}

/**
 * A roll's accuracy and the dodge it was against, each split into its base and the named parts that came from
 * conditions, Channeling, class traits (named: "+ 1 Sentinel"), high ground, ambush or Parry. The roll's `accuracy` and `targetDodge` are totals that include
 * those parts. Shared by the centre card and the round timeline's details, so the two never disagree.
 */
export function rollParts(r: AttackRollDto): { accuracy: RollPart[]; dodge: RollPart[] } {
  const accuracyMods = nonZero([
    { label: 'conditions', value: r.conditionAccuracy ?? 0 },
    { label: 'Channeling', value: r.channelingAccuracy ?? 0 },
    { label: r.traitAccuracyName ?? 'traits', value: r.traitAccuracy ?? 0 },
    { label: 'high ground', value: r.heightAccuracy ?? 0 },
    { label: 'ambush', value: r.ambushAccuracy ?? 0 },
  ]);
  const dodgeMods = nonZero([
    { label: 'conditions', value: r.conditionDodge ?? 0 },
    { label: 'Channeling', value: r.channelingDodge ?? 0 },
    { label: r.traitDodgeName ?? 'traits', value: r.traitDodge ?? 0 },
    { label: 'Parry', value: r.reactionDodge ?? 0 },
  ]);
  return {
    accuracy: [{ label: 'accuracy', value: r.accuracy - sum(accuracyMods) }, ...accuracyMods],
    dodge: [{ label: 'Dodge', value: r.targetDodge - sum(dodgeMods) }, ...dodgeMods],
  };
}

/**
 * The parts of an attack's damage (weapon or ability roll, then charge, conditions, Channeling, class traits named as the
 * feed names them: "− 1 Last Stand", and the Ambusher's extra damage from hiding: "+ 2 ambush"); empty if they don't add up.
 */
export function damageParts(a: AttackResult): RollPart[] {
  const mods = nonZero([
    { label: 'charge', value: a.moveBonus ?? 0 },
    { label: 'conditions', value: a.conditionDamage ?? 0 },
    { label: 'Channeling', value: a.channelingDamage ?? 0 },
    { label: a.traitDamageName ?? 'traits', value: a.traitDamage ?? 0 },
    { label: 'ambush', value: a.ambushDamage ?? 0 }, // H2.1, SPRINT_H2_1 T8
    { label: 'winded', value: a.windedDamage ?? 0 }, // stamina rules
    { label: a.defended === 'blocked' ? 'blocked' : 'armour', value: -(a.damageAbsorbed ?? 0) },
  ]);
  const base = a.damage - sum(mods);
  return mods.length > 0 && base >= 0 ? [{ label: 'roll', value: base }, ...mods] : [];
}

/**
 * The card for one attack (or a reaction's attack): who, the roll against the dodge with every modifier named, and the
 * outcome. An attacker or target the viewer can't see (fog) is "an unseen enemy"; a shot into the fog says only hit or
 * miss; a wasted attack says why.
 */
export function announceAttack(a: AttackResult, abilityName?: string): Announcement {
  const attacker = a.attackerName ?? 'An unseen enemy';
  const target = a.targetName ?? 'an unseen enemy';
  const title = `${attacker} → ${target}${abilityName ? ` · ${abilityName}` : ''}`;
  if (a.wasted) return { title, outcome: wastedLabel(a.wastedReason), tone: 'wasted' };

  const r = a.roll;
  const card: Announcement = { title, outcome: a.defended ? a.defended.toUpperCase() : a.hit ? 'HIT' : 'MISS', tone: a.hit ? 'hit' : 'miss' };
  if (r) {
    const parts = rollParts(r);
    card.roll = `d20 ${r.d20} ${signed(parts.accuracy)} = ${r.d20 + r.accuracy}`;
    // A shot into the fog (3C PR 2) knows nothing of the target's dodge.
    if (a.targetId !== null) card.vs = `${joinParts(parts.dodge)} = ${r.targetDodge}`.replace(/^Dodge/, a.defended || a.staminaDamage ? 'Defence' : 'Dodge');
  }
  if (a.targetId === null) return card;
  const stamina = a.staminaDamage ? `−${a.staminaDamage} stamina` : '';
  if (a.defended === 'dodged') card.detail = stamina;
  if (!a.hit && a.defended !== 'blocked') return card;

  if (a.finishingBlow) {
    card.detail = `${target} is finished off`;
  } else {
    const parts = damageParts(a);
    card.detail = `${a.damage} damage${parts.length > 0 ? ` (${joinParts(parts)})` : ''}${stamina ? `, ${stamina}` : ''}`;
  }
  if (a.interceptedFromId) card.detail += ' — intercepted';
  return card;
}

/**
 * The card for one use of an ability that attacks several targets at once (Twin Shot, Cleave, Volley): "Kestrel → Goblin,
 * Orc · Twin Shot", the outcome counted ("2 HITS", "1 HIT · 1 MISS"), and each target's roll and outcome in a column, as
 * `announceAttack` would say it on its own.
 */
export function announceMultiAttack(attacks: readonly AttackResult[], abilityName?: string): Announcement {
  const first = attacks[0];
  const attacker = first.attackerName ?? 'An unseen enemy';
  const names = [...new Set(attacks.map(a => a.targetName ?? 'an unseen enemy'))];
  const title = `${attacker} → ${names.join(', ')}${abilityName ? ` · ${abilityName}` : ''}`;
  const targets: AnnouncementTarget[] = attacks.map(a => {
    const single = announceAttack(a);
    const column: AnnouncementTarget = { name: a.targetName ?? 'an unseen enemy', outcome: single.outcome, tone: single.tone };
    if (single.roll) column.roll = single.roll;
    if (single.vs) column.vs = single.vs;
    if (single.detail) column.detail = single.detail;
    return column;
  });
  const hits = attacks.filter(a => !a.wasted && a.hit).length;
  const count = (result: string) => attacks.filter(a => !a.wasted && a.defended === result).length;
  const [blocked, dodged] = [count('blocked'), count('dodged')]; // stamina rules
  const misses = attacks.filter(a => !a.wasted && !a.hit && !a.defended).length;
  const wasted = attacks.filter(a => a.wasted).length;
  if (wasted === attacks.length) return { title, outcome: wastedLabel(first.wastedReason), tone: 'wasted', targets };
  const outcome = [
    hits > 0 ? `${hits} HIT${hits > 1 ? 'S' : ''}` : '',
    blocked > 0 ? `${blocked} BLOCKED` : '',
    dodged > 0 ? `${dodged} DODGED` : '',
    misses > 0 ? `${misses} MISS${misses > 1 ? 'ES' : ''}` : '',
    wasted > 0 ? `${wasted} WASTED` : '',
  ].filter(Boolean).join(' · ');
  return { title, outcome, tone: hits > 0 ? 'hit' : 'miss', targets };
}

/**
 * The card for a reaction during movement (3B.6): an opportunity attack or a prepared one (Brace, Overwatch) on a mover.
 * Its attack reads like any other, under the reaction's name.
 */
export function announceReaction(r: ReactionResult): Announcement {
  const name = r.kind === 'opportunity' ? 'Opportunity attack' : r.abilityName ?? r.abilityId ?? 'Reaction';
  return r.attack ? announceAttack(r.attack, name) : announceTrigger(r);
}

/**
 * The card for one ability's conditions (3B.4), every target at once: "Kestrel → Goblin 1 · Mark", MARKED, "until end of
 * next round"; "Zara · Battle Cry", BLESSED, "Mira, Kestrel until end of next round"; resisted and wasted ones named after.
 */
export function announceConditions(results: readonly ConditionResult[], abilityName?: string): Announcement {
  const first = results[0];
  const targets = [...new Set(results.map(r => r.targetName))];
  const source = first.sourceName ?? 'An unseen enemy';
  const title = targets.length === 1 && first.targetId !== first.sourceId
    ? `${source} → ${targets[0]}${abilityName ? ` · ${abilityName}` : ''}`
    : `${source}${abilityName ? ` · ${abilityName}` : ''}`;
  const landed = results.filter(r => r.result === 'applied' || r.result === 'refreshed');
  const resisted = results.filter(r => r.result === 'resisted');
  const wasted = results.filter(r => r.result !== 'applied' && r.result !== 'refreshed' && r.result !== 'resisted');
  const notes = [
    ...resisted.map(r => `${r.targetName} resists`),
    ...wasted.map(r => `${r.targetName}: ${wastedLabel(r.wastedReason)}`),
  ];
  if (landed.length === 0) {
    if (resisted.length > 0) return { title, outcome: 'RESISTED', detail: notes.join(' · '), tone: 'miss' };
    return { title, outcome: wastedLabel(wasted[0]?.wastedReason ?? null), tone: 'wasted' };
  }
  const names = [...new Set(landed.map(r => r.conditionName))];
  const who = [...new Set(landed.map(r => r.targetName))];
  const when = describeDuration(Math.max(...landed.map(r => r.roundsLeft)));
  const detail = [`${who.length > 1 || targets.length > 1 ? `${who.join(', ')} ` : ''}${when}`, ...notes].join(' · ');
  return { title, outcome: names.map(n => n.toUpperCase()).join(' + '), detail, tone: landed.some(r => r.harmful) ? 'debuff' : 'buff' };
}

/** The card for Stabilize (3B.5), from its feed line ("Knight stabilizes Archer"). */
export function announceStabilize(description: string, wastedReason: string | null): Announcement {
  return wastedReason
    ? { title: description, outcome: wastedLabel(wastedReason), tone: 'wasted' }
    : { title: description, outcome: 'STABILIZED', detail: 'No longer bleeding out', tone: 'heal' };
}

/** The card for a Call Out (3C PR 3): who it reports, where. */
export function announceCallOut(c: CallOutResult): Announcement {
  const detail = c.reported.length > 0 ? c.reported.map(e => `${e.name} at (${e.position.x}, ${e.position.y})`).join(' · ') : 'No enemies in sight';
  return { title: `${c.callerName} calls out`, outcome: '📣 CALL OUT', detail, tone: 'buff' };
}

/** The card for Hide (3C PR 4): hidden, or seen by an enemy who was watching. */
export function announceHide(h: HideResult): Announcement {
  const title = `${h.combatantName} · Hide`;
  return h.success
    ? { title, outcome: '🫥 HIDDEN', detail: 'Enemies lose sight of them', tone: 'buff' }
    : { title, outcome: 'SEEN', detail: `${h.seenByName ?? 'An enemy'} is watching`, tone: 'wasted' };
}

/** The card for an Escape (SPRINT_H2_2 E8): gone, or why not. */
export function announceEscape(e: EscapeResultDto): Announcement {
  return e.wastedReason
    ? { title: `${e.combatantName} · Escape`, outcome: wastedLabel(e.wastedReason), tone: 'wasted' }
    : { title: `🏃 ${e.combatantName} escapes`, outcome: 'GOT AWAY', detail: 'Off the map and out of the battle', tone: 'buff' };
}

/** The card for spotting a Hidden enemy (3C PR 4): next to them it's automatic, else d20 + Perception against 15. */
export function announceSpotted(s: SpottedResult): Announcement {
  const title = s.spotterName ? `${s.spotterName} spots ${s.hiddenName}` : `${s.hiddenName} is spotted`;
  const card: Announcement = { title, outcome: '❗ SPOTTED', tone: 'hit' };
  if (s.automatic) card.detail = 'Right next to them';
  else if (s.roll !== null) {
    card.roll = `d20 ${s.roll} + ${s.perception} Perception = ${s.roll + s.perception}`;
    card.vs = `Spot ${SPOT_DIFFICULTY}`;
  }
  return card;
}

/**
 * The card for one combatant's end-of-round periodic effects (3B.4): "Ogre · Burning", "-3 HP", "🔥 Burning 3"; several
 * conditions are netted, as the rules do.
 */
export function announcePeriodic(entries: readonly PeriodicResultDto[], hpBefore: number | undefined): Announcement {
  const first = entries[0];
  const title = `${first.combatantName} · ${[...new Set(entries.map(e => e.conditionName))].join(', ')}`;
  const last = entries[entries.length - 1];
  const net = hpBefore !== undefined
    ? last.newHp - hpBefore
    : entries.reduce((sum, e) => sum + (e.kind === 'heal' ? e.amount : -e.amount), 0);
  const outcome = net > 0 ? `+${net} HP` : net < 0 ? `${net} HP` : 'no change';
  const detail = entries.map(e => `${e.conditionName} ${e.kind === 'heal' ? '+' : '-'}${e.amount}`).join(' · ');
  return { title, outcome, detail, tone: net > 0 ? 'heal' : 'hit' };
}

/** The card for one combatant's bleedout step (3B.5): rounds left, or bled out. */
export function announceBleedout(b: BleedoutResultDto): Announcement {
  if (b.died) return { title: b.combatantName, outcome: 'BLED OUT', tone: 'fall' };
  const left = b.roundsLeft === 1 ? '1 round left' : `${b.roundsLeft} rounds left`;
  return { title: b.combatantName, outcome: 'BLEEDING OUT', detail: `${left} to stabilize or heal them`, tone: 'debuff' };
}

/** The card for the conditions that run out at the end of the round (3B.4), all at once. */
export function announceExpiries(expired: readonly ExpiredConditionDto[]): Announcement {
  return {
    title: 'End of round', outcome: 'Wearing off', tone: 'buff',
    detail: expired.map(x => `${x.combatantName}: ${x.conditionName}`).join(' · '),
  };
}

/** The card for a heal: "Mira → Brakka · Mend", "+6 HP". */
export function announceHeal(h: HealResult, abilityName?: string): Announcement {
  const title = `${h.healerName ?? 'An unseen ally'} → ${h.targetName ?? 'someone out of sight'}${abilityName ? ` · ${abilityName}` : ''}`;
  if (h.wastedReason) return { title, outcome: wastedLabel(h.wastedReason), tone: 'wasted' };
  const channeling = h.channelingHealing ?? 0;
  const card: Announcement = { title, outcome: `+${h.amount} HP`, tone: 'heal' };
  if (channeling > 0) card.detail = `${h.amount - channeling} + ${channeling} Channeling`;
  if (h.revived) card.detail = card.detail ? `${card.detail} — back on their feet` : 'Back on their feet';
  return card;
}

/** The card for a prepared reaction that fires on an attack (Parry, Intercept), from its feed line. */
export function announceTrigger(r: ReactionResult): Announcement {
  const name = r.abilityName ?? r.abilityId ?? 'Reaction';
  return { title: r.reactorName ?? 'Someone', outcome: `⚡ ${name.toUpperCase()}`, detail: r.feedText, tone: 'buff' };
}

/** The card for an ability that did nothing (refused, e.g. still on cooldown): its name and why. */
export function announceWastedAbility(userName: string, abilityName: string, reason: string | null): Announcement {
  return { title: `${userName} · ${abilityName}`, outcome: wastedLabel(reason), tone: 'wasted' };
}

/** The card for the end of a tick's exchanges, naming everyone who falls now: "Goblin falls", "Mira and Brakka go down". */
export function announceFalls(falls: readonly { name: string; downed: boolean }[]): Announcement {
  const names = falls.map(f => f.name);
  const who = names.length <= 1 ? names.join('') : `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}`;
  const allDowned = falls.every(f => f.downed);
  const verb = falls.length === 1 ? (allDowned ? 'goes down' : 'falls') : (allDowned ? 'go down' : 'fall');
  return { title: 'Falls this tick', outcome: `${who} ${verb}`, tone: 'fall' };
}

function nonZero(parts: RollPart[]): RollPart[] {
  return parts.filter(p => p.value !== 0);
}

function sum(parts: readonly RollPart[]): number {
  return parts.reduce((total, p) => total + p.value, 0);
}

/** "+ 3 accuracy + 2 high ground − 1 conditions": every part with its sign, after a first number. */
function signed(parts: readonly RollPart[]): string {
  return parts.map(p => `${p.value < 0 ? '−' : '+'} ${Math.abs(p.value)} ${p.label}`).join(' ');
}

/** "Dodge 13 + 4 Parry" / "4 roll + 2 charge": the first part as is, the rest signed. */
function joinParts(parts: readonly RollPart[]): string {
  const [first, ...rest] = parts;
  const head = first.label === 'Dodge' ? `Dodge ${first.value}` : `${first.value} ${first.label}`;
  return rest.length > 0 ? `${head} ${signed(rest)}` : head;
}
