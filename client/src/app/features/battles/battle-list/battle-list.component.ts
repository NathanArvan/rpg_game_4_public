import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, combineLatest, of, switchMap, tap } from 'rxjs';
import { BattleReportService } from '../../../core/services/battle-report.service';
import { QuickBattleService } from '../../../core/services/quick-battle.service';
import { QuickBattlePresetDto } from '../../../contracts/hub-contracts.generated';
import { BattleList, BattleSummary } from '../battle.model';
import { outcomeLabel, outcomeTone } from '../battle-format';
import { loadProblem } from '../load-problem';

/** `/battles`: the caller's past battles, newest first, 20 a page (H2.2b, SPRINT_H2_2B V2). The filters and page are in the URL. */
@Component({
  selector: 'app-battle-list',
  standalone: true,
  imports: [DatePipe, RouterLink],
  templateUrl: './battle-list.component.html',
  styleUrl: './battle-list.component.scss',
})
export class BattleListComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly reports = inject(BattleReportService);
  private readonly attempt = signal(0);

  /** The last list that loaded; it stays up, dimmed, while the next one loads. */
  readonly list = signal<BattleList | null>(null);
  readonly loading = signal(true);
  readonly problem = signal<string | null>(null);
  readonly outcome = signal('');
  readonly presetId = signal('');
  readonly presets = signal<QuickBattlePresetDto[]>([]);

  readonly outcomes = [
    { id: 'party', label: 'Party won' }, { id: 'enemy', label: 'Enemies won' }, { id: 'draw', label: 'Draw' }, { id: 'retreat', label: 'Retreat' },
    { id: 'abandoned', label: 'Abandoned' },
  ];
  readonly filtered = computed(() => !!this.outcome() || !!this.presetId());
  readonly range = computed(() => {
    const l = this.list();
    if (!l || l.battles.length === 0) return '';
    const first = (l.page - 1) * l.pageSize + 1;
    return `${first}–${first + l.battles.length - 1} of ${l.total}`;
  });
  readonly hasOlder = computed(() => {
    const l = this.list();
    return !!l && l.page * l.pageSize < l.total;
  });

  constructor() {
    combineLatest([this.route.queryParamMap, toObservable(this.attempt)]).pipe(
      switchMap(([params]) => {
        this.outcome.set(params.get('outcome') ?? '');
        this.presetId.set(params.get('preset') ?? '');
        this.loading.set(true);
        this.problem.set(null);
        const page = Math.max(1, Math.floor(Number(params.get('page'))) || 1);
        return this.reports.list({ page, outcome: this.outcome(), presetId: this.presetId() }).pipe(
          tap(list => this.list.set(list)),
          catchError((e: HttpErrorResponse) => { this.problem.set(loadProblem(e)); return of(null); }),
        );
      }),
      takeUntilDestroyed(),
    ).subscribe(() => this.loading.set(false));

    // The names for the preset filter come over the hub; without them the list still works.
    inject(QuickBattleService).listPresets().then(
      presets => this.presets.set(presets),
      e => console.warn('[battles] no presets for the filter:', e));
  }

  label = (b: BattleSummary): string => outcomeLabel(b.winningSide, b.myCharacters.length > 0);
  tone = (b: BattleSummary) => outcomeTone(b.winningSide);

  filter(params: { outcome?: string; preset?: string }): void {
    const set = Object.fromEntries(Object.entries(params).map(([k, v]) => [k, v || null]));
    void this.router.navigate([], { relativeTo: this.route, queryParams: { ...set, page: null }, queryParamsHandling: 'merge' });
  }

  goTo(page: number): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: { page: page > 1 ? page : null }, queryParamsHandling: 'merge' });
  }

  retry(): void {
    this.attempt.update(n => n + 1);
  }
}
