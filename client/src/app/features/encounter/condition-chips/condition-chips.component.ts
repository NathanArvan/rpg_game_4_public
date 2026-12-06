import { Component, Input } from '@angular/core';
import { ActiveConditionDto } from '../../../contracts/hub-contracts.generated';
import { activeConditionTooltip, shortDuration } from './condition-format';
import { CHANNELING_ID } from '../../../rules/channeling-preview';
import { HIDDEN_ID } from '../../../rules/hiding';

/**
 * A combatant's conditions as small chips (3B.4): red for harmful, blue for beneficial, with how
 * long each lasts in words and a tooltip saying what it does. `compact` shows only a dot per
 * condition with its initial, for under a token. The derived Channeling condition (3M.5) shows as a gold ⚡ chip, and
 * Hidden (3C PR 4) as a grey 🫥 one.
 */
@Component({
  selector: 'app-condition-chips',
  imports: [],
  templateUrl: './condition-chips.component.html',
  styleUrl: './condition-chips.component.scss',
})
export class ConditionChipsComponent {
  @Input() conditions: readonly ActiveConditionDto[] = [];
  @Input() compact = false;

  readonly channelingId = CHANNELING_ID;
  readonly hiddenId = HIDDEN_ID;

  /** Derived from where or how the combatant stands (Channeling 3M.5, Hidden 3C PR 4): no duration. */
  derived(c: ActiveConditionDto): boolean {
    return c.condition.id === CHANNELING_ID || c.condition.id === HIDDEN_ID;
  }

  /** A derived chip's tooltip is just what it does. */
  tooltip(c: ActiveConditionDto): string {
    return this.derived(c) ? `${c.condition.name}\n${c.condition.description}` : activeConditionTooltip(c);
  }
  readonly duration = shortDuration;
}
