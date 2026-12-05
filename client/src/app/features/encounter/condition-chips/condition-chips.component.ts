import { Component, Input } from '@angular/core';
import { ActiveConditionDto } from '../../../contracts/hub-contracts.generated';
import { activeConditionTooltip, shortDuration } from './condition-format';
import { CHANNELING_ID } from '../../../rules/channeling-preview';

/**
 * A combatant's conditions as small chips (3B.4): red for harmful, blue for beneficial, with how
 * long each lasts in words and a tooltip saying what it does. `compact` shows only a dot per
 * condition with its initial, for under a token. The derived Channeling condition (3M.5) shows as a gold ⚡ chip.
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

  /** Channeling (3M.5) has no duration: its tooltip is just what it does. */
  tooltip(c: ActiveConditionDto): string {
    return c.condition.id === CHANNELING_ID ? `${c.condition.name}\n${c.condition.description}` : activeConditionTooltip(c);
  }
  readonly duration = shortDuration;
}
