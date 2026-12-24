import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of, throwError } from 'rxjs';
import { BattleReportService } from '../../../core/services/battle-report.service';
import { makeBattleReport } from '../../../testing/builders';
import { BattleReportComponent } from './battle-report.component';

describe('BattleReportComponent', () => {
  let reports: jasmine.SpyObj<BattleReportService>;

  const open = async () => {
    const harness = await RouterTestingHarness.create('/battles/enc-7');
    harness.detectChanges();
    return harness;
  };

  beforeEach(() => {
    reports = jasmine.createSpyObj<BattleReportService>('BattleReportService', ['get']);
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'battles/:id', component: BattleReportComponent }]), { provide: BattleReportService, useValue: reports }],
    });
  });

  it('shows the report in the URL', async () => {
    reports.get.and.returnValue(of(makeBattleReport({ name: 'Ruins' })));
    const harness = await open();
    expect(reports.get).toHaveBeenCalledWith('enc-7');
    expect(harness.routeNativeElement!.querySelector('h1')!.textContent).toBe('Ruins');
  });

  it('explains a missing report, and retries', async () => {
    reports.get.and.returnValue(throwError(() => new HttpErrorResponse({ status: 404 })));
    const harness = await open();
    expect(harness.routeNativeElement!.textContent).toContain("There's no report for this battle");
    reports.get.and.returnValue(of(makeBattleReport()));
    harness.routeNativeElement!.querySelector<HTMLButtonElement>('.problem button')!.click();
    harness.detectChanges();
    harness.detectChanges();
    expect(harness.routeNativeElement!.querySelector('app-battle-report-view')).not.toBeNull();
  });
});
