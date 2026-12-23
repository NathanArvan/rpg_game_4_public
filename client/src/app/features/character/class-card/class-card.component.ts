import { Component, EventEmitter, Input, Output, isDevMode } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ClassSummaryDto } from '../../../contracts/api-contracts.generated';
import { abilityTooltip, profileNumbers, traitLine } from '../character-format';

/**
 * One class in the character screen's class picker (H2.1, SPRINT_H2_1 P3): name, role, description, the level-1 numbers,
 * abilities (with their tooltips), traits, ley affinity and proficiencies.
 */
@Component({
  selector: 'app-class-card',
  imports: [CommonModule],
  templateUrl: './class-card.component.html',
  styleUrl: './class-card.component.scss'
})
export class ClassCardComponent {
  @Input({ required: true }) cls!: ClassSummaryDto;
  @Input() selected = false;
  @Output() picked = new EventEmitter<string>();

  readonly devBuild = isDevMode();
  readonly numbers = profileNumbers;
  readonly abilityTooltip = abilityTooltip;
  readonly traitLine = traitLine;

  /** "light, medium · bows, light blades", or a dash when the class has none listed. */
  get proficiencies(): string {
    const p = this.cls.proficiencies;
    const all = [...(p?.armour ?? []), ...(p?.weapons ?? [])];
    return all.length ? all.join(', ') : '—';
  }

  pick(): void {
    if (this.cls.id) this.picked.emit(this.cls.id);
  }
}
