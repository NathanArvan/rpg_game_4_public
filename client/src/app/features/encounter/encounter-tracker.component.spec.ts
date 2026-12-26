import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Store, provideStore } from '@ngxs/store';
import { AuthService } from '../../core/services/auth.service';
import { makePlanningCombatant, makeStamina, STAMINA_RULES } from '../../testing/builders';
import { PlanningPhaseStarted } from '../../state/encounter/encounter.actions';
import { EncounterState } from '../../state/encounter/encounter.state';
import { FeedState } from '../../state/feed/feed.state';
import { MapState } from '../../state/map/map.state';
import { EncounterTrackerComponent } from './encounter-tracker.component';

describe('EncounterTrackerComponent', () => {
  let fixture: ComponentFixture<EncounterTrackerComponent>;

  /** Every bar as [testid, text, width]. */
  const vitals = () => [...fixture.nativeElement.querySelectorAll('.vital')].map((v: any) =>
    [v.dataset.testid, v.textContent.trim(), v.querySelector('.vital-bar > span').style.width]);

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [EncounterTrackerComponent],
      providers: [provideStore([EncounterState, MapState, FeedState]), { provide: AuthService, useValue: { getUserId: () => 'me' } }],
    }).compileComponents();
    fixture = TestBed.createComponent(EncounterTrackerComponent);
  });

  const show = (stamina: boolean) => {
    const rows = [
      makePlanningCombatant({ id: 'bram', currentHp: 12, maxHp: 24, stamina: stamina ? makeStamina({ current: 9 }) : null }),
      makePlanningCombatant({ id: 'wren', currentHp: 14, maxHp: 14, stamina: stamina ? makeStamina({ current: -2 }) : null }),
      makePlanningCombatant({ id: 'kes', currentHp: 0, maxHp: 14, isDefeated: true, status: 'downed', bleedoutRoundsLeft: 2,
        stamina: stamina ? makeStamina({ current: 3 }) : null }),
      makePlanningCombatant({ id: 'goblin', currentHp: 0, isDefeated: true, status: 'dead', stamina: stamina ? makeStamina() : null }),
    ];
    TestBed.inject(Store).dispatch(new PlanningPhaseStarted(1, 0, rows, undefined, [], stamina ? STAMINA_RULES : null));
    fixture.detectChanges();
  };

  it('shows HP as numbers and a bar, and no stamina without the stamina rules', () => {
    show(false);
    expect(vitals()).toEqual([
      ['tracker-hp', '12/24', '50%'], ['tracker-hp', '14/14', '100%'], ['tracker-hp', '0/14', '0%'], // the dead have none
    ]);
  });

  it('shows current and maximum stamina for everyone standing, with an empty bar in debt', () => {
    show(true);
    expect(vitals()).toEqual([
      ['tracker-hp', '12/24', '50%'], ['tracker-stamina', '9/12', '75%'],
      ['tracker-hp', '14/14', '100%'], ['tracker-stamina', '-2/12', '0%'],
      ['tracker-hp', '0/14', '0%'],
    ]);
    const winded = fixture.nativeElement.querySelectorAll('[data-testid=tracker-stamina]')[1];
    expect(winded.classList).toContain('empty');
    expect(winded.title).toContain('Winded');
  });
});
