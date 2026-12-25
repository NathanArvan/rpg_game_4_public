import { Component, EventEmitter, Input, Output } from '@angular/core';
import { AbilityDto, PlannedActionEntry } from '../../../contracts/hub-contracts.generated';
import { Combatant } from '../../../state/encounter/encounter.model';
import { DEFAULT_AP_COSTS, abilityUnavailableReason, costsFor, isPrepared } from '../../../state/encounter/plan-queue';
import { STABILIZE, UNLIMITED_RANGE, basicActionIcon, basicAttacks, isBasicAttack, stabilizeAction } from '../../../state/encounter/basic-actions';
import { describeAppliedDuration, describeModifiers } from '../condition-chips/condition-format';
import { LeyCell } from '../../../rules/ley-field';
import { abilityChannelingNotes } from '../../../rules/channeling-preview';
import { HIDDEN_DESCRIPTION, hideWarning, isHideAbility } from '../../../rules/hiding';

/** One button's worth of display data. */
export interface AbilityButton {
  ability: AbilityDto;
  /** Why it can't be queued right now (cooldown, already queued, AP), or null. */
  unavailable: string | null;
  cooldownLeft: number;
  armed: boolean;
  /** A prepared reaction (3B.6): queued on click, it ends the queue and watches for its trigger. */
  prepared: boolean;
  /** ⚔ / 🏹 / ✚ on a basic action; null for an ability. */
  icon: string | null;
  tooltip: string;
}

/**
 * What the selected combatant can use: the basic attacks everyone has first (`basic-actions.ts`), then its abilities
 * (3B.3), then Stabilize for a party character: one button each, with its AP cost and cooldown.
 * Clicking a ready ability arms it (the next grid click picks its target); clicking the armed one
 * disarms it. A prepared reaction (3B.6, 👁) takes no target: the parent queues it on the click.
 * Presentational: the parent dispatches ArmAbility / DisarmAbility or queues the reaction.
 */
@Component({
  selector: 'app-ability-bar',
  imports: [],
  templateUrl: './ability-bar.component.html',
  styleUrl: './ability-bar.component.scss'
})
export class AbilityBarComponent {
  @Input() combatant: Combatant | null = null;
  @Input() queue: PlannedActionEntry[] = [];
  @Input() apCosts: Record<string, number> = { ...DEFAULT_AP_COSTS };
  @Input() armedAbilityId: string | null = null;
  @Input() disabled = false;
  /**
   * The ley cell the queue so far leaves the combatant on (3M.5), or null for none: tooltips add what Channeling it would
   * do, and an ability that requires Channeling is disabled off one. Only when {@link leyKnown} (the GM's planner doesn't
   * work it out; the server checks).
   */
  @Input() leyCell: LeyCell | null = null;
  @Input() leyKnown = false;
  /**
   * Enemies that would see where the queue so far leaves the combatant (3C PR 4): the Hide button warns that it would fail.
   * Empty when none, or not worked out (the GM's planner).
   */
  @Input() hideWatchers: readonly string[] = [];

  /** What a basic attack costs with the stamina rules (SPRINT_STAMINA_PROTOTYPE); null without them. */
  @Input() attackStamina: number | null = null;

  /** An ally is Downed: without one the Stabilize button is there but disabled. */
  @Input() allyDown = false;

  /** The ability clicked: arm it, or disarm it if it was armed. */
  @Output() toggle = new EventEmitter<string>();

  get buttons(): AbilityButton[] {
    const c = this.combatant;
    if (!c) return [];
    const costs = costsFor(c, this.apCosts);
    const stabilize = c.combatantType === 'player' ? [stabilizeAction(costs)] : [];
    return [...basicAttacks(costs, this.attackStamina), ...c.abilities, ...stabilize].map(ability => {
      const unavailable = ability.id === STABILIZE && !this.allyDown ? 'No ally is down' : abilityUnavailableReason(ability, this.queue, c.maxAp, costs, c.abilities, c.cooldowns, c.blocks,
        this.leyKnown ? !!this.leyCell : undefined);
      const ley = this.leyKnown ? abilityChannelingNotes(ability, this.leyCell ?? undefined, c.leyAffinities ?? [], c.channelingPowerBonus ?? 0) : [];
      return {
        ability,
        unavailable,
        cooldownLeft: c.cooldowns[ability.id] ?? 0,
        armed: this.armedAbilityId === ability.id,
        prepared: isPrepared(ability),
        icon: basicActionIcon(ability.id),
        tooltip: AbilityBarComponent.tooltip(ability, unavailable,
          isHideAbility(ability) ? [...ley, HIDDEN_DESCRIPTION, c.isHidden ? 'You are already Hidden' : '', hideWarning(this.hideWatchers) ?? ''] : ley),
      };
    });
  }

  onClick(button: AbilityButton): void {
    if (this.disabled || (button.unavailable && !button.armed)) return;
    this.toggle.emit(button.ability.id);
  }

  /** @param ley Lines about Channeling where the queue leaves the user (3M.5). */
  static tooltip(ability: AbilityDto, unavailable: string | null, ley: readonly string[] = []): string {
    const t = ability.targeting;
    const who = t.filter === 'enemy' ? 'an enemy' : t.filter === 'ally' ? 'an ally' : t.filter === 'downed_ally' ? 'a downed ally' : 'anyone';
    const reach = t.range === UNLIMITED_RANGE ? 'anywhere in sight' : t.range === 1 ? 'adjacent' : `within ${t.range} cells`;
    const cooldown = ability.cooldown > 0 ? ` · cooldown ${ability.cooldown} ${ability.cooldown === 1 ? 'round' : 'rounds'}` : '';
    const move = ability.move;
    const target = isPrepared(ability)
      ? `👁 ${ability.trigger?.description ?? 'Reacts to a trigger'}, until the end of the round. Ends your queue.`
      : move?.to === 'cell'
      ? `Target: a cell up to ${move.maxCells} away${move.usesMovementBudget ? '' : ' (on top of your movement)'}`
      : t.kind === 'self' ? 'Target: yourself'
      : `Target: ${who} ${reach}${move ? ` (you run next to them${move.usesMovementBudget ? ', using your movement' : ''})` : ''}`;
    // Conditions it applies (3B.4): "Applies Marked (takes 2 extra damage per hit) until end of next round, on a hit".
    const conditions = (ability.appliesConditions ?? []).map(a => {
      const what = describeModifiers(a.condition.modifiers).join(', ');
      return `Applies ${a.condition.name}${what ? ` (${what})` : ''} ${describeAppliedDuration(a.duration)}${a.requiresHit ? ', on a hit' : ''}`;
    });
    const lines = [
      `${ability.name} — ${ability.apCost} AP${cooldown}`,
      ability.description,
      ability.stamina?.cost ? `Costs ${ability.stamina.cost} stamina${isPrepared(ability) ? ' if it fires' : ''}` : '',
      target,
      ...conditions,
      ability.requiresChanneling ? '⚡ Only works on a ley point' : '',
      ...ley,
      isBasicAttack(ability.id) ? 'Shortcut: click an enemy on the map' : '',
    ];
    if (unavailable) lines.push(`(${unavailable})`);
    return lines.filter(l => l).join('\n');
  }
}
