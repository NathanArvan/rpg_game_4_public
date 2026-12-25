import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideStore, Store } from '@ngxs/store';
import { PlanningPhaseStarted } from '../../../state/encounter/encounter.actions';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { MapState } from '../../../state/map/map.state';
import { MapInitialized } from '../../../state/map/map.actions';
import { GameHubService } from '../../../core/services/game-hub.service';
import { GmEnemyPlannerComponent } from './gm-enemy-planner.component';
import { makePlanningCombatant } from '../../../testing/builders';

describe('GmEnemyPlannerComponent', () => {
  let component: GmEnemyPlannerComponent;
  let fixture: ComponentFixture<GmEnemyPlannerComponent>;

  const hubSpy = jasmine.createSpyObj('GameHubService', ['addMonster', 'planEnemyAction', 'lockInEnemies']);

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [GmEnemyPlannerComponent],
      providers: [
        provideStore([EncounterState, MapState]),
        { provide: GameHubService, useValue: hubSpy },
      ],
    })
    .compileComponents();

    fixture = TestBed.createComponent(GmEnemyPlannerComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('labels AI monsters with an AI badge and manual ones as defending', () => {
    TestBed.inject(Store).dispatch(new PlanningPhaseStarted(1, 300, [
      makePlanningCombatant({ id: 'm1', userId: 'gm', characterName: 'Goblin', combatantType: 'monster', isAiControlled: true }),
      makePlanningCombatant({ id: 'm2', userId: 'gm', characterName: 'Puppet', combatantType: 'monster', isAiControlled: false }),
    ]));
    fixture.detectChanges();

    const rows: HTMLElement[] = Array.from(fixture.nativeElement.querySelectorAll('.enemy-row'));
    expect(rows.length).toBe(2);
    expect(rows[0].querySelector('.enemy-plan-badge.ai')?.textContent).toContain('AI');
    expect(rows[1].querySelector('.enemy-plan-badge.empty')?.textContent).toContain('will defend');
  });

  it('offers Escape only to a monster on the map\'s edge, and queues it (SPRINT_H2_2 E1)', () => {
    const store = TestBed.inject(Store);
    store.dispatch(new PlanningPhaseStarted(1, 300, [
      makePlanningCombatant({ id: 'm1', combatantType: 'monster' }), makePlanningCombatant({ id: 'm2', combatantType: 'monster' }),
    ], { move: 1, escape: 1 }));
    store.dispatch(new MapInitialized('enc', 20, 20, { m1: { x: 19, y: 4 }, m2: { x: 5, y: 5 } }));
    fixture.detectChanges();
    const rows: HTMLElement[] = Array.from(fixture.nativeElement.querySelectorAll('.enemy-row'));
    expect(rows[1].querySelector('[data-testid=enemy-escape]')).toBeNull();
    (rows[0].querySelector('[data-testid=enemy-escape]') as HTMLElement).click();
    expect(component.getPlan('m1')?.map(a => a.type)).toEqual(['escape']);
    expect(component.canEscape(store.selectSnapshot(EncounterState.combatants)[0])).toBeFalse(); // it ends the queue
  });
});
