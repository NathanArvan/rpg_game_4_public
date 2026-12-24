import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { toSignal, toObservable } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { catchError, combineLatest, map, of, startWith, switchMap } from 'rxjs';
import { BattleReportService } from '../../../core/services/battle-report.service';
import { BattleReport } from '../battle.model';
import { loadProblem } from '../load-problem';
import { BattleReportViewComponent } from '../battle-report-view/battle-report-view.component';

type State = { report?: BattleReport; problem?: string };

/** `/battles/:id`: loads one battle's report (H2.2b, SPRINT_H2_2B V3). */
@Component({
  selector: 'app-battle-report',
  standalone: true,
  imports: [RouterLink, BattleReportViewComponent],
  templateUrl: './battle-report.component.html',
  styleUrl: './battle-report.component.scss',
})
export class BattleReportComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly reports = inject(BattleReportService);
  private readonly attempt = signal(0);

  private readonly state = toSignal(
    combineLatest([this.route.paramMap.pipe(map(p => p.get('id') ?? '')), toObservable(this.attempt)]).pipe(
      switchMap(([id]) => this.reports.get(id).pipe(
        map((report): State => ({ report })),
        catchError((e: HttpErrorResponse) => of<State>({
          problem: e.status === 404 ? "There's no report for this battle, or you weren't in it." : loadProblem(e),
        })),
        startWith<State>({}),
      ))),
    { initialValue: {} as State });

  readonly report = computed(() => this.state().report ?? null);
  readonly problem = computed(() => this.state().problem ?? null);

  retry(): void {
    this.attempt.update(n => n + 1);
  }
}
