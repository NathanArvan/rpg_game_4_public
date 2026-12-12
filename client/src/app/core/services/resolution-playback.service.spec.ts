import { TestBed, fakeAsync, tick } from '@angular/core/testing';
import { provideStore, Store } from '@ngxs/store';
import { ResolutionPlaybackService } from './resolution-playback.service';
import { PLAYBACK_TIMING } from './playback-timeline';
import { EncounterState } from '../../state/encounter/encounter.state';
import { MapState } from '../../state/map/map.state';
import { FeedState } from '../../state/feed/feed.state';
import { ClearEncounter, PlanningPhaseStarted } from '../../state/encounter/encounter.actions';
import { MapInitialized } from '../../state/map/map.actions';
import { PlanningCombatantDto, ResolutionPayload } from '../../contracts/hub-contracts.generated';
import { makeRevealed, makeAttack, makeLeyAffinity, makeLeyPoint, makeMove, makePayload, makePlanningCombatant, makeTick } from '../../testing/builders';

describe('ResolutionPlaybackService', () => {
  let playback: ResolutionPlaybackService;
  let store: Store;

  const row = (id: string, currentHp = 10): PlanningCombatantDto => makePlanningCombatant({ id, currentHp });

  // Hero walks one cell and then strikes; the Goblin stands still and strikes back (and dies in tick 2).
  const resolution: ResolutionPayload = makePayload({
    defeatedCombatantIds: ['goblin'],
    ticks: [
      makeTick({
        tickIndex: 0,
        movements: [makeMove({ combatantId: 'hero', path: [{ x: 0, y: 0 }, { x: 1, y: 0 }] })],
        attacks: [makeAttack({ attackerId: 'goblin', targetId: 'hero', hit: true, damage: 3, targetNewHp: 7, feedText: 'goblin hits hero' })],
      }),
      makeTick({
        tickIndex: 1,
        attacks: [makeAttack({ attackerId: 'hero', targetId: 'goblin', hit: true, damage: 10, targetNewHp: 0, targetDefeated: true, targetStatus: 'dead', feedText: 'hero kills goblin' })],
      }),
    ],
  });

  const T = PLAYBACK_TIMING;
  const heroOf = () => store.selectSnapshot(EncounterState.combatants).find(c => c.id === 'hero')!;
  const goblinOf = () => store.selectSnapshot(EncounterState.combatants).find(c => c.id === 'goblin')!;
  const feed = () => store.selectSnapshot(FeedState.entries).map(e => e.text);

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideStore([EncounterState, MapState, FeedState])] });
    playback = TestBed.inject(ResolutionPlaybackService);
    store = TestBed.inject(Store);
    store.dispatch(new PlanningPhaseStarted(1, 0, [row('hero'), row('goblin')]));
    store.dispatch(new MapInitialized('enc', 20, 20, { hero: { x: 0, y: 0 }, goblin: { x: 2, y: 0 } }));
  });

  it('commits the final state to the store at once but shows it as the round plays', fakeAsync(() => {
    playback.receiveResolution(resolution);

    expect(store.selectSnapshot(MapState.positions)['hero']).toEqual({ x: 1, y: 0 });
    expect(heroOf().currentHp).toBe(7);
    expect(goblinOf().isDefeated).toBeTrue();
    expect(playback.playing()).toBeTrue();
    expect(playback.hpOf(heroOf())).toBe(10);
    expect(playback.isDefeated(goblinOf())).toBeFalse();
    playback.reset();
  }));

  it('shows Channeling (3M.5) for a combatant with affinities on a ley cell, live as playback moves it off', fakeAsync(() => {
    store.dispatch(new PlanningPhaseStarted(1, 0, [makePlanningCombatant({ id: 'hero', leyAffinities: [makeLeyAffinity()] }), row('goblin')]));
    store.dispatch(new MapInitialized('enc', 20, 20, { hero: { x: 0, y: 0 }, goblin: { x: 2, y: 0 } },
      { leyPoints: [makeLeyPoint({ id: 'heart', at: { x: 0, y: 0 } })] }));
    const names = (id: string) => playback.conditionsOf(store.selectSnapshot(EncounterState.combatants).find(c => c.id === id)!)
      .map(c => c.condition.name);
    expect(names('hero')).toEqual(['Channeling: Ravager']);
    expect(names('goblin')).toEqual([]);                                         // no affinities, not on a ley cell

    playback.receiveResolution(resolution);                                      // tick 1: the Hero steps off the heart
    expect(names('hero')).toEqual([]);
    playback.reset();
  }));

  it('shows a Hidden combatant (3C PR 4) with a Hidden chip until playback reaches the beat it springs from hiding', fakeAsync(() => {
    store.dispatch(new PlanningPhaseStarted(1, 0, [row('hero'), makePlanningCombatant({ id: 'goblin', isHidden: true })]));
    const goblin = () => store.selectSnapshot(EncounterState.combatants).find(c => c.id === 'goblin')!;
    expect(playback.hiddenOf(goblin())).toBeTrue();
    expect(playback.conditionsOf(goblin()).map(c => c.condition.id)).toEqual(['hidden']);

    playback.receiveResolution(makePayload({
      updatedCombatants: [row('hero', 7), makePlanningCombatant({ id: 'goblin' })],
      ticks: [makeTick({
        tickIndex: 0,
        movements: [makeMove({ combatantId: 'hero', path: [{ x: 0, y: 0 }, { x: 1, y: 0 }] })],
        revealed: [makeRevealed({ combatantId: 'goblin' })],
        attacks: [makeAttack({ attackerId: 'goblin', targetId: 'hero', hit: true, damage: 3, targetNewHp: 7 })],
      })],
    }));
    expect(goblin().isHidden).toBeFalse();            // the store has the round's end already…
    expect(playback.hiddenOf(goblin())).toBeTrue();   // …the screen hasn't got there (the Hero's step plays first)
    tick(T.maxStepMs);
    expect(playback.hiddenOf(goblin())).toBeFalse();  // the attacks beat: AMBUSH!
    expect(playback.conditionsOf(goblin())).toEqual([]);
    playback.reset();
  }));

  it('keeps every combatant on the board from the first beat, movers or not', fakeAsync(() => {
    playback.receiveResolution(resolution);

    // Tick 1, first beat: the Hero has taken its step; the Goblin, who only attacks, is still on its cell.
    expect(playback.positions()).toEqual({ hero: { x: 1, y: 0 }, goblin: { x: 2, y: 0 } });
    expect(playback.tick()).toBe(1);
    playback.reset();
  }));

  it('exposes the cells each beat involves for the camera to follow, and none after playback (SPRINT_3M M4)', fakeAsync(() => {
    playback.receiveResolution(resolution);
    expect(playback.focusCells()).toEqual([{ x: 1, y: 0 }]);                    // the Hero's step, where it now stands

    tick(T.maxStepMs);                                                           // tick 1 attacks: Goblin strikes the Hero
    expect(playback.focusCells()).toEqual([{ x: 2, y: 0 }, { x: 1, y: 0 }]);

    tick(60_000);
    expect(playback.playing()).toBeFalse();
    expect(playback.focusCells()).toEqual([]);
  }));

  it('reveals HP, auras and defeats tick by tick, then hands back to the store', fakeAsync(() => {
    playback.receiveResolution(resolution);
    expect(playback.hpOf(heroOf())).toBe(10);                  // moving: the hit hasn't landed yet
    expect(feed()).toEqual(['— Round 1 Resolution —', 'Tick 1', 'hero moves to (1, 0)']);

    tick(T.maxStepMs);                                          // tick 1 attacks
    expect(playback.hpOf(heroOf())).toBe(7);
    expect(playback.auras().map(a => `${a.combatantId}:${a.kind}`)).toEqual(['goblin:hit', 'hero:hurt']);
    expect(playback.floats().map(f => f.text)).toEqual(['-3']);
    expect(playback.isDefeated(goblinOf())).toBeFalse();      // the store already says defeated

    tick(T.attackMs);                                           // tick 2 attacks
    expect(playback.tick()).toBe(2);
    expect(playback.hpOf(goblinOf())).toBe(0);
    expect(playback.isDefeated(goblinOf())).toBeFalse();

    tick(T.attackMs);                                           // tick 2 defeats
    expect(playback.isDefeated(goblinOf())).toBeTrue();
    expect(feed()).toContain('hero kills goblin');

    tick(T.defeatMs);
    expect(playback.playing()).toBeFalse();
    expect(playback.hpOf(heroOf())).toBe(7);
    tick(T.floatMs);                                            // leftover floats expire
    expect(playback.floats()).toEqual([]);
    expect(playback.auras()).toEqual([]);
  }));

  it('holds events that arrive mid-playback until it ends, in order', fakeAsync(() => {
    const ran: string[] = [];
    playback.receiveResolution(resolution);
    playback.afterPlayback(() => ran.push('planning'));
    playback.afterPlayback(() => ran.push('locked in'));
    expect(ran).toEqual([]);

    tick(T.maxStepMs + 2 * T.attackMs + T.defeatMs);
    expect(ran).toEqual(['planning', 'locked in']);

    playback.afterPlayback(() => ran.push('now'));               // idle: runs straight away
    expect(ran).toContain('now');
    tick(T.floatMs);
  }));

  it('drops the playback and anything waiting on it when the encounter is cleared', fakeAsync(() => {
    const ran: string[] = [];
    playback.receiveResolution(resolution);
    playback.afterPlayback(() => ran.push('planning'));

    store.dispatch(new ClearEncounter());
    expect(playback.playing()).toBeFalse();

    tick(10_000);
    expect(ran).toEqual([]);
    expect(feed()).toEqual(['— Round 1 Resolution —', 'Tick 1', 'hero moves to (1, 0)']);
  }));
  describe('review controls (Scene Lab)', () => {
    afterEach(() => {
      playback.resume();
      playback.setSpeed(1);
    });

    it('exposes the beats and the one being shown', fakeAsync(() => {
      playback.receiveResolution(resolution);
      expect(playback.beats().map(b => b.phase)).toEqual(['movement', 'attacks', 'attacks', 'defeats']);
      expect(playback.beatIndex()).toBe(0);
      tick(T.maxStepMs);
      expect(playback.beatIndex()).toBe(1);
      tick(2 * T.attackMs + T.defeatMs + T.floatMs);
      expect(playback.playing()).toBeFalse();
      expect(playback.beats().length).toBe(4);                   // kept for review after the round
    }));

    it('holds while paused and lets one beat through per step', fakeAsync(() => {
      playback.pause();
      playback.receiveResolution(resolution);
      tick(T.maxStepMs + 2 * T.attackMs);
      expect(playback.beatIndex()).toBe(0);                      // held after the first beat
      expect(playback.playing()).toBeTrue();

      playback.step();
      tick(T.attackMs);
      expect(playback.beatIndex()).toBe(1);
      expect(playback.hpOf(heroOf())).toBe(7);

      playback.resume();
      tick(T.attackMs + T.defeatMs + T.floatMs);
      expect(playback.playing()).toBeFalse();
    }));

    it('plays faster at a higher speed', fakeAsync(() => {
      playback.setSpeed(2);
      playback.receiveResolution(resolution);
      tick((T.maxStepMs + 2 * T.attackMs + T.defeatMs) / 2);
      expect(playback.playing()).toBeFalse();
      tick(T.floatMs);
    }));

    it('fast-forwards to a beat: earlier beats applied at once, quietly, their feed lines kept', fakeAsync(() => {
      playback.pause();
      playback.receiveResolution(resolution, { fastForwardTo: 2 });
      expect(playback.beatIndex()).toBe(2);
      expect(playback.hpOf(heroOf())).toBe(7);                   // beat 1's hit is already shown
      expect(playback.floats().map(f => f.text)).not.toContain('-3');
      expect(feed()).toContain('goblin hits hero');
      expect(feed()).toContain('hero kills goblin');             // beat 2 itself played
      tick(10_000);
      expect(playback.beatIndex()).toBe(2);                      // and holds there
    }));

    it('forgets the beats on reset but keeps speed and pause', fakeAsync(() => {
      playback.setSpeed(0.5);
      playback.pause();
      playback.receiveResolution(resolution);
      playback.reset();
      expect(playback.beats()).toEqual([]);
      expect(playback.beatIndex()).toBe(-1);
      expect(playback.speed()).toBe(0.5);
      expect(playback.paused()).toBeTrue();
      tick(10_000);
    }));
  });
});
