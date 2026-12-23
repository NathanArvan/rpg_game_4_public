import { TestBed } from '@angular/core/testing';
import { provideStore, Store } from '@ngxs/store';
import { MapState } from './map.state';
import { ApplyResolutionPositions, MapInitialized } from './map.actions';
import { PlanningPhaseStarted, RestoreEncounter } from '../encounter/encounter.actions';
import { makeMapDto, makePlanningCombatant, makeRejoinResult, makeSnapshot } from '../../testing/builders';

describe('MapState', () => {
  let store: Store;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideStore([MapState])],
    });
    store = TestBed.inject(Store);
  });

  describe('ley points (3M.5)', () => {
    it('compiles the ley points with the server\'s aspect table', () => {
      store.dispatch(new MapInitialized('enc-1', 5, 5, {}, {
        leyPoints: [
          { id: 'grove', shape: 'area', power: 2, aspect: 'life', at: { x: 2, y: 2 }, radius: 1, path: null },
          { id: 'barrow', shape: 'point', power: 3, aspect: 'death', at: { x: 2, y: 2 }, radius: null, path: null },
        ],
        aspects: { names: ['life', 'death'], opposed: [['life', 'death']] },
      }));
      const field = store.selectSnapshot(MapState.leyField);
      expect(field.size).toBe(9);
      expect(field.get('2,2')).toEqual(jasmine.objectContaining({ power: 3, aspects: [{ name: 'death', power: 3 }] }));
      expect(field.get('1,1')!.aspects).toEqual([{ name: 'life', power: 2 }]);
    });

    it('has an empty field without ley points', () => {
      store.dispatch(new MapInitialized('enc-1', 5, 5, {}));
      expect(store.selectSnapshot(MapState.leyField).size).toBe(0);
    });
  });

  describe('fog of war (3C PR 1)', () => {
    it('places combatants from planning rows that carry a cell, leaving the rest where they are (3C PR 2)', () => {
      store.dispatch(new MapInitialized('enc-1', 5, 5, { a: { x: 0, y: 0 } }));
      store.dispatch(new PlanningPhaseStarted(2, 0, [
        makePlanningCombatant({ id: 'a' }), makePlanningCombatant({ id: 'seen', position: { x: 3, y: 4 } })]));
      expect(store.selectSnapshot(MapState.positions)).toEqual({ a: { x: 0, y: 0 }, seen: { x: 3, y: 4 } });
    });

    it('is off unless the encounter says so', () => {
      store.dispatch(new MapInitialized('enc-1', 5, 5, {}));
      expect(store.selectSnapshot(MapState.fogOfWar)).toBeFalse();
      store.dispatch(new MapInitialized('enc-2', 5, 5, {}, { fogOfWar: true }));
      expect(store.selectSnapshot(MapState.fogOfWar)).toBeTrue();
    });
  });

  describe('MapInitialized', () => {
    it('sets gridWidth, gridHeight, and positions', () => {
      const positions = { c1: { x: 3, y: 5 }, c2: { x: 10, y: 10 } };
      store.dispatch(new MapInitialized('enc-1', 20, 20, positions));

      const state = store.snapshot().map;
      expect(state.gridWidth).toBe(20);
      expect(state.gridHeight).toBe(20);
      expect(state.positions).toEqual(positions);
    });

    it('updates positions on re-initialization', () => {
      store.dispatch(new MapInitialized('enc-1', 20, 20, { c1: { x: 0, y: 0 } }));
      store.dispatch(new MapInitialized('enc-1', 20, 20, { c1: { x: 5, y: 5 } }));

      expect(store.selectSnapshot(MapState.positions)['c1']).toEqual({ x: 5, y: 5 });
    });
  });

  describe('ApplyResolutionPositions', () => {
    it('updates positions map from resolution movement results', () => {
      store.dispatch(new MapInitialized('enc-1', 20, 20, { c1: { x: 0, y: 0 }, c2: { x: 5, y: 5 } }));
      store.dispatch(new ApplyResolutionPositions({ c1: { x: 3, y: 4 }, c2: { x: 5, y: 5 } }));

      const positions = store.selectSnapshot(MapState.positions);
      expect(positions['c1']).toEqual({ x: 3, y: 4 });
      expect(positions['c2']).toEqual({ x: 5, y: 5 });
    });

    it('preserves grid dimensions', () => {
      store.dispatch(new MapInitialized('enc-1', 20, 20, {}));
      store.dispatch(new ApplyResolutionPositions({ c1: { x: 1, y: 1 } }));

      expect(store.selectSnapshot(MapState.gridWidth)).toBe(20);
      expect(store.selectSnapshot(MapState.gridHeight)).toBe(20);
    });
  });

  describe('selectors', () => {
    it('gridWidth returns current width', () => {
      store.dispatch(new MapInitialized('enc-1', 20, 20, {}));
      expect(store.selectSnapshot(MapState.gridWidth)).toBe(20);
    });

    it('positions returns current positions', () => {
      const positions = { c1: { x: 1, y: 2 } };
      store.dispatch(new MapInitialized('enc-1', 20, 20, positions));
      expect(store.selectSnapshot(MapState.positions)).toEqual(positions);
    });
  });

  describe('RestoreEncounter (SPRINT_H2_1 R7)', () => {
    it('puts the encounter\'s map back, with everyone where the planning rows say', () => {
      const snapshot = makeSnapshot();
      snapshot.started.map = makeMapDto({
        gridWidth: 6, gridHeight: 5, mapId: 'yard', mapName: 'Yard', positions: { hero: { x: 0, y: 0 } },
      });
      snapshot.started.fogOfWar = true;
      snapshot.planning.combatants = [makePlanningCombatant({ id: 'hero', position: { x: 3, y: 4 } })];

      store.dispatch(new RestoreEncounter(makeRejoinResult({ encounter: snapshot })));

      const state = store.snapshot().map;
      expect([state.gridWidth, state.gridHeight, state.mapId, state.mapName, state.fogOfWar]).toEqual([6, 5, 'yard', 'Yard', true]);
      expect(state.positions).toEqual({ hero: { x: 3, y: 4 } });
    });

    it('leaves the map alone with no battle on', () => {
      store.dispatch(new RestoreEncounter(makeRejoinResult({ encounter: null })));
      expect(store.snapshot().map.positions).toEqual({});
    });
  });
});
