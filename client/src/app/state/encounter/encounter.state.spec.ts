import { TestBed } from '@angular/core/testing';
import { provideStore, Store } from '@ngxs/store';
import { EncounterState } from './encounter.state';
import {
  AllLockedIn,
  ClearEncounter,
  CombatantDefeated,
  EncounterEnded,
  EncounterStarted,
  PlayerLockedIn,
  PlanningPhaseStarted,
  ResolutionCompleted,
  SetMyPlannedAction,
  ClearMyPlannedAction,
  SelectMyCombatant,
  GmSetEnemyPlan,
  RestoreEncounter,
} from './encounter.actions';
import { ResolutionPayload } from '../../contracts/hub-contracts.generated';
import { entry } from './plan-queue';
import { CombatantDto, PlanningCombatantDto } from '../../contracts/hub-contracts.generated';
import { makeActiveCondition, makeAttack, makeCharacterResult, makeCombatantDto as makeDto, makeIntel, makePayload, makePlanningCombatant, makeRejoinResult, makeRoll, STAMINA_RULES, makeSnapshot, makeTick } from '../../testing/builders';

// Frodo (a 20-HP Bruiser) unless a test says otherwise.
const makeCombatantDto = (overrides: Partial<CombatantDto> = {}): CombatantDto => makeDto({
  id: 'c1', userId: 'u1', characterId: 'ch1', characterName: 'Frodo', currentHp: 20, maxHp: 20,
  profileId: 'bruiser', profileName: 'Bruiser', movementRange: 4, ...overrides,
});

const makePlanningCombatantDto = (overrides: Partial<PlanningCombatantDto> = {}): PlanningCombatantDto => makePlanningCombatant({
  id: 'c1', userId: 'user-1', characterName: 'Frodo', currentHp: 20, maxHp: 20,
  profileId: 'bruiser', profileName: 'Bruiser', movementRange: 4, ...overrides,
});

