import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { provideStore, Store } from '@ngxs/store';
import { GridComponent } from './grid.component';
import { GameHubService } from '../../../core/services/game-hub.service';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { MapState } from '../../../state/map/map.state';
import { PlanningPhaseStarted, SelectMyCombatant, SetMyPlannedAction } from '../../../state/encounter/encounter.actions';
import { PlanningCombatantDto, AbilityDto, IntelDto } from '../../../contracts/hub-contracts.generated';
import { MapInitialized } from '../../../state/map/map.actions';
import { ResolutionPlaybackService } from '../../../core/services/resolution-playback.service';
import { PLAYBACK_TIMING } from '../../../core/services/playback-timeline';
import { makeAbility, makeActiveCondition, makeAttack, makeCondition, makeMove, makePayload, makePlanningCombatant, makePreparedAbility, makeTick, makeIntel, makeStamina, STAMINA_RULES } from '../../../testing/builders';

describe('GridComponent', () => {
  let fixture: ComponentFixture<GridComponent>;
  let grid: GridComponent;
  let store: Store;
  const hub = jasmine.createSpyObj<GameHubService>('GameHubService', ['planAction', 'lockIn', 'forceResolve', 'planEnemyAction', 'abandonEncounter']);

  // Quick Battle: the user's ID is on every row, but only the "player" rows are theirs to plan.
  const row = (id: string, name: string, combatantType: string, isDefeated = false, movementRange = 6, maxAp = 4,
    abilities: AbilityDto[] = [], cooldowns: Record<string, number> = {}): PlanningCombatantDto =>
    makePlanningCombatant({ id, characterName: name, isDefeated, combatantType, isAiControlled: combatantType === 'monster',
      movementRange, maxAp, abilities, cooldowns });

  const powerStrike: AbilityDto = makeAbility({ id: 'power_strike', name: 'Power Strike', apCost: 3, cooldown: 2, tags: ['melee'] });

  beforeEach(async () => {
    hub.planAction.calls.reset();
    hub.planAction.and.resolveTo();
    await TestBed.configureTestingModule({
      imports: [GridComponent],
      providers: [provideStore([EncounterState, MapState]), { provide: GameHubService, useValue: hub }],
    }).compileComponents();

    fixture = TestBed.createComponent(GridComponent);
    grid = fixture.componentInstance;
    grid.myUserId = 'me';
    grid.joinCode = 'QB1234';
    store = TestBed.inject(Store);
    fixture.detectChanges();
    store.dispatch(new PlanningPhaseStarted(1, 0, [
      row('bruiser', 'Bruiser', 'player'),
      row('scout', 'Scout', 'player'),
      row('fallen', 'Fallen', 'player', true),
      row('goblin', 'Goblin', 'monster'),
    ]));
  });

  it('counts only living player rows as mine, not the enemy rows that carry my user ID', () => {
    expect(grid.myCombatants.map(c => c.id)).toEqual(['bruiser', 'scout']);
    expect(grid.controlsSeveral).toBeTrue();
  });

  it('lets the GM end the encounter, after a confirm (SPRINT_H2_1 P5)', () => {
    hub.abandonEncounter.calls.reset();
    const confirm = spyOn(window, 'confirm').and.returnValue(false);
    grid.onAbandon();
    expect(hub.abandonEncounter).not.toHaveBeenCalled();
    confirm.and.returnValue(true);
    grid.onAbandon();
    expect(hub.abandonEncounter).toHaveBeenCalledWith('QB1234');
  });

  it('plans for the first character until another is selected', () => {
    expect(grid.selected?.id).toBe('bruiser');
    store.dispatch(new SelectMyCombatant('scout'));
    expect(grid.selected?.id).toBe('scout');
  });

  it('sends the plan for the selected character and counts it toward Lock In All', () => {
    store.dispatch(new SelectMyCombatant('scout'));
    grid.planDefend();

    expect(hub.planAction).toHaveBeenCalledWith('QB1234', { actions: [jasmine.objectContaining({ type: 'defend' })] }, 'scout');
    expect(grid.plannedCount).toBe(1);
    expect(grid.lockInLabel).toBe('Lock In All (1/2 planned)');
  });

  it("highlights move cells out to the selected character's own movement range", () => {
    store.dispatch(new PlanningPhaseStarted(1, 0, [
      row('bruiser', 'Bruiser', 'player', false, 4),
      row('scout', 'Scout', 'player', false, 8),
    ]));
    store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 0, y: 0 }, scout: { x: 0, y: 10 } }));

    expect(grid.isInRange({ x: 4, y: 4 })).toBeTrue();   // bruiser: 4 cells
    expect(grid.isInRange({ x: 5, y: 0 })).toBeFalse();

    store.dispatch(new SelectMyCombatant('scout'));
    expect(grid.isInRange({ x: 8, y: 10 })).toBeTrue();  // scout: 8 cells
    expect(grid.isInRange({ x: 9, y: 10 })).toBeFalse();
  });

  describe('fog of war (3C PR 1)', () => {
    const place = (fogOfWar: boolean) => store.dispatch(new MapInitialized('enc-1', 20, 20, {
      bruiser: { x: 0, y: 0 }, scout: { x: 0, y: 2 }, goblin: { x: 5, y: 0 },
    }, { fogOfWar }));

    it('lights only what my characters see, and every other cell reads "Out of sight"', () => {
      place(true);
      const lit = grid.litCells()!;
      expect(lit.has('8,0')).toBeTrue();   // 8 from the bruiser: vision 8
      expect(lit.has('9,0')).toBeFalse();
      expect(lit.has('5,0')).toBeTrue();   // the goblin's cell
      expect(grid.cellTitles()['9,0']).toContain('Out of sight');
      expect(grid.cellTitles()['3,0']).toBeUndefined();
    });

    it('nothing is fogged without fog of war', () => {
      place(false);
      expect(grid.litCells()).toBeNull();
      expect(grid.cellTitles()['9,0']).toBeUndefined();
    });

    it('the GM sees everything, and through the party\'s eyes with Party vision on', () => {
      grid.isGm = true;
      place(true);
      expect(grid.partyVisionAvailable()).toBeTrue();
      expect(grid.litCells()).toBeNull();
      grid.partyVision.set(true);
      expect(grid.litCells()!.has('8,0')).toBeTrue();
      expect(grid.litCells()!.has('9,0')).toBeFalse();
    });
  });

  describe('action points (3B.2)', () => {
    beforeEach(() => {
      store.dispatch(new PlanningPhaseStarted(1, 0, [
        row('bruiser', 'Bruiser', 'player', false, 4, 4),
        row('goblin', 'Goblin', 'monster'),
      ]));
      store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 0, y: 0 }, goblin: { x: 5, y: 0 } }));
    });

    it('appends each click to the queue and sends the whole queue', () => {
      grid.onCellClick({ x: 3, y: 0 });                 // move (1 AP)
      grid.onCellClick({ x: 5, y: 0 });                 // goblin is 2 cells from (3,0): ranged (2 AP)

      expect(grid.selectedPlan.map(a => a.type)).toEqual(['move', 'ranged_attack']);
      expect(hub.planAction).toHaveBeenCalledWith('QB1234', { actions: grid.selectedPlan }, 'bruiser');
      expect(grid.apUsed).toBe(3);
      expect(grid.plannedActionSummary).toBe('1. Move to (3, 0) → 2. Ranged Attack on Goblin');
    });

    it('measures melee reach from where the queued moves end', () => {
      grid.onCellClick({ x: 4, y: 0 });                 // move next to the goblin
      grid.onCellClick({ x: 5, y: 0 });
      expect(grid.selectedPlan[1].type).toBe('melee_attack');
    });

    it('shares the movement range across moves, measured from the last queued move', () => {
      grid.onCellClick({ x: 3, y: 0 });                 // 3 of 4 cells used
      expect(grid.moveCellsLeft).toBe(1);
      expect(grid.isInRange({ x: 3, y: 1 })).toBeTrue();
      expect(grid.isInRange({ x: 3, y: 2 })).toBeFalse();
      expect(grid.isInRange({ x: 1, y: 0 })).toBeFalse(); // back toward the start is 2 cells
    });

    it('ignores actions the AP budget cannot pay for', () => {
      grid.planDefend();                                 // 1
      grid.onCellClick({ x: 5, y: 0 });                  // ranged 2 → 3
      expect(grid.canAffordDefend).toBeTrue();
      grid.onCellClick({ x: 5, y: 0 });                  // another ranged would be 5 > 4
      expect(grid.selectedPlan.length).toBe(2);
      grid.planDefend();                                 // 4
      expect(grid.apUsed).toBe(4);
      expect(grid.canAffordDefend).toBeFalse();
      expect(grid.isInRange({ x: 1, y: 0 })).toBeFalse(); // no AP left to move
    });

    it('undo drops the last action and clear sends an empty queue', () => {
      grid.onCellClick({ x: 2, y: 0 });
      grid.planDefend();
      grid.undoLast();
      expect(grid.selectedPlan.map(a => a.type)).toEqual(['move']);

      grid.clearPlan();
      expect(grid.selectedPlan).toEqual([]);
      expect(hub.planAction).toHaveBeenCalledWith('QB1234', { actions: [] }, 'bruiser');
      expect(grid.plannedCount).toBe(0);
    });

    it('clicking the last queued move target again undoes it', () => {
      grid.onCellClick({ x: 2, y: 0 });
      grid.onCellClick({ x: 2, y: 0 });
      expect(grid.selectedPlan).toEqual([]);
    });
  });

  describe('conditions at planning (3B.4 PR 3)', () => {
    const condition = (id: string, name: string, modifiers: { movement?: number; ap?: number; blocks?: string[] }) =>
      makeActiveCondition({ condition: makeCondition({ id, name, modifiers }) });

    it('uses the effective budgets the server sends and names the conditions behind them', () => {
      store.dispatch(new PlanningPhaseStarted(1, 0, [
        makePlanningCombatant({ id: 'bruiser', characterName: 'Bruiser', movementRange: 4, maxAp: 3, baseMovementRange: 6, baseMaxAp: 4,
          conditions: [condition('slowed', 'Slowed', { movement: -2 }), condition('weakened', 'Weakened', { ap: -1 })] }),
        row('goblin', 'Goblin', 'monster'),
      ]));
      store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 0, y: 0 }, goblin: { x: 9, y: 9 } }));

      expect(grid.maxAp).toBe(3);
      expect(grid.apNote).toBe('-1 Weakened');
      expect(grid.moveNote).toBe('-2 Slowed');
      expect(grid.isInRange({ x: 4, y: 0 })).toBeTrue();
      expect(grid.isInRange({ x: 5, y: 0 })).toBeFalse();
    });

    it('a Rooted character gets no move highlight and can\'t queue a move, but can still attack', () => {
      store.dispatch(new PlanningPhaseStarted(1, 0, [
        makePlanningCombatant({ id: 'bruiser', characterName: 'Bruiser', blocks: [{ kind: 'move', conditionId: 'rooted', conditionName: 'Rooted' }] }),
        row('goblin', 'Goblin', 'monster'),
      ]));
      store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 0, y: 0 }, goblin: { x: 5, y: 0 } }));

      expect(grid.isInRange({ x: 1, y: 0 })).toBeFalse();
      grid.onCellClick({ x: 1, y: 0 });
      grid.onCellClick({ x: 5, y: 0 });
      expect(grid.selectedPlan.map(a => a.type)).toEqual(['ranged_attack']);
    });

    it('a Stunned character skips the round: nothing to plan, counted as done for Lock In All', () => {
      store.dispatch(new PlanningPhaseStarted(1, 0, [
        makePlanningCombatant({ id: 'bruiser', characterName: 'Bruiser', blocks: [{ kind: 'all', conditionId: 'stunned', conditionName: 'Stunned' }] }),
        row('scout', 'Scout', 'player'),
        row('goblin', 'Goblin', 'monster'),
      ]));
      store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 0, y: 0 }, scout: { x: 0, y: 2 }, goblin: { x: 5, y: 0 } }));

      expect(grid.selected?.id).toBe('scout'); // the one who can act is picked first
      expect(grid.lockInLabel).toBe('Lock In All (1/2 planned)');
      expect(grid.actingPlannedCount).toBe(0);

      store.dispatch(new SelectMyCombatant('bruiser'));
      expect(grid.selectedSkips).toBe("Bruiser is Stunned and can't act this round.");
      grid.planDefend();
      grid.onCellClick({ x: 5, y: 0 });
      expect(grid.selectedPlan).toEqual([]);
      expect(hub.planAction).not.toHaveBeenCalled();
      fixture.detectChanges();
      expect(fixture.nativeElement.querySelector('[data-testid="skips-round"]')?.textContent).toContain('Stunned, skips this round');
    });

    it('when every character is stunned there is nothing to lock in', () => {
      const stun = [{ kind: 'all', conditionId: 'stunned', conditionName: 'Stunned' }];
      store.dispatch(new PlanningPhaseStarted(1, 0, [
        makePlanningCombatant({ id: 'bruiser', characterName: 'Bruiser', blocks: stun }),
        row('goblin', 'Goblin', 'monster'),
      ]));
      expect(grid.allSkip).toBeTrue();
      expect(grid.lockInLabel).toBe('Locked in ✓');
      hub.lockIn.calls.reset();
      grid.onLockIn();
      expect(hub.lockIn).not.toHaveBeenCalled();
    });
  });

  describe('bleedout (3B.5)', () => {
    const downed = (r: PlanningCombatantDto): PlanningCombatantDto =>
      ({ ...r, currentHp: 0, isDefeated: true, status: 'downed', bleedoutRoundsLeft: 2 });

    beforeEach(() => {
      store.dispatch(new PlanningPhaseStarted(1, 0, [
        row('bruiser', 'Bruiser', 'player'),
        downed(row('scout', 'Scout', 'player')),
        downed(row('goblin', 'Goblin', 'monster')),
      ]));
      store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 0, y: 0 }, scout: { x: 3, y: 0 }, goblin: { x: 9, y: 9 } }));
    });

    it('clicking a downed ally queues Stabilize only once the queued moves end next to them', () => {
      grid.onCellClick({ x: 3, y: 0 });                 // too far: nothing
      expect(grid.selectedPlan).toEqual([]);

      grid.onCellClick({ x: 2, y: 0 });                 // move next to the scout
      grid.onCellClick({ x: 3, y: 0 });                 // now: stabilize
      expect(grid.selectedPlan.map(a => [a.type, a.targetCombatantId])).toEqual([['move', null], ['stabilize', 'scout']]);
      expect(grid.apUsed).toBe(3);
      expect(grid.plannedActionSummary).toBe('1. Move to (2, 0) → 2. Stabilize Scout');
    });

    it('the Stabilize button targets downed allies only, and warns when they are out of reach', () => {
      const find = (id: string) => store.selectSnapshot(EncounterState.combatants).find(c => c.id === id)!;
      grid.toggleAbility('stabilize');
      expect(grid.armedHint).toContain('Stabilize: click a downed ally (adjacent when it resolves)');
      expect(grid.isAbilityTarget(find('scout'))).toBeTrue();
      expect(grid.isAbilityTarget(find('bruiser'))).toBeFalse();

      grid.onCellClick({ x: 3, y: 0 }); // the Scout, too far from (0, 0)
      expect(grid.selectedPlan.map(a => [a.type, a.targetCombatantId])).toEqual([['stabilize', 'scout']]);
      expect(grid.armedAbilityId).toBeNull();
      expect(grid.reachWarning).toBe('Scout is out of reach from (0, 0): move next to them before you Stabilize');
    });

    it('a downed ally is not selectable for planning, and shows the stabilize hint', () => {
      expect(grid.myCombatants.map(c => c.id)).toEqual(['bruiser']);
      expect(grid.downedAllies.map(c => c.id)).toEqual(['scout']);
    });

    it('clicking a downed enemy plans an attack on it (a finishing blow)', () => {
      grid.onCellClick({ x: 9, y: 9 });
      expect(grid.selectedPlan.map(a => [a.type, a.targetCombatantId])).toEqual([['ranged_attack', 'goblin']]);
    });
  });

  describe('resolution playback', () => {
    const tokenCells = () => Array.from(fixture.nativeElement.querySelectorAll('.token-layer .token') as NodeListOf<HTMLElement>)
      .map(t => `${t.textContent!.trim()[0]}@${t.dataset['x']},${t.dataset['y']}`);

    it('keeps tokens that only attack on the board while the round plays back', fakeAsync(() => {
      store.dispatch(new PlanningPhaseStarted(1, 0, [row('bruiser', 'Bruiser', 'player'), row('goblin', 'Goblin', 'monster')]));
      store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 0, y: 0 }, goblin: { x: 2, y: 0 } }));
      fixture.detectChanges();

      TestBed.inject(ResolutionPlaybackService).receiveResolution(makePayload({
        ticks: [makeTick({
          movements: [makeMove({ combatantId: 'bruiser', combatantName: 'Bruiser', path: [{ x: 0, y: 0 }, { x: 1, y: 0 }] })],
          attacks: [makeAttack({ attackerId: 'goblin', attackerName: 'Goblin', targetId: 'bruiser', targetName: 'Bruiser',
            hit: true, damage: 2, targetNewHp: 8, feedText: 'Goblin hits Bruiser' })],
        })],
      }));
      fixture.detectChanges();
      expect(tokenCells()).toEqual(['B@0,0', 'G@2,0']);  // a pause before the walk

      tick(PLAYBACK_TIMING.framePauseMs + PLAYBACK_TIMING.cameraMs);  // the path preview: an arrow, nobody moved yet
      fixture.detectChanges();
      expect(fixture.nativeElement.querySelectorAll('[data-testid="playback-paths"] polyline').length).toBe(1);
      expect(tokenCells()).toEqual(['B@0,0', 'G@2,0']);

      tick(PLAYBACK_TIMING.pathPreviewMs);              // the step, eased in and out
      fixture.detectChanges();
      expect(tokenCells()).toEqual(['B@1,0', 'G@2,0']);
      const bruiser = [...fixture.nativeElement.querySelectorAll('.token')].find((t: HTMLElement) => t.textContent!.trim().startsWith('B')) as HTMLElement;
      expect(bruiser.style.transitionTimingFunction).toContain('ease-in-out');

      tick(PLAYBACK_TIMING.maxStepMs);                 // the exchange: the Goblin and the Bruiser in the spotlight
      fixture.detectChanges();
      const token = (letter: string) => [...fixture.nativeElement.querySelectorAll('.token')]
        .find((t: HTMLElement) => t.textContent!.trim().startsWith(letter)) as HTMLElement;
      expect(token('G').classList).toContain('spotlight-actor');
      expect(token('B').classList).toContain('spotlight-target');
      expect(fixture.nativeElement.querySelectorAll('.spotlight-dimmed').length).toBe(0);

      tick(PLAYBACK_TIMING.spotlightLeadMs + PLAYBACK_TIMING.announceMs);  // it lands
      fixture.detectChanges();
      expect(tokenCells()).toEqual(['B@1,0', 'G@2,0']);
      expect(fixture.nativeElement.querySelectorAll('.aura-hit').length).toBe(1);
      expect(fixture.nativeElement.querySelectorAll('.aura-hurt').length).toBe(1);
      expect(fixture.nativeElement.querySelector('.float-damage')?.textContent.trim()).toBe('-2');

      tick(PLAYBACK_TIMING.impactMs + PLAYBACK_TIMING.betweenMs + PLAYBACK_TIMING.floatMs);
      fixture.detectChanges();
      expect(tokenCells()).toEqual(['B@1,0', 'G@2,0']);  // back on the map's (final) positions
    }));
  });

  it('dims everyone an exchange does not involve and rings its actor and target', () => {
    store.dispatch(new PlanningPhaseStarted(1, 0, [row('bruiser', 'Bruiser', 'player'), row('scout', 'Scout', 'player'), row('goblin', 'Goblin', 'monster')]));
    store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 0, y: 0 }, scout: { x: 5, y: 5 }, goblin: { x: 1, y: 0 } }));
    const playback = TestBed.inject(ResolutionPlaybackService);
    playback.spotlight.set({ lit: ['goblin', 'bruiser'], actor: 'goblin', targets: ['bruiser'] });
    fixture.detectChanges();
    const classesOf = (letter: string) => ([...fixture.nativeElement.querySelectorAll('.token')] as HTMLElement[])
      .find(t => t.textContent!.trim().startsWith(letter))!.classList;
    expect(classesOf('S')).toContain('spotlight-dimmed');
    expect(classesOf('G')).toContain('spotlight-actor');
    expect(classesOf('B')).toContain('spotlight-target');
    expect(classesOf('B')).not.toContain('spotlight-dimmed');

    playback.spotlight.set(null);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelectorAll('.spotlight-dimmed').length).toBe(0);
  });

  describe('tokens sharing a cell (SPRINT_3M B5)', () => {
    it('nudges a token passing through an ally so both stay visible', () => {
      store.dispatch(new PlanningPhaseStarted(1, 0, [row('bruiser', 'Bruiser', 'player'), row('scout', 'Scout', 'player')]));
      store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 2, y: 2 }, scout: { x: 2, y: 2 } }));
      fixture.detectChanges();

      const [first, second] = grid.tokens;
      expect(first.overlap).toBeUndefined();
      expect(second.overlap).toBe(1);
      expect(grid.tokenTransform(first)).toBe('translate(68px, 68px)');
      expect(grid.tokenTransform(second)).toBe('translate(76px, 60px)');
    });
  });

  describe('abilities (3B.3)', () => {
    beforeEach(() => {
      store.dispatch(new PlanningPhaseStarted(1, 0, [
        row('bruiser', 'Bruiser', 'player', false, 4, 4, [powerStrike]),
        row('scout', 'Scout', 'player'),
        row('goblin', 'Goblin', 'monster'),
      ]));
      store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 5, y: 5 }, scout: { x: 4, y: 5 }, goblin: { x: 5, y: 6 } }));
      hub.planAction.calls.reset();
    });

    it('arms an ability, shows its reach and legal targets, and queues it on a click', () => {
      grid.toggleAbility('power_strike');
      expect(grid.armedAbility?.id).toBe('power_strike');
      expect(grid.isInAbilityRange({ x: 6, y: 6 })).toBeTrue();
      expect(grid.isInAbilityRange({ x: 7, y: 5 })).toBeFalse();
      expect(grid.isInRange({ x: 6, y: 5 })).toBeFalse(); // move highlight hidden while armed

      const goblin = store.selectSnapshot(EncounterState.combatants).find(c => c.id === 'goblin')!;
      const scout = store.selectSnapshot(EncounterState.combatants).find(c => c.id === 'scout')!;
      expect(grid.isAbilityTarget(goblin)).toBeTrue();
      expect(grid.isAbilityTarget(scout)).toBeFalse(); // an ally

      grid.onCellClick({ x: 5, y: 6 });
      expect(hub.planAction).toHaveBeenCalledWith('QB1234',
        { actions: [jasmine.objectContaining({ type: 'ability', abilityId: 'power_strike', targetCombatantId: 'goblin' })] }, 'bruiser');
      expect(grid.armedAbilityId).toBeNull();
      expect(grid.apUsed).toBe(3);
      expect(grid.plannedActionSummary).toBe('Power Strike on Goblin');
    });

    it('disarms without queueing when the click is not on a legal target', () => {
      grid.toggleAbility('power_strike');
      grid.onCellClick({ x: 4, y: 5 }); // the Scout, an ally
      expect(hub.planAction).not.toHaveBeenCalled();
      expect(grid.armedAbilityId).toBeNull();
    });

    it('disarms on Escape and when switching characters', () => {
      grid.toggleAbility('power_strike');
      grid.onEscape();
      expect(grid.armedAbilityId).toBeNull();

      grid.toggleAbility('power_strike');
      store.dispatch(new SelectMyCombatant('scout'));
      expect(grid.armedAbilityId).toBeNull();
    });

    it('arms a basic attack like an ability and queues it as the plain action', () => {
      grid.toggleAbility('ranged_attack');
      expect(grid.armedHint).toContain('Ranged Attack: click an enemy (in sight when it resolves)');
      const goblin = store.selectSnapshot(EncounterState.combatants).find(c => c.id === 'goblin')!;
      expect(grid.isAbilityTarget(goblin)).toBeTrue();

      grid.onCellClick({ x: 5, y: 6 }); // next to the Bruiser: the button decides, not the distance
      expect(hub.planAction).toHaveBeenCalledWith('QB1234',
        { actions: [jasmine.objectContaining({ type: 'ranged_attack', targetCombatantId: 'goblin', abilityId: null })] }, 'bruiser');
      expect(grid.armedAbilityId).toBeNull();
      expect(grid.apUsed).toBe(2);
      expect(grid.reachWarning).toBeNull();
    });

    it('shows the reach of a Melee Attack, and warns when its target is too far', () => {
      store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 5, y: 5 }, goblin: { x: 5, y: 9 } }));
      grid.toggleAbility('melee_attack');
      expect(grid.isInAbilityRange({ x: 6, y: 6 })).toBeTrue();
      expect(grid.isInAbilityRange({ x: 7, y: 5 })).toBeFalse();

      grid.onCellClick({ x: 5, y: 9 });
      expect(grid.plannedActionSummary).toBe('Melee Attack on Goblin');
      expect(grid.reachWarning).toBe('Goblin is out of melee reach from (5, 5): wasted unless they come next to you');

      // Moving next to it first: nothing to warn about.
      grid.clearPlan();
      grid.onCellClick({ x: 5, y: 8 });
      grid.toggleAbility('melee_attack');
      grid.onCellClick({ x: 5, y: 9 });
      expect(grid.plannedActionSummary).toBe('1. Move to (5, 8) → 2. Melee Attack on Goblin');
      expect(grid.reachWarning).toBeNull();
    });
  });

  describe('multi-target & healing (3B.3)', () => {
    const twinShot: AbilityDto = makeAbility({ id: 'twin_shot', name: 'Twin Shot', apCost: 3, cooldown: 1, tags: ['ranged'],
      targeting: { kind: 'combatants', range: 8, count: 2 } });
    const cleave: AbilityDto = makeAbility({ id: 'cleave', name: 'Cleave', apCost: 3, cooldown: 2, tags: ['melee'],
      targeting: { kind: 'auto' } });
    const mend: AbilityDto = makeAbility({ id: 'mend', name: 'Mend', apCost: 2, cooldown: 2, tags: ['healing'],
      targeting: { filter: 'ally', range: 3, includeSelf: true } });

    beforeEach(() => {
      store.dispatch(new PlanningPhaseStarted(1, 0, [
        row('bruiser', 'Bruiser', 'player', false, 4, 5, [twinShot, cleave, mend]),
        row('scout', 'Scout', 'player'),
        row('g1', 'Goblin 1', 'monster'),
        row('g2', 'Goblin 2', 'monster'),
      ]));
      store.dispatch(new MapInitialized('enc', 20, 20,
        { bruiser: { x: 5, y: 5 }, scout: { x: 4, y: 5 }, g1: { x: 5, y: 6 }, g2: { x: 9, y: 9 } }));
      hub.planAction.calls.reset();
    });

    const sent = () => hub.planAction.calls.mostRecent().args[1].actions;

    it('collects distinct targets for a multi-target ability and queues it once the count is reached', () => {
      grid.toggleAbility('twin_shot');
      expect(grid.armedConfirmLabel).toBe('Done (0/2)');
      expect(grid.canConfirmArmed).toBeFalse();

      grid.onCellClick({ x: 9, y: 9 });
      expect(hub.planAction).not.toHaveBeenCalled();
      expect(grid.armedConfirmLabel).toBe('Done (1/2)');
      const g2 = store.selectSnapshot(EncounterState.combatants).find(c => c.id === 'g2')!;
      expect(grid.pickNumber(g2)).toBe(1);

      grid.onCellClick({ x: 4, y: 5 }); // an ally: not a legal pick, stays armed
      expect(grid.armedAbilityId).toBe('twin_shot');

      grid.onCellClick({ x: 5, y: 6 });
      expect(sent()).toEqual([jasmine.objectContaining({ type: 'ability', abilityId: 'twin_shot', targetCombatantIds: ['g2', 'g1'], targetCombatantId: null })]);
      expect(grid.armedAbilityId).toBeNull();
      expect(grid.plannedActionSummary).toBe('Twin Shot on Goblin 2, Goblin 1');
    });

    it('queues fewer targets with Done (or Enter), and a second click drops a pick', () => {
      grid.toggleAbility('twin_shot');
      grid.onCellClick({ x: 9, y: 9 });
      grid.onCellClick({ x: 9, y: 9 }); // dropped again
      expect(grid.pickedTargetIds).toEqual([]);
      grid.onCellClick({ x: 5, y: 6 });
      grid.onEnter();
      expect(sent()).toEqual([jasmine.objectContaining({ abilityId: 'twin_shot', targetCombatantIds: ['g1'] })]);
    });

    it('queues an auto ability with no targets on a grid click, showing its area while armed', () => {
      grid.toggleAbility('cleave');
      expect(grid.armedConfirmLabel).toBe('Use Cleave');
      expect(grid.isInAbilityRange({ x: 6, y: 6 })).toBeTrue();
      expect(grid.isInAbilityRange({ x: 7, y: 7 })).toBeFalse();

      grid.onCellClick({ x: 15, y: 15 });
      expect(sent()).toEqual([jasmine.objectContaining({ type: 'ability', abilityId: 'cleave', targetCombatantId: null, targetCombatantIds: null })]);
      expect(grid.armedAbilityId).toBeNull();
    });

    it('targets an ally (or yourself) with an ally ability instead of switching characters', () => {
      grid.toggleAbility('mend');
      grid.onCellClick({ x: 4, y: 5 }); // the Scout, one of mine
      expect(sent()).toEqual([jasmine.objectContaining({ abilityId: 'mend', targetCombatantId: 'scout' })]);
      expect(grid.selected?.id).toBe('bruiser');

      store.dispatch(new SetMyPlannedAction('bruiser', []));
      grid.toggleAbility('mend');
      grid.onCellClick({ x: 5, y: 5 }); // yourself
      expect(sent()).toEqual([jasmine.objectContaining({ abilityId: 'mend', targetCombatantId: 'bruiser' })]);
    });
  });
  describe('movement abilities (3B.3)', () => {
    const dash: AbilityDto = makeAbility({ id: 'dash', name: 'Dash', apCost: 1, cooldown: 2, tags: ['movement'],
      targeting: { kind: 'self', filter: 'ally', range: 0 }, move: { to: 'cell', maxCells: 3, usesMovementBudget: false } });
    const charge: AbilityDto = makeAbility({ id: 'charge', name: 'Charge', apCost: 3, cooldown: 2, tags: ['melee', 'movement'],
      targeting: { range: 6 }, move: { to: 'target', maxCells: 6, usesMovementBudget: true } });

    beforeEach(() => {
      store.dispatch(new PlanningPhaseStarted(1, 0, [
        row('scout', 'Scout', 'player', false, 4, 5, [dash, charge]),
        row('goblin', 'Goblin', 'monster'),
      ]));
      store.dispatch(new MapInitialized('enc', 20, 20, { scout: { x: 0, y: 5 }, goblin: { x: 6, y: 5 } }));
      hub.planAction.calls.reset();
    });

    const sent = () => hub.planAction.calls.mostRecent().args[1].actions;

    it('highlights Dash cells from where the queued moves end, beyond the movement budget, and queues a click on one', () => {
      grid.onCellClick({ x: 4, y: 5 }); // the whole 4-cell budget
      expect(grid.moveCellsLeft).toBe(0);
      grid.toggleAbility('dash');

      expect(grid.isInRange({ x: 5, y: 5 })).toBeFalse();
      // Dash goes round the goblin at (6, 5) (3M.2: paths avoid standing enemies), so (7, 4) is 3 cells, (7, 5) more.
      expect(grid.isAbilityMoveTarget({ x: 7, y: 4 })).toBeTrue();
      expect(grid.isAbilityMoveTarget({ x: 7, y: 5 })).toBeFalse();
      expect(grid.isAbilityMoveTarget({ x: 8, y: 4 })).toBeFalse();
      expect(grid.isInAbilityRange({ x: 5, y: 5 })).toBeFalse();
      expect(grid.armedConfirmLabel).toBeNull();

      grid.onCellClick({ x: 7, y: 4 });
      expect(sent()).toEqual([
        jasmine.objectContaining({ type: 'move' }),
        jasmine.objectContaining({ type: 'ability', abilityId: 'dash', targetCell: { x: 7, y: 4 } }),
      ]);
      expect(grid.armedAbilityId).toBeNull();
      expect(grid.plannedActionSummary).toBe('1. Move to (4, 5) → 2. Dash to (7, 4)');
      // Later moves start where the Dash ends; the budget is still spent.
      expect(grid.moveCellsLeft).toBe(0);
    });

    it('cancels Dash on a click outside its reach', () => {
      grid.toggleAbility('dash');
      grid.onCellClick({ x: 9, y: 9 });
      expect(hub.planAction).not.toHaveBeenCalled();
      expect(grid.armedAbilityId).toBeNull();
    });

    it('previews the Charge path to a hovered target and counts its cells toward the budget', () => {
      grid.toggleAbility('charge');
      const goblin = grid.tokens.find(t => t.combatant.id === 'goblin')!;
      grid.onTokenHover(goblin);
      // From (0,5) toward (6,5): 5 cells to get next to it, capped at the 4-cell movement budget.
      expect([1, 2, 3, 4].every(x => grid.isChargePath({ x, y: 5 }))).toBeTrue();
      expect(grid.isChargePath({ x: 5, y: 5 })).toBeFalse();

      grid.onCellClick({ x: 6, y: 5 });
      expect(sent()).toEqual([jasmine.objectContaining({ type: 'ability', abilityId: 'charge', targetCombatantId: 'goblin' })]);
      expect(grid.moveCellsLeft).toBe(0);
    });
  });

  describe('opportunity attacks and Disengage (3B.6)', () => {
    beforeEach(() => {
      store.dispatch(new PlanningPhaseStarted(1, 0, [
        row('bruiser', 'Bruiser', 'player', false, 4, 4),
        row('goblin', 'Goblin', 'monster'),
        makePlanningCombatant({ id: 'dummy', characterName: 'Dummy', combatantType: 'monster', opportunityAttacks: false }),
      ]));
      store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 5, y: 5 }, goblin: { x: 6, y: 5 }, dummy: { x: 5, y: 9 } }));
    });

    it("hatches move cells whose path leaves an enemy's reach, naming who would strike", () => {
      expect(grid.isThreatened({ x: 3, y: 5 })).toBeTrue();     // steps away from the Goblin
      expect(grid.threatTitle({ x: 3, y: 5 })).toContain('Provokes an opportunity attack from Goblin');
      expect(grid.isThreatened({ x: 5, y: 6 })).toBeFalse();    // still next to the Goblin
      expect(grid.isThreatened({ x: 6, y: 6 })).toBeFalse();
      expect(grid.isThreatened({ x: 4, y: 8 })).toBeTrue();     // only the Goblin: the dummy makes no opportunity attacks
      expect(grid.threatTitle({ x: 4, y: 8 })).not.toContain('Dummy');
      expect(grid.isThreatened({ x: 15, y: 15 })).toBeFalse();  // not a move cell at all
    });

    it('queues the next move as a 2-AP Disengage while the toggle is on, which clears the threat preview', () => {
      grid.toggleDisengage();
      expect(grid.disengageArmed).toBeTrue();
      expect(grid.isThreatened({ x: 3, y: 5 })).toBeFalse();
      grid.onCellClick({ x: 3, y: 5 });

      expect(grid.selectedPlan).toEqual([jasmine.objectContaining({ type: 'disengage', targetCell: { x: 3, y: 5 } })]);
      expect(grid.apUsed).toBe(2);
      expect(grid.disengageArmed).toBeFalse();                   // one move only
      expect(grid.plannedActionSummary).toBe('Disengage to (3, 5)');
      grid.onCellClick({ x: 3, y: 4 });                          // the next move is a plain one again
      expect(grid.selectedPlan[1].type).toBe('move');
    });

    it("doesn't offer Disengage without 2 AP to spare", () => {
      grid.onCellClick({ x: 6, y: 5 });                          // melee the Goblin: 2 AP
      grid.planDefend();                                         // 3 AP
      expect(grid.canAffordDisengage).toBeFalse();
      grid.toggleDisengage();
      expect(grid.disengageArmed).toBeFalse();
    });
  });

  describe('prepared reactions (3B.6 PR 2)', () => {
    const brace = makePreparedAbility();
    beforeEach(() => {
      store.dispatch(new PlanningPhaseStarted(1, 0, [
        row('bruiser', 'Bruiser', 'player', false, 4, 4, [powerStrike, brace]),
        row('goblin', 'Goblin', 'monster'),
      ]));
      store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 5, y: 5 }, goblin: { x: 9, y: 5 } }));
    });

    it('queues a prepared reaction on its button, with no target, and then refuses anything after it', () => {
      grid.onCellClick({ x: 6, y: 5 });                          // a move: 1 AP
      grid.toggleAbility('brace');
      expect(grid.armedAbilityId).toBeNull();
      expect(grid.selectedPlan).toEqual([
        jasmine.objectContaining({ type: 'move' }),
        jasmine.objectContaining({ type: 'ability', abilityId: 'brace', targetCombatantId: null }),
      ]);
      expect(grid.selectedWatching).toBe(brace);
      fixture.detectChanges();
      expect(fixture.nativeElement.querySelector('[data-testid="watching-hint"]').textContent)
        .toContain('👁 Watching (Brace): nothing can follow a prepared reaction');

      expect(grid.isInRange({ x: 6, y: 6 })).toBeFalse();       // no move highlight any more
      grid.onCellClick({ x: 6, y: 6 });
      grid.onCellClick({ x: 9, y: 5 });
      grid.planDefend();
      expect(grid.canAffordDefend).toBeFalse();
      expect(grid.canAffordDisengage).toBeFalse();
      expect(grid.selectedPlan.length).toBe(2);

      grid.undoLast();                                            // undo removes it, and planning goes on
      expect(grid.selectedWatching).toBeUndefined();
      expect(grid.isInRange({ x: 6, y: 6 })).toBeTrue();
    });
  });

  describe('information sharing (3C PR 3)', () => {
    const start = (apCosts: Record<string, number>, intel: IntelDto[] = []) => {
      store.dispatch(new PlanningPhaseStarted(2, 0, [row('bruiser', 'Bruiser', 'player')], apCosts, intel));
      store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 0, y: 0 } }, { fogOfWar: true }));
    };
    const costs = { move: 1, melee_attack: 2, ranged_attack: 2, defend: 1, stabilize: 2, disengage: 2 };

    it('offers Call Out only when the server lists it, and queues it for 1 AP', () => {
      start(costs);
      expect(grid.callOutAllowed).toBeFalse();
      grid.planCallOut();
      expect(hub.planAction).not.toHaveBeenCalled();

      start({ ...costs, call_out: 1 });
      expect(grid.callOutAllowed).toBeTrue();
      grid.planCallOut();
      expect(hub.planAction).toHaveBeenCalledWith('QB1234', { actions: [jasmine.objectContaining({ type: 'call_out' })] }, 'bruiser');
      expect(grid.apUsed).toBe(1);
      expect(grid.plannedActionSummary).toBe('Call Out');
    });

    it('offers Escape only where the queued moves end on the edge, and nothing follows it (SPRINT_H2_2 E8)', () => {
      start({ ...costs, escape: 1 }); // the Bruiser starts at (0, 0), a corner
      expect(grid.escapeBlocked).toBeNull();
      grid.onCellClick({ x: 2, y: 2 } as never);
      expect(grid.escapeBlocked).toContain("map's edge");
      grid.planEscape();
      expect(grid.hasEscapePlanned).toBeFalse();
      grid.undoLast();
      grid.planEscape();
      expect(hub.planAction).toHaveBeenCalledWith('QB1234', { actions: [jasmine.objectContaining({ type: 'escape' })] }, 'bruiser');
      expect(grid.plannedActionSummary).toBe('Escape');
      grid.planDefend();
      expect(grid.selectedPlan.map((a: { type: string }) => a.type)).toEqual(['escape']);
    });

    it('draws intel as ghosts, and a click on a targetable one queues a ranged attack with a warning', () => {
      start(costs, [makeIntel({ combatantId: 'g', name: 'Goblin', cell: { x: 10, y: 0 } }),
        makeIntel({ combatantId: 'h', name: 'Hob', source: 'seen', reporterName: null, round: 0, targetable: false })]);
      expect(grid.intelGhosts.length).toBe(2);
      expect(grid.intelTitle(grid.intelGhosts[0])).toContain('reported by Kestrel, round 1');
      expect(grid.intelTitle(grid.intelGhosts[1])).toContain('Too old to target');

      grid.onIntelClick(grid.intelGhosts[1]);
      expect(hub.planAction).not.toHaveBeenCalled();
      grid.onIntelClick(grid.intelGhosts[0]);
      expect(hub.planAction).toHaveBeenCalledWith('QB1234',
        { actions: [jasmine.objectContaining({ type: 'ranged_attack', targetCombatantId: 'g' })] }, 'bruiser');
      expect(grid.plannedActionSummary).toBe('Ranged Attack on Goblin');
      expect(grid.intelWarning).toBe('Goblin was reported at (10, 0): it may have moved');
    });

    it('an armed basic attack decides how a ghost is attacked', () => {
      start(costs, [makeIntel({ cell: { x: 1, y: 1 } })]);
      grid.toggleAbility('ranged_attack');
      grid.onIntelClick(grid.intelGhosts[0]);
      expect(hub.planAction).toHaveBeenCalledWith('QB1234',
        { actions: [jasmine.objectContaining({ type: 'ranged_attack', targetCombatantId: 'g' })] }, 'bruiser');
      expect(grid.armedAbilityId).toBeNull();
    });

    it('a ghost next to where the queued moves end is attacked in melee', () => {
      start(costs, [makeIntel({ cell: { x: 1, y: 1 } })]);
      grid.onIntelClick(grid.intelGhosts[0]);
      expect(hub.planAction).toHaveBeenCalledWith('QB1234',
        { actions: [jasmine.objectContaining({ type: 'melee_attack', targetCombatantId: 'g' })] }, 'bruiser');
    });
  });

  describe('stamina rules (SPRINT_STAMINA_PROTOTYPE P5)', () => {
    const { defend, ...costs } = { move: 1, melee_attack: 2, ranged_attack: 2, defend: 1 };
    const text = (id: string) => fixture.nativeElement.querySelector(`[data-testid=${id}]`)?.textContent.trim();
    const swing = { type: 'melee_attack', targetCell: null, targetCombatantId: 'goblin', abilityId: null, targetCombatantIds: null };

    beforeEach(() => {
      hub.lockIn.calls.reset();
      store.dispatch(new PlanningPhaseStarted(1, 0, [
        { ...row('bruiser', 'Bruiser', 'player'), stamina: makeStamina({ current: 5 }) },
        { ...row('goblin', 'Goblin', 'monster'), stamina: makeStamina({ current: -1, max: 8 }) },
      ], costs, [], STAMINA_RULES));
      store.dispatch(new MapInitialized('enc', 20, 20, { bruiser: { x: 1, y: 1 }, goblin: { x: 2, y: 1 } }));
      fixture.detectChanges();
    });

    it('forecasts the queue, and warns when it leaves you Winded', () => {
      expect(text('stamina-forecast')).toContain('Stamina 5, then +7 at the end of the round'); // capped at 12
      store.dispatch(new SetMyPlannedAction('bruiser', [swing]));
      fixture.detectChanges();
      expect(text('stamina-forecast')).toContain('Stamina 5 → 2, then +6 at the end of the round');
      expect(text('stamina-warning')).toBeUndefined();
      store.dispatch(new SetMyPlannedAction('bruiser', [swing, swing]));
      fixture.detectChanges();
      expect(text('stamina-forecast')).toContain('Stamina 5 → -1, then +2 at the end of the round');
      expect(text('stamina-warning')).toContain("You'll be Winded: no defence, +4 damage taken");
    });

    it('offers Rest instead of Defend: locking in with nothing planned', () => {
      const labels = [...fixture.nativeElement.querySelectorAll('.action-bar button')].map((b: any) => b.textContent.trim());
      expect(labels.some(l => l.includes('Defend'))).toBeFalse();
      const button = fixture.nativeElement.querySelector('.lock-in-btn');
      expect(button.textContent.trim()).toBe('Rest');
      button.click();
      expect(hub.lockIn).toHaveBeenCalled();
    });

    it('draws a bar under each token, marked when Winded', () => {
      expect(fixture.nativeElement.querySelectorAll('[data-testid=hp-bar]').length).toBe(2);
      const bars = fixture.nativeElement.querySelectorAll('[data-testid=stamina-bar]');
      expect(bars.length).toBe(2);
      expect([...bars].map((b: any) => b.classList.contains('winded'))).toEqual([false, true]);
    });
  });
});
