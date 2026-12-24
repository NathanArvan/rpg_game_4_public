import { ComponentFixture, TestBed } from '@angular/core/testing';
import { diceStats, makeBattleCombatant } from '../../../testing/builders';
import { CombatantDetailsComponent } from './combatant-details.component';

describe('CombatantDetailsComponent', () => {
  let fixture: ComponentFixture<CombatantDetailsComponent>;
  const el = () => fixture.nativeElement as HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [CombatantDetailsComponent] }).compileComponents();
    fixture = TestBed.createComponent(CombatantDetailsComponent);
  });

  it('leaves out everything that didn\'t happen', () => {
    fixture.componentRef.setInput('combatant', makeBattleCombatant({ stats: { damageTaken: 3, attacksAgainst: 4, missesAgainst: 1, expectedHitsAgainst: 2.5 } }));
    fixture.detectChanges();
    expect([...el().querySelectorAll('h4')].map(h => h.textContent)).toEqual(['Defending']);
    expect(el().querySelector('dd')!.textContent).toBe('1 of 4 (1.5 expected)');
    expect(el().querySelector('app-dice-histogram')).toBeNull();
    expect(el().querySelector('.actions')).toBeNull();
  });

  it('shows the dice once someone rolled', () => {
    fixture.componentRef.setInput('combatant', makeBattleCombatant({ stats: { ...diceStats(4, 4, 19), hits: 1, expectedHits: 1.4 } }));
    fixture.detectChanges();
    expect(el().textContent).toContain('Average 9.0');
    expect(el().querySelector('svg')!.getAttribute('aria-label')).toBe('d20 rolls: 4 came up 2×, 19 came up 1×');
    expect(el().querySelectorAll('.bar').length).toBe(2);
  });
});