describe('EncounterState', () => {
  let store: Store;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideStore([EncounterState])],
    });
    store = TestBed.inject(Store);
  });

  describe('EncounterStarted', () => {
    it('sets encounterId and active', () => {
      store.dispatch(new EncounterStarted('enc-1', [makeCombatantDto()]));

      const state = store.snapshot().encounter;
      expect(state.encounterId).toBe('enc-1');
      expect(state.active).toBeTrue();
    });

    it('maps CombatantDto to Combatant with isDefeated: false', () => {
      store.dispatch(new EncounterStarted('enc-1', [makeCombatantDto({ id: 'c1' })]));

      const combatants = store.selectSnapshot(EncounterState.combatants);
      expect(combatants[0].isDefeated).toBeFalse();
    });
  });

  describe('combat profile', () => {
    it('keeps the intel from each planning phase and whether Call Out is allowed (3C PR 3)', () => {
      store.dispatch(new PlanningPhaseStarted(2, 0, [], { move: 1, call_out: 1 }, [makeIntel()]));
      expect(store.selectSnapshot(EncounterState.intel).map(i => i.combatantId)).toEqual(['g']);
      expect(store.selectSnapshot(EncounterState.callOutAllowed)).toBeTrue();
      store.dispatch(new PlanningPhaseStarted(3, 0, []));
      expect(store.selectSnapshot(EncounterState.intel)).toEqual([]);
      expect(store.selectSnapshot(EncounterState.callOutAllowed)).toBeFalse();
    });

    it('keeps profile name and movement range from every combatant payload', () => {
      store.dispatch(new EncounterStarted('enc-1', [makeCombatantDto({ id: 'c1' })]));
      expect(store.snapshot().encounter.combatants[0]).toEqual(jasmine.objectContaining({ profileName: 'Bruiser', movementRange: 4 }));

      store.dispatch(new PlanningPhaseStarted(2, 0, [makePlanningCombatantDto({ id: 'c1', profileName: 'Scout', movementRange: 8 })]));
      expect(store.snapshot().encounter.combatants[0]).toEqual(jasmine.objectContaining({ profileName: 'Scout', movementRange: 8 }));
    });
  });

  describe('action points (3B.2)', () => {
    it('keeps conditions from every combatant payload, and from the end-of-round rows (3B.4)', () => {
      const marked = makeActiveCondition({ roundsLeft: 1 });
      store.dispatch(new EncounterStarted('enc-1', [makeCombatantDto({ id: 'c1' })]));
      expect(store.selectSnapshot(EncounterState.combatants)[0].conditions).toEqual([]);

      store.dispatch(new PlanningPhaseStarted(2, 0, [makePlanningCombatantDto({ id: 'c1', conditions: [marked] })]));
      expect(store.selectSnapshot(EncounterState.combatants)[0].conditions).toEqual([marked]);

      const after = makeActiveCondition({ roundsLeft: 0 });
      store.dispatch(new ResolutionCompleted(makePayload({ updatedCombatants: [makePlanningCombatantDto({ id: 'c1', conditions: [after] })] })));
      expect(store.selectSnapshot(EncounterState.combatants)[0].conditions).toEqual([after]);
    });

    it('keeps maxAp from every combatant payload', () => {
      store.dispatch(new EncounterStarted('enc-1', [makeCombatantDto({ id: 'c1', maxAp: 5 })]));
      expect(store.snapshot().encounter.combatants[0].maxAp).toBe(5);

      store.dispatch(new PlanningPhaseStarted(2, 0, [makePlanningCombatantDto({ id: 'c1', maxAp: 3 })]));
      expect(store.snapshot().encounter.combatants[0].maxAp).toBe(3);
    });

    it('stores the AP costs from PlanningPhaseStarted, defaulting when none are sent', () => {
      store.dispatch(new PlanningPhaseStarted(1, 0, [], { move: 2, melee_attack: 3, ranged_attack: 3, defend: 1 }));
      expect(store.selectSnapshot(EncounterState.apCosts)['move']).toBe(2);

      store.dispatch(new PlanningPhaseStarted(2, 0, []));
      expect(store.selectSnapshot(EncounterState.apCosts)['melee_attack']).toBe(2);
    });

    it('stores GM enemy plans as queues', () => {
      const queue = [
        entry('move', { targetCell: { x: 1, y: 1 } }),
        entry('melee_attack', { targetCombatantId: 'c1' }),
      ];
      store.dispatch(new GmSetEnemyPlan('m1', queue));
      expect(store.selectSnapshot(EncounterState.enemyPlannedActions)['m1']).toEqual(queue);
    });
  });

  describe('AI flag', () => {
    it('is kept from EncounterStarted and PlanningPhaseStarted', () => {
      store.dispatch(new EncounterStarted('enc-1', [makeCombatantDto({ id: 'm1', combatantType: 'monster', isAiControlled: true })]));
      expect(store.snapshot().encounter.combatants[0].isAiControlled).toBeTrue();

      store.dispatch(new PlanningPhaseStarted(2, 30, [
        makePlanningCombatantDto({ id: 'm1', combatantType: 'monster', isAiControlled: true }),
        makePlanningCombatantDto({ id: 'c1' }),
      ]));
      const [monster, player] = store.snapshot().encounter.combatants;
      expect(monster.isAiControlled).toBeTrue();
      expect(player.isAiControlled).toBeFalse();
    });
  });

  describe('class traits (H2.1)', () => {
    it('are kept from EncounterStarted and PlanningPhaseStarted', () => {
      const keen = { id: 'keen_eyes', name: 'Keen Eyes', description: '+2 vision, +1 perception.' };
      store.dispatch(new EncounterStarted('enc-1', [makeCombatantDto({ id: 'c1', traits: [keen] })]));
      expect(store.snapshot().encounter.combatants[0].traits).toEqual([keen]);

      store.dispatch(new PlanningPhaseStarted(2, 30, [makePlanningCombatantDto({ id: 'c1', traits: null })]));
      expect(store.snapshot().encounter.combatants[0].traits).toEqual([]);
    });

    it('keep a trait hook\'s own AP costs and Channeling power bonus from PlanningPhaseStarted (PR 2b)', () => {
      store.dispatch(new PlanningPhaseStarted(2, 30, [
        makePlanningCombatantDto({ id: 'medic', apCosts: { stabilize: 1 } }),
        makePlanningCombatantDto({ id: 'arcanist', channelingPowerBonus: 1 }),
      ]));
      const [medic, arcanist] = store.snapshot().encounter.combatants;
      expect(medic.apCosts).toEqual({ stabilize: 1 });
      expect(arcanist.apCosts).toEqual({});
      expect(arcanist.channelingPowerBonus).toBe(1);
    });
  });

  describe('PlanningPhaseStarted', () => {
    it('sets roundPhase to planning and roundNumber', () => {
      store.dispatch(new PlanningPhaseStarted(2, 30, [makePlanningCombatantDto()]));

      const state = store.snapshot().encounter;
      expect(state.roundPhase).toBe('planning');
      expect(state.roundNumber).toBe(2);
    });

    it('sets planningTimerExpiresAt approximately 30 seconds from now', () => {
      const before = Date.now();
      store.dispatch(new PlanningPhaseStarted(1, 30, []));
      const after = Date.now();

      const expiresAt = new Date(store.snapshot().encounter.planningTimerExpiresAt).getTime();
      expect(expiresAt).toBeGreaterThanOrEqual(before + 29000);
      expect(expiresAt).toBeLessThanOrEqual(after + 31000);
    });

    it('clears myPlannedActions and lockedInCombatantNames', () => {
      store.dispatch(new SetMyPlannedAction('c1', [entry('defend')]));
      store.dispatch(new PlayerLockedIn('Frodo'));
      store.dispatch(new PlanningPhaseStarted(2, 30, []));

      const state = store.snapshot().encounter;
      expect(state.myPlannedActions).toEqual({});
      expect(state.lockedInCombatantNames).toEqual([]);
    });

    it('has no timer when the duration is 0 (Quick Battle)', () => {
      store.dispatch(new PlanningPhaseStarted(1, 0, []));
      expect(store.snapshot().encounter.planningTimerExpiresAt).toBeNull();
    });

    it('keeps which character is selected across rounds', () => {
      store.dispatch(new SelectMyCombatant('c2'));
      store.dispatch(new PlanningPhaseStarted(2, 0, []));
      expect(store.snapshot().encounter.selectedCombatantId).toBe('c2');
    });
  });

  describe('PlayerLockedIn', () => {
    it('appends character name to lockedInCombatantNames', () => {
      store.dispatch(new PlayerLockedIn('Frodo'));
      store.dispatch(new PlayerLockedIn('Sam'));

      expect(store.snapshot().encounter.lockedInCombatantNames).toEqual(['Frodo', 'Sam']);
    });
  });

  describe('AllLockedIn', () => {
    it('sets roundPhase to resolving', () => {
      store.dispatch(new PlanningPhaseStarted(1, 30, []));
      store.dispatch(new AllLockedIn());

      expect(store.snapshot().encounter.roundPhase).toBe('resolving');
    });
  });

  describe('SetMyPlannedAction', () => {
    it('stores planned actions per character', () => {
      const move = entry('move', { targetCell: { x: 3, y: 4 } });
      const defend = entry('defend');
      store.dispatch(new SetMyPlannedAction('c1', [move]));
      store.dispatch(new SetMyPlannedAction('c2', [defend]));

      expect(store.snapshot().encounter.myPlannedActions).toEqual({ c1: [move], c2: [defend] });
    });
  });

  describe('ClearMyPlannedAction', () => {
    it("clears only that character's plan", () => {
      const defend = entry('defend');
      store.dispatch(new SetMyPlannedAction('c1', [defend]));
      store.dispatch(new SetMyPlannedAction('c2', [defend]));
      store.dispatch(new ClearMyPlannedAction('c1'));

      expect(store.snapshot().encounter.myPlannedActions).toEqual({ c2: [defend] });
    });
  });

  describe('CombatantDefeated', () => {
    it('sets isDefeated: true on the correct combatant', () => {
      store.dispatch(new EncounterStarted('enc-1', [
        makeCombatantDto({ id: 'defeated' }),
        makeCombatantDto({ id: 'alive' }),
      ]));
      store.dispatch(new CombatantDefeated('defeated'));

      const combatants = store.selectSnapshot(EncounterState.combatants);
      expect(combatants.find(c => c.id === 'defeated')!.isDefeated).toBeTrue();
      expect(combatants.find(c => c.id === 'alive')!.isDefeated).toBeFalse();
    });
  });

  describe('ResolutionCompleted', () => {
    it("drops enemies a player's fogged copy no longer lists, and adds ones it sees for the first time (3C PR 2)", () => {
      store.dispatch(new PlanningPhaseStarted(1, 30, [
        makePlanningCombatantDto({ id: 'c1' }), makePlanningCombatantDto({ id: 'gone', combatantType: 'monster' })]));
      store.dispatch(new ResolutionCompleted(makePayload({
        fogged: true,
        ticks: [makeTick({ attacks: [makeAttack({ attackerId: null, attackerName: null, targetId: 'c1', targetNewHp: 4 })] })],
        updatedCombatants: [makePlanningCombatantDto({ id: 'c1', currentHp: 4 }),
          makePlanningCombatantDto({ id: 'new', characterName: 'Archer', combatantType: 'monster' })],
      })));
      const ids = store.snapshot().encounter.combatants.map((c: { id: string }) => c.id);
      expect(ids).toEqual(['c1', 'new']);
    });

    // Sam hits Frodo for 5 in the only tick.
    const makeResolutionPayload = (overrides: Partial<ResolutionPayload> = {}): ResolutionPayload => makePayload({
      ticks: [makeTick({
        attacks: [makeAttack({
          attackerId: 'c2', attackerName: 'Sam', targetId: 'c1', targetName: 'Frodo', hit: true, damage: 5, targetNewHp: 15,
          feedText: 'Sam strikes Frodo for 5 damage', roll: makeRoll({ d20: 15, accuracy: 0, targetDodge: 10 }),
        })],
      })],
      ...overrides,
    });

    it('sets roundPhase to resolving', () => {
      store.dispatch(new PlanningPhaseStarted(1, 30, [makePlanningCombatantDto({ id: 'c1' })]));
      store.dispatch(new ResolutionCompleted(makeResolutionPayload()));

      expect(store.snapshot().encounter.roundPhase).toBe('resolving');
    });

    it('stores resolutionTicks', () => {
      store.dispatch(new PlanningPhaseStarted(1, 30, [makePlanningCombatantDto({ id: 'c1' })]));
      store.dispatch(new ResolutionCompleted(makeResolutionPayload()));

      expect(store.snapshot().encounter.resolutionTicks.length).toBe(1);
    });

    it('updates combatant HP from attack results', () => {
      store.dispatch(new EncounterStarted('enc-1', [makeCombatantDto({ id: 'c1', currentHp: 20 })]));
      store.dispatch(new ResolutionCompleted(makeResolutionPayload()));

      const combatants = store.selectSnapshot(EncounterState.combatants);
      expect(combatants.find(c => c.id === 'c1')!.currentHp).toBe(15);
    });

    it('marks combatant as defeated when in defeatedCombatantIds', () => {
      store.dispatch(new EncounterStarted('enc-1', [
        makeCombatantDto({ id: 'c1' }),
        makeCombatantDto({ id: 'c2' }),
      ]));
      store.dispatch(new ResolutionCompleted(makeResolutionPayload({ defeatedCombatantIds: ['c1'] })));

      const combatants = store.selectSnapshot(EncounterState.combatants);
      expect(combatants.find(c => c.id === 'c1')!.isDefeated).toBeTrue();
      expect(combatants.find(c => c.id === 'c2')!.isDefeated).toBeFalse();
    });

    it('PlanningPhaseStarted after resolution clears ticks and returns to planning', () => {
      store.dispatch(new PlanningPhaseStarted(1, 30, []));
      store.dispatch(new ResolutionCompleted(makeResolutionPayload()));
      store.dispatch(new PlanningPhaseStarted(2, 30, []));

      const state = store.snapshot().encounter;
      expect(state.roundPhase).toBe('planning');
      expect(state.resolutionTicks).toEqual([]);
    });
  });

  describe('EncounterEnded', () => {
    it('records the outcome and leaves the planning phase', () => {
      store.dispatch(new EncounterStarted('enc-1', [makeCombatantDto()]));
      store.dispatch(new PlanningPhaseStarted(3, 30, [makePlanningCombatantDto()]));
      store.dispatch(new EncounterEnded('party', 3));

      const state = store.snapshot().encounter;
      expect(state.roundPhase).toBe('ended');
      expect(state.outcome).toEqual({ winningSide: 'party', finalRoundNumber: 3, results: [] });
      expect(state.planningTimerExpiresAt).toBeNull();
      expect(state.active).toBeTrue();
      expect(store.selectSnapshot(EncounterState.isPlanning)).toBeFalse();
    });

    it('keeps the characters\' results (SPRINT_H2_1 R3)', () => {
      const bram = makeCharacterResult({ name: 'Bram', hpAfter: 1, maxHp: 19, injuriesGained: 1, maxHpLost: 2 });
      store.dispatch(new EncounterEnded('party', 3, [bram]));
      expect(store.selectSnapshot(EncounterState.outcome)!.results).toEqual([bram]);
    });

    it('is cleared by ClearEncounter', () => {
      store.dispatch(new EncounterEnded('enemy', 2));
      store.dispatch(new ClearEncounter());
      expect(store.selectSnapshot(EncounterState.outcome)).toBeNull();
    });
  });

  describe('ClearEncounter', () => {
    it('resets state to defaults', () => {
      store.dispatch(new EncounterStarted('enc-1', [makeCombatantDto()]));
      store.dispatch(new ClearEncounter());

      const state = store.snapshot().encounter;
      expect(state.encounterId).toBeNull();
      expect(state.combatants).toEqual([]);
      expect(state.active).toBeFalse();
      expect(state.roundPhase).toBeNull();
    });
  });

  describe('selectors', () => {
    it('isPlanning returns true when roundPhase is planning', () => {
      store.dispatch(new PlanningPhaseStarted(1, 30, []));
      expect(store.selectSnapshot(EncounterState.isPlanning)).toBeTrue();
    });

    it('isResolving returns true when roundPhase is resolving', () => {
      store.dispatch(new PlanningPhaseStarted(1, 30, []));
      store.dispatch(new AllLockedIn());
      expect(store.selectSnapshot(EncounterState.isResolving)).toBeTrue();
    });
  });

  describe('RestoreEncounter (SPRINT_H2_1 R5–R7)', () => {
    it('puts the battle back at planning: rows, round, AP costs, intel, timer, lock-ins and the caller\'s queues', () => {
      const move = entry('move', { targetCell: { x: 2, y: 2 } });
      const swing = entry('melee_attack', { targetCombatantId: 'hero' });
      const intel = makeIntel({ combatantId: 'far' });
      store.dispatch(new RestoreEncounter(makeRejoinResult({
        isGm: true,
        encounter: makeSnapshot({
          planning: {
            roundNumber: 4, planningTimerDurationSeconds: 120, apCosts: { move: 1, call_out: 1 }, intel: [intel], staminaRules: STAMINA_RULES,
            combatants: [
              makePlanningCombatant({ id: 'hero', currentHp: 6 }),
              makePlanningCombatant({ id: 'orc', combatantType: 'monster' }),
            ],
          },
          planningTimerExpiresAt: '2026-12-23T10:00:00.0000000+00:00',
          myPlans: { hero: { actions: [move] }, orc: { actions: [swing] } },
          lockedInNames: ['hero'],
        }),
      })));

      const state = store.snapshot().encounter;
      expect(state).toEqual(jasmine.objectContaining({
        encounterId: 'enc-1', active: true, roundPhase: 'planning', roundNumber: 4, staminaRules: STAMINA_RULES,
        myPlannedActions: { hero: [move] }, enemyPlannedActions: { orc: [swing] }, lockedInCombatantNames: ['hero'],
        planningTimerExpiresAt: '2026-12-23T10:00:00.0000000+00:00', apCosts: { move: 1, call_out: 1 }, intel: [intel],
        outcome: null, resolutionTicks: [],
      }));
      expect(state.combatants.map((c: { id: string; currentHp: number; characterId: string }) => [c.id, c.currentHp, c.characterId]))
        .toEqual([['hero', 6, 'ch1'], ['orc', 10, '']]);
      expect(store.selectSnapshot(EncounterState.callOutAllowed)).toBeTrue();
    });

    it('between rounds, waits for the next planning phase', () => {
      store.dispatch(new RestoreEncounter(makeRejoinResult({ encounter: makeSnapshot({ roundPhase: 'between_rounds' }) })));
      expect(store.selectSnapshot(EncounterState.isResolving)).toBeTrue();
    });

    it('with no battle on, clears the encounter', () => {
      store.dispatch(new EncounterStarted('old', [makeCombatantDto()]));
      store.dispatch(new RestoreEncounter(makeRejoinResult({ encounter: null })));
      expect(store.selectSnapshot(EncounterState.active)).toBeFalse();
    });
  });
});
