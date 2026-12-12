import { TestBed, fakeAsync, tick } from '@angular/core/testing';
import { provideStore, Store } from '@ngxs/store';
import { ReviewFocusService } from './review-focus.service';
import { ResolutionPlaybackService } from '../services/resolution-playback.service';
import { EncounterState } from '../../state/encounter/encounter.state';
import { MapState } from '../../state/map/map.state';
import { FeedState } from '../../state/feed/feed.state';
import { PlanningPhaseStarted } from '../../state/encounter/encounter.actions';
import { MapInitialized } from '../../state/map/map.actions';
import { makeAttack, makePayload, makePlanningCombatant, makeTick } from '../../testing/builders';

describe('ReviewFocusService', () => {
  let focus: ReviewFocusService;
  let playback: ResolutionPlaybackService;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideStore([EncounterState, MapState, FeedState])] });
    focus = TestBed.inject(ReviewFocusService);
    playback = TestBed.inject(ResolutionPlaybackService);
    const store = TestBed.inject(Store);
    store.dispatch(new PlanningPhaseStarted(1, 0, ['hero', 'goblin', 'orc'].map(id => makePlanningCombatant({ id, characterName: id === 'hero' ? 'Zara' : id }))));
    store.dispatch(new MapInitialized('enc', 10, 10, { hero: { x: 0, y: 0 }, goblin: { x: 1, y: 0 }, orc: { x: 5, y: 5 } }));
  });

  it('dims nothing when nobody is focused', () => {
    expect(focus.isDimmed('goblin')).toBeFalse();
    expect(focus.dimsLine('goblin hits orc', 'event')).toBeFalse();
  });

  it('dims everyone else, and log lines that do not name the focused combatant', () => {
    focus.focusId.set('hero');
    expect(focus.isDimmed('hero')).toBeFalse();
    expect(focus.isDimmed('goblin')).toBeTrue();
    expect(focus.dimsLine('Zara strikes goblin', 'event')).toBeFalse();
    expect(focus.dimsLine('goblin hits orc', 'event')).toBeTrue();
    expect(focus.dimsLine('Tick 1', 'tick')).toBeFalse();
  });

  it('lights whoever shares the current beat with the focused combatant', fakeAsync(() => {
    focus.focusId.set('hero');
    playback.pause();
    playback.receiveResolution(makePayload({ ticks: [makeTick({ attacks: [makeAttack({ attackerId: 'goblin', targetId: 'hero', hit: true, damage: 2, targetNewHp: 8 })] })] }));
    expect(focus.isDimmed('goblin')).toBeFalse();
    expect(focus.isDimmed('orc')).toBeTrue();
    playback.resume();
    tick(10_000);
  }));
});
