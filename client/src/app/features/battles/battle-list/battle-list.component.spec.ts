import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of, throwError } from 'rxjs';
import { BattleReportService } from '../../../core/services/battle-report.service';
import { QuickBattleService } from '../../../core/services/quick-battle.service';
import { makeBattleSummary } from '../../../testing/builders';
import { BattleListComponent } from './battle-list.component';

describe('BattleListComponent', () => {
  let reports: jasmine.SpyObj<BattleReportService>;
  let harness: RouterTestingHarness;
  const el = () => harness.routeNativeElement!;
  const page = (page: number, total: number, battles = [makeBattleSummary()]) => of({ battles, total, page, pageSize: 20 });

  const open = async (url: string) => {
    harness = await RouterTestingHarness.create(url);
    await harness.fixture.whenStable();
    harness.detectChanges();
  };

  beforeEach(() => {
    reports = jasmine.createSpyObj<BattleReportService>('BattleReportService', ['list']);
    reports.list.and.returnValue(page(1, 1));
    const quickBattle = jasmine.createSpyObj<QuickBattleService>('QuickBattleService', ['listPresets']);
    quickBattle.listPresets.and.resolveTo([{ id: 'skirmish', name: 'Skirmish', description: '' }]);
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'battles', component: BattleListComponent }]),
        { provide: BattleReportService, useValue: reports }, { provide: QuickBattleService, useValue: quickBattle },
      ],
    });
  });

  it('lists battles, linking to their reports', async () => {
    reports.list.and.returnValue(page(1, 2, [
      makeBattleSummary({ encounterId: 'e1', name: 'Ruins', winningSide: 'enemy' }),
      makeBattleSummary({ encounterId: 'e2', winningSide: 'enemy', myCharacters: [] }), // the GM's
    ]));
    await open('/battles');
    expect(el().querySelector('tbody a')!.getAttribute('href')).toBe('/battles/e1');
    expect([...el().querySelectorAll('.outcome')].map(o => o.textContent)).toEqual(['Defeat', 'Enemies win']);
    expect(el().querySelector('.pages')).toBeNull();
  });

  it('reads the page and filters from the URL, and a new filter starts at page 1', async () => {
    reports.list.and.returnValue(page(2, 45));
    await open('/battles?page=2&preset=skirmish');
    expect(reports.list).toHaveBeenCalledWith({ page: 2, outcome: '', presetId: 'skirmish' });
    expect(el().querySelector<HTMLSelectElement>('[data-testid=preset-filter]')!.value).toBe('skirmish');
    expect(el().querySelector('.pages')!.textContent).toContain('21–21 of 45');

    const outcome = el().querySelector<HTMLSelectElement>('[data-testid=outcome-filter]')!;
    outcome.value = 'party';
    outcome.dispatchEvent(new Event('change'));
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/battles?preset=skirmish&outcome=party');
    expect(reports.list.calls.mostRecent().args[0]).toEqual({ page: 1, outcome: 'party', presetId: 'skirmish' });
  });

  it('tells an empty list from an empty filter, and a login problem from a failure', async () => {
    reports.list.and.returnValue(page(1, 0, []));
    await open('/battles');
    expect(el().querySelector('.empty')!.textContent).toContain('No battles yet');
    await harness.navigateByUrl('/battles?outcome=draw');
    harness.detectChanges();
    expect(el().querySelector('.empty')!.textContent).toContain('No battles match');

    reports.list.and.returnValue(throwError(() => new HttpErrorResponse({ status: 401 })));
    await harness.navigateByUrl('/battles');
    harness.detectChanges();
    expect(el().querySelector('.problem')!.textContent).toContain('Log in');
  });
});
