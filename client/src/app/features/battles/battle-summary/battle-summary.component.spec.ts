import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { BattleReportService } from '../../../core/services/battle-report.service';
import { makeBattleCombatant, makeBattleReport } from '../../../testing/builders';
import { BattleSummaryComponent } from './battle-summary.component';

describe('BattleSummaryComponent', () => {
  let fixture: ComponentFixture<BattleSummaryComponent>;
  let reports: jasmine.SpyObj<BattleReportService>;
  const el = () => fixture.nativeElement as HTMLElement;
  const failure = (status: number) => throwError(() => new HttpErrorResponse({ status }));

  const show = () => {
    fixture = TestBed.createComponent(BattleSummaryComponent);
    fixture.componentRef.setInput('encounterId', 'enc-1');
    fixture.detectChanges();
  };

  beforeEach(async () => {
    reports = jasmine.createSpyObj<BattleReportService>('BattleReportService', ['get']);
    await TestBed.configureTestingModule({
      imports: [BattleSummaryComponent],
      providers: [provideRouter([]), { provide: BattleReportService, useValue: reports }],
    }).compileComponents();
  });

  it('shows the party only, with counts under the percentages, and links to the report', () => {
    reports.get.and.returnValue(of(makeBattleReport({ combatants: [
      makeBattleCombatant({ name: 'Mira', stats: { damageDealt: 9, damageTaken: 4, attacksRolled: 8, hits: 5, d20Average: 11.25 } }),
      makeBattleCombatant({ name: 'Goblin', side: 'enemy' }),
    ] })));
    show();
    expect(reports.get).toHaveBeenCalledWith('enc-1');
    const rows = [...el().querySelectorAll('tbody tr')];
    expect(rows.length).toBe(1);
    expect([...rows[0].children].map(c => c.textContent!.trim())).toEqual(['Mira', '9', '4', '63%5 / 8', '–', '11.3', '0']);
    expect(el().querySelector('.highlights')!.textContent).toContain('Most damage: Mira, 9');
    expect(el().querySelector('.full-report')!.getAttribute('href')).toBe('/battles/enc-1');
  });

  it('gives each character\'s most telling insight, by name', () => {
    reports.get.and.returnValue(of(makeBattleReport({ combatants: [
      makeBattleCombatant({ name: 'Mira', insights: [
        { rule: 'unused_heal', tone: 'bad', text: 'Never used Mend; Bram fell in round 3.' }, { rule: 'luck', tone: 'neutral', text: 'Second.' },
      ] }),
      makeBattleCombatant({ id: 'bram', name: 'Bram' }),
    ] })));
    show();
    const lines = [...el().querySelectorAll('app-insight-list li')].map(li => li.querySelector('.text')!.textContent);
    expect(lines).toEqual(['Mira: Never used Mend; Bram fell in round 3.']);
  });

  it('offers a retry when loading fails, and shows the report once it works', () => {
    reports.get.and.returnValue(failure(500));
    show();
    reports.get.and.returnValue(of(makeBattleReport()));
    el().querySelector<HTMLButtonElement>('.retry')!.click();
    fixture.detectChanges();
    expect(el().querySelector('table')).not.toBeNull();
  });

  it('says so when the battle has no report', () => {
    reports.get.and.returnValue(failure(404));
    show();
    expect(el().textContent).toContain("There's no report");
    expect(el().querySelector('.retry')).toBeNull();
  });
});
