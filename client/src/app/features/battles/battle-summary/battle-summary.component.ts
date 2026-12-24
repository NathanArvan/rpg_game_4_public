import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BattleReportService } from '../../../core/services/battle-report.service';
import { BattleReport } from '../battle.model';
import { counts, decimal, highlights, percent } from '../battle-format';

/**
 * The end-of-battle overlay's numbers (H2.2b, SPRINT_H2_2B V1): the party's table, a few highlights and the way to the full
 * report. It loads by itself, so the overlay never waits for it.
 */
@Component({
  selector: 'app-battle-summary',
  standalone: true,
  imports: [RouterLink],
  templateUrl: './battle-summary.component.html',
  styleUrl: './battle-summary.component.scss',
})
export class BattleSummaryComponent {
  readonly encounterId = input.required<string>();

  private readonly reports = inject(BattleReportService);
  private readonly attempt = signal(0);
  readonly state = signal<'loading' | 'failed' | 'none' | BattleReport>('loading');

  readonly report = computed(() => {
    const s = this.state();
    return typeof s === 'string' ? null : s;
  });
  readonly party = computed(() => this.report()?.combatants.filter(c => c.side === 'party') ?? []);
  readonly highlights = computed(() => highlights(this.party()));

  readonly percent = percent;
  readonly counts = counts;
  readonly decimal = decimal;

  constructor() {
    effect(onCleanup => {
      this.attempt();
      this.state.set('loading');
      const loading = this.reports.get(this.encounterId()).subscribe({
        next: report => this.state.set(report),
        // 404: a battle that ended before a round was played (or was under way when reports came in) has none.
        error: (e: HttpErrorResponse) => this.state.set(e.status === 404 ? 'none' : 'failed'),
      });
      onCleanup(() => loading.unsubscribe());
    });
  }

  retry(): void {
    this.attempt.update(n => n + 1);
  }
}
