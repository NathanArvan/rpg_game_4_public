import { Component, input } from '@angular/core';
import { Insight } from '../battle.model';

/** Lines about someone's choices in a battle, each marked as good, bad or neither (H2.2b, SPRINT_H2_2B I1). */
@Component({
  selector: 'app-insight-list',
  standalone: true,
  imports: [],
  templateUrl: './insight-list.component.html',
  styleUrl: './insight-list.component.scss',
})
export class InsightListComponent {
  readonly insights = input.required<Insight[]>();

  readonly marks: Record<Insight['tone'], { icon: string; label: string }> = {
    good: { icon: '✓', label: 'Went well' },
    bad: { icon: '!', label: 'To look at' },
    neutral: { icon: '•', label: 'Worth knowing' },
  };
}
