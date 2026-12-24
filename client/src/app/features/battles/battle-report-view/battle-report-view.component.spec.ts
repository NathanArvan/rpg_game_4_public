import { ComponentFixture, TestBed } from '@angular/core/testing';
import { makeBattleReport } from '../../../testing/builders';
import { BATTLE_REPORT, BATTLE_REPORT_FOGGED } from '../../lab/scenes/battle-end.scene';
import { BattleReport } from '../battle.model';
import { BattleReportViewComponent } from './battle-report-view.component';

describe('BattleReportViewComponent', () => {
  let fixture: ComponentFixture<BattleReportViewComponent>;
  const el = () => fixture.nativeElement as HTMLElement;
  const text = (e: Element | null) => e!.textContent!.replace(/\s+/g, ' ').trim();
  const names = (side: string) => [...el().querySelectorAll(`[data-side=${side}] .combatant`)].map(r => r.getAttribute('data-combatant'));

  const show = async (report: BattleReport) => {
    await TestBed.configureTestingModule({ imports: [BattleReportViewComponent] }).compileComponents();
    fixture = TestBed.createComponent(BattleReportViewComponent);
    fixture.componentRef.setInput('report', report);
    fixture.detectChanges();
  };

  it('compares both sides', async () => {
    await show(BATTLE_REPORT.report!);
    expect(text(el().querySelector('.head'))).toContain('Victory after 5 rounds · Ruins');
    expect(text(el().querySelector('.comparison tbody tr'))).toBe('Damage dealt6445');
    expect(text(el().querySelectorAll('.comparison tbody tr')[1])).toBe('Hits62% (13 / 21)58% (11 / 19)');
    expect(el().querySelector('.note')).toBeNull();
  });

  it('lists what stood out for each character who has something', async () => {
    await show(BATTLE_REPORT.report!);
    const cards = [...el().querySelectorAll('[data-insights]')];
    expect(cards.map(c => c.getAttribute('data-insights'))).toEqual(['Kestrel', 'Bram']);
    expect(text(cards[0])).toContain('High ground turned 2 misses into hits.');
  });

  it('leaves the section out when nothing did', async () => {
    await show(makeBattleReport());
    expect(el().querySelector('.insights')).toBeNull();
  });

  it('sorts within each side: highest first, then lowest, then the battle\'s order', async () => {
    await show(BATTLE_REPORT.report!);
    const sort = () => { el().querySelector<HTMLButtonElement>('[data-sort=taken]')!.click(); fixture.detectChanges(); };
    sort();
    expect(names('party')).toEqual(['Bram', 'Mira', 'Kestrel']);
    expect(names('enemy')[0]).toBe('Ogre');
    expect(el().querySelector('th[aria-sort]')!.getAttribute('aria-sort')).toBe('descending');
    sort();
    expect(names('party')).toEqual(['Kestrel', 'Mira', 'Bram']);
    sort();
    expect(names('party')).toEqual(['Kestrel', 'Bram', 'Mira']);
    expect(el().querySelector('th[aria-sort]')).toBeNull();
  });

  it('opens and closes a combatant\'s details', async () => {
    await show(BATTLE_REPORT.report!);
    const button = el().querySelector<HTMLButtonElement>('[data-combatant=Kestrel] .open')!;
    button.click();
    fixture.detectChanges();
    expect(button.getAttribute('aria-expanded')).toBe('true');
    const details = text(el().querySelector('app-combatant-details'));
    expect(details).toContain('7 of 10 (6.1 expected)');
    expect(details).toContain('High ground turned 2 misses into hits');
    expect(details).toContain('Twin Shot');
    button.click();
    fixture.detectChanges();
    expect(el().querySelector('app-combatant-details')).toBeNull();
  });

  it('explains the unseen enemies in a fogged report', async () => {
    await show(BATTLE_REPORT_FOGGED.report!);
    expect(names('enemy').at(-1)).toBe('Unseen enemies');
    expect(text(el().querySelector('.note'))).toContain('never saw some of the enemies');
  });
});
