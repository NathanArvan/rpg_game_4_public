import { TestBed } from '@angular/core/testing';
import { provideStore, Store } from '@ngxs/store';
import { RoundCaptureService } from './round-capture.service';
import { AuthService } from '../services/auth.service';
import { EncounterState } from '../../state/encounter/encounter.state';
import { MapState } from '../../state/map/map.state';
import { FeedState } from '../../state/feed/feed.state';
import { SessionState } from '../../state/session/session.state';
import { ClearEncounter, EncounterStarted, PlanningPhaseStarted, ResolutionCompleted } from '../../state/encounter/encounter.actions';
import { MapInitialized } from '../../state/map/map.actions';
import { AddFeedBatch } from '../../state/feed/feed.actions';
import { makeCombatantDto, makeMove, makePayload, makePlanningCombatant, makeTick } from '../../testing/builders';
import { sceneSeedActions } from '../../features/lab/scene-seed';

describe('RoundCaptureService', () => {
  let capture: RoundCaptureService;
  let store: Store;

  const payload = makePayload({
    newRoundNumber: 3,
    ticks: [makeTick({ movements: [makeMove({ combatantId: 'hero', path: [{ x: 1, y: 1 }, { x: 2, y: 1 }] })] })],
  });

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideStore([EncounterState, MapState, FeedState, SessionState]),
        { provide: AuthService, useValue: { getUserId: () => 'user-7' } },
      ],
    });
    capture = TestBed.inject(RoundCaptureService);
    store = TestBed.inject(Store);
    store.dispatch(new EncounterStarted('enc', [makeCombatantDto({ id: 'hero' }), makeCombatantDto({ id: 'orc', combatantType: 'monster' })]));
    store.dispatch(new MapInitialized('enc', 12, 8, { hero: { x: 1, y: 1 }, orc: { x: 5, y: 5 } }, { mapName: 'Farmstead', heights: null }));
    store.dispatch(new PlanningPhaseStarted(2, 0, [makePlanningCombatant({ id: 'hero' }), makePlanningCombatant({ id: 'orc' })]));
    store.dispatch(new AddFeedBatch(['— Round 1 Resolution —', 'hero moves to (1, 1)']));
  });

  it('captures nothing before a round resolves', () => {
    expect(capture.lastRound()).toBeNull();
  });

  it('captures the board the round started from, the rows, the log and the payload, as a scene', () => {
    store.dispatch(new ResolutionCompleted(payload));
    const scene = capture.lastRound()!;
    expect(scene.id).toMatch(/^captured-game-r2-\d{12}$/);
    expect(scene.title).toBe('Captured: Farmstead, round 2');
    expect(scene.kind).toBe('round');
    expect(scene.roundNumber).toBe(2);
    expect(scene.map.width).toBe(12);
    expect(scene.positions).toEqual({ hero: { x: 1, y: 1 }, orc: { x: 5, y: 5 } });
    expect(scene.combatants.map(c => c.id)).toEqual(['hero', 'orc']);
    expect(scene.planning.map(c => c.id)).toEqual(['hero', 'orc']);
    expect(scene.feed).toEqual(['— Round 1 Resolution —', 'hero moves to (1, 1)']);
    expect(scene.viewers).toEqual({ player: 'user-7', gm: 'user-7' });
    expect(scene.resolution).toEqual(payload);
    // It survives a round trip through JSON and can be seeded.
    expect(JSON.parse(JSON.stringify(scene))).toEqual(scene);
    expect(sceneSeedActions(scene).length).toBeGreaterThan(3);
  });

  it('forgets the round when the encounter is cleared', () => {
    store.dispatch(new ResolutionCompleted(payload));
    store.dispatch(new ClearEncounter());
    expect(capture.lastRound()).toBeNull();
  });
});
