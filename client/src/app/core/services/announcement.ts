import { AttackResult, AttackRollDto, HealResult, ReactionResult } from '../../contracts/hub-contracts.generated';
import { wastedLabel } from './playback-timeline';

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
}

export type AnnouncementTone = 'hit' | 'miss' | 'heal' | 'buff' | 'wasted' | 'fall';

/** One named part of a roll or of damage: "+ 2 high ground". */
export interface RollPart {
  label: string;
  value: number;
}

/**
 * A roll's accuracy and the dodge it was against, each split into its base and the named parts that came from
 * conditions, Channeling, high ground, ambush or Parry. The roll's `accuracy` and `targetDodge` are totals that include
 * those parts. Shared by the centre card and the round timeline's details, so the two never disagree.
 */
export function rollParts(r: AttackRollDto): { accuracy: RollPart[]; dodge: RollPart[] } {
  const accuracyMods = nonZero([
    { label: 'conditions', value: r.conditionAccuracy ?? 0 },
    { label: 'Channeling', value: r.channelingAccuracy ?? 0 },
    { label: 'high ground', value: r.heightAccuracy ?? 0 },
    { label: 'ambush', value: r.ambushAccuracy ?? 0 },
  ]);
  const dodgeMods = nonZero([
    { label: 'conditions', value: r.conditionDodge ?? 0 },
    { label: 'Channeling', value: r.channelingDodge ?? 0 },
    { label: 'Parry', value: r.reactionDodge ?? 0 },
  ]);
  return {
    accuracy: [{ label: 'accuracy', value: r.accuracy - sum(accuracyMods) }, ...accuracyMods],
    dodge: [{ label: 'Dodge', value: r.targetDodge - sum(dodgeMods) }, ...dodgeMods],
  };
}

/** The parts of an attack's damage (weapon or ability roll, then charge, conditions, Channeling); empty if they don't add up. */
export function damageParts(a: AttackResult): RollPart[] {
  const mods = nonZero([
    { label: 'charge', value: a.moveBonus ?? 0 },
    { label: 'conditions', value: a.conditionDamage ?? 0 },
    { label: 'Channeling', value: a.channelingDamage ?? 0 },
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
  const card: Announcement = { title, outcome: a.hit ? 'HIT' : 'MISS', tone: a.hit ? 'hit' : 'miss' };
  if (r) {
    const parts = rollParts(r);
    card.roll = `d20 ${r.d20} ${signed(parts.accuracy)} = ${r.d20 + r.accuracy}`;
    // A shot into the fog (3C PR 2) knows nothing of the target's dodge.
    if (a.targetId !== null) card.vs = `${joinParts(parts.dodge)} = ${r.targetDodge}`;
  }
  if (!a.hit || a.targetId === null) return card;

  if (a.finishingBlow) {
    card.detail = `${target} is finished off`;
  } else {
    const parts = damageParts(a);
    card.detail = `${a.damage} damage${parts.length > 0 ? ` (${joinParts(parts)})` : ''}`;
  }
  if (a.interceptedFromId) card.detail += ' — intercepted';
  return card;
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
