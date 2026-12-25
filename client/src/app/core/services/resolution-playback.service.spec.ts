import { TestBed, fakeAsync, flush, tick } from '@angular/core/testing';
import { provideStore, Store } from '@ngxs/store';
import { ResolutionPlaybackService, SPEED_OVERRIDE_KEY, SPEED_STORAGE_KEY } from './resolution-playback.service';
import { PLAYBACK_TIMING } from './playback-timeline';
import { EncounterState } from '../../state/encounter/encounter.state';
import { MapState } from '../../state/map/map.state';
import { FeedState } from '../../state/feed/feed.state';
import { ClearEncounter, PlanningPhaseStarted } from '../../state/encounter/encounter.actions';
import { MapInitialized } from '../../state/map/map.actions';
import { PlanningCombatantDto, ResolutionPayload } from '../../contracts/hub-contracts.generated';
import { makeEscape, makeRevealed, makeAttack, makeLeyAffinity, makeLeyPoint, makeMove, makePayload, makePlanningCombatant, makeTick } from '../../testing/builders';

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
  /** Before a tick's walk: the pause, the camera framing it and the path preview. */
  const F = T.framePauseMs + T.cameraMs + T.pathPreviewMs;
  /** One exchange (attack, heal…): spotlight, card, impact, log. */
  const E = T.spotlightLeadMs + T.announceMs + T.impactMs + T.betweenMs;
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

    playback.receiveResolution(resolution);
    expect(names('hero')).toEqual(['Channeling: Ravager']);                    // still on the heart while the walk is framed
    tick(F);                                                                     // tick 1: the Hero steps off the heart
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
    tick(F + T.maxStepMs);
    expect(playback.hiddenOf(goblin())).toBeFalse();  // the attacks beat: AMBUSH!
    expect(playback.conditionsOf(goblin())).toEqual([]);
    playback.reset();
  }));

  it('slides an escaper off the board, shows it escaped, and drops its position when the round is over (SPRINT_H2_2 E8)', fakeAsync(() => {
    const goblin = () => store.selectSnapshot(EncounterState.combatants).find(c => c.id === 'goblin')!;
    playback.receiveResolution(makePayload({
      updatedCombatants: [row('hero', 10), makePlanningCombatant({ id: 'goblin', isDefeated: true, status: 'escaped' })],
      ticks: [makeTick({ tickIndex: 0, escapes: [makeEscape({ combatantId: 'goblin' })] })],
    }));
    expect(playback.isDefeated(goblin())).toBeFalse();
    tick(T.spotlightLeadMs + T.announceMs);
    expect(playback.positions()['goblin']).toEqual({ x: 2, y: -1 }); // from (2, 0), the top edge
    expect(playback.statusOf(goblin()).status).toBe('escaped');
    flush();
    expect(playback.playing()).toBeFalse();
    expect(store.selectSnapshot(MapState.positions)['goblin']).toBeUndefined();
    expect(goblin().status).toBe('escaped');
  }));

  it('keeps every combatant on the board from the first beat, movers or not', fakeAsync(() => {
    playback.receiveResolution(resolution);
    expect(playback.positions()).toEqual({ hero: { x: 0, y: 0 }, goblin: { x: 2, y: 0 } });
    expect(playback.tick()).toBe(1);

    // Tick 1, first step: the Hero has taken its step; the Goblin, who only attacks, is still on its cell.
    tick(F);
    expect(playback.positions()).toEqual({ hero: { x: 1, y: 0 }, goblin: { x: 2, y: 0 } });
    playback.reset();
  }));

  it('exposes the cells each beat involves for the camera to follow, and none after playback (SPRINT_3M M4)', fakeAsync(() => {
    playback.receiveResolution(resolution);
    expect(playback.focusCells()).toEqual([]);                                  // the pause before the walk
    tick(T.framePauseMs);
    expect(playback.frameCells()).toEqual([{ x: 0, y: 0 }, { x: 1, y: 0 }]);    // the camera fits the walk
    tick(T.cameraMs);
    expect(playback.frameCells()).toEqual([]);
    expect(playback.paths()).toEqual({ hero: [{ x: 0, y: 0 }, { x: 1, y: 0 }] });

    tick(T.pathPreviewMs);
    expect(playback.focusCells()).toEqual([{ x: 1, y: 0 }]);                    // the Hero's step, where it now stands
    expect(playback.easing()).toEqual({ hero: 'in-out' });

    tick(T.maxStepMs);                                                           // tick 1 attacks: Goblin strikes the Hero
    expect(playback.focusCells()).toEqual([{ x: 2, y: 0 }, { x: 1, y: 0 }]);
    expect(playback.paths()).toEqual({});                                        // the walk is over

    tick(60_000);
    expect(playback.playing()).toBeFalse();
    expect(playback.focusCells()).toEqual([]);
  }));

  it('reveals HP, auras and defeats tick by tick, then hands back to the store', fakeAsync(() => {
    playback.receiveResolution(resolution);
    expect(feed()).toEqual(['— Round 1 Resolution —', 'Tick 1']);
    tick(F);
    expect(playback.hpOf(heroOf())).toBe(10);                  // moving: the hit hasn't landed yet
    expect(feed()).toEqual(['— Round 1 Resolution —', 'Tick 1', 'hero moves to (1, 0)']);

    tick(T.maxStepMs);                                          // tick 1's exchange: the spotlight comes up
    expect(playback.spotlight()).toEqual({ lit: ['goblin', 'hero'], actor: 'goblin', targets: ['hero'] });
    expect(playback.isDimmed('hero')).toBeFalse();
    expect(playback.announcement()).toBeNull();
    expect(playback.hpOf(heroOf())).toBe(10);

    tick(T.spotlightLeadMs);                                    // the card, before anything lands or is logged
    expect(playback.announcement()!.title).toBe('goblin → hero');
    expect(playback.hpOf(heroOf())).toBe(10);
    expect(feed()).not.toContain('goblin hits hero');

    tick(T.announceMs);                                         // it lands
    expect(playback.hpOf(heroOf())).toBe(7);
    expect(playback.auras().map(a => `${a.combatantId}:${a.kind}`)).toEqual(['goblin:hit', 'hero:hurt']);
    expect(playback.floats().map(f => f.text)).toEqual(['-3']);
    expect(playback.isDefeated(goblinOf())).toBeFalse();      // the store already says defeated

    tick(T.impactMs);                                           // its line goes in the log, the spotlight lets go
    expect(feed()).toContain('goblin hits hero');
    expect(playback.spotlight()).toBeNull();
    expect(playback.announcement()).toBeNull();

    tick(T.betweenMs + T.spotlightLeadMs + T.announceMs);       // tick 2: the Hero's blow lands
    expect(playback.tick()).toBe(2);
    expect(playback.hpOf(goblinOf())).toBe(0);
    expect(playback.isDefeated(goblinOf())).toBeFalse();
    expect(playback.isStaggered(goblinOf())).toBeTrue();       // at 0, still up until the tick's exchanges are over

    tick(T.impactMs + T.betweenMs);                             // tick 2 defeats
    expect(playback.isDefeated(goblinOf())).toBeTrue();
    expect(playback.isStaggered(goblinOf())).toBeFalse();
    expect(playback.announcement()!.outcome).toBe('goblin falls');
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

    tick(F + T.maxStepMs + 2 * E + T.defeatMs);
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
    expect(feed()).toEqual(['— Round 1 Resolution —', 'Tick 1']);
  }));

  describe('Skip and speed (live controls)', () => {
    afterEach(() => {
      localStorage.removeItem(SPEED_STORAGE_KEY);
      localStorage.removeItem(SPEED_OVERRIDE_KEY);
      playback.setSpeed(1);
    });

    it('skips to the end of the round: the rest applied at once, every feed line kept, then what waited runs', fakeAsync(() => {
      const ran: string[] = [];
      playback.receiveResolution(resolution);
      playback.afterPlayback(() => ran.push('planning'));
      tick(T.framePauseMs);                                     // mid-way through the first tick

      playback.skipToEnd();
      tick(0);
      expect(playback.playing()).toBeFalse();
      expect(ran).toEqual(['planning']);
      expect(feed()).toContain('hero kills goblin');
      expect(playback.floats()).toEqual([]);                     // skipped beats show nothing
      expect(playback.paths()).toEqual({});
      expect(playback.spotlight()).toBeNull();
      expect(playback.announcement()).toBeNull();

      playback.receiveResolution(resolution);                    // the next round plays normally again
      tick(F);
      expect(playback.positions()['hero']).toEqual({ x: 1, y: 0 });
      tick(60_000);
    }));

    it("remembers a player's speed, not the lab's, and goes back to it", () => {
      playback.setSpeed(2, true);
      expect(localStorage.getItem(SPEED_STORAGE_KEY)).toBe('2');
      playback.setSpeed(0.25);                                   // the Scene Lab's
      expect(localStorage.getItem(SPEED_STORAGE_KEY)).toBe('2');
      playback.restoreSpeed();
      expect(playback.speed()).toBe(2);
    });

    it('ignores a saved speed it does not offer', () => {
      localStorage.setItem(SPEED_STORAGE_KEY, '7');
      playback.restoreSpeed();
      expect(playback.speed()).toBe(1);
    });

    it("plays at a test's override speed (E2E), over the player's pick, from 1 to 20 only", () => {
      localStorage.setItem(SPEED_STORAGE_KEY, '2');
      localStorage.setItem(SPEED_OVERRIDE_KEY, '4');
      playback.restoreSpeed();
      expect(playback.speed()).toBe(4);

      localStorage.setItem(SPEED_OVERRIDE_KEY, '50');
      playback.restoreSpeed();
      expect(playback.speed()).toBe(2);
    });
  });
  describe('review controls (Scene Lab)', () => {
    afterEach(() => {
      playback.resume();
      playback.setSpeed(1);
    });

    it('exposes the beats and the one being shown', fakeAsync(() => {
      playback.receiveResolution(resolution);
      const exchange = ['attacks', 'attacks', 'attacks', 'attacks'] as const;
      expect(playback.beats().map(b => b.phase as string)).toEqual(['frame', 'frame', 'paths', 'movement', ...exchange, ...exchange, 'defeats']);
      expect(playback.beats().slice(4, 8).map(b => b.step)).toEqual(['lead', 'announce', 'impact', 'log']);
      expect(playback.beatIndex()).toBe(0);
      tick(T.framePauseMs);
      expect(playback.beatIndex()).toBe(1);
      tick(T.cameraMs + T.pathPreviewMs + T.maxStepMs + 2 * E + T.defeatMs + T.floatMs);
      expect(playback.playing()).toBeFalse();
      expect(playback.beats().length).toBe(13);                  // kept for review after the round
    }));

    it('holds while paused and lets one beat through per step', fakeAsync(() => {
      playback.pause();
      playback.receiveResolution(resolution, { fastForwardTo: 3 });  // the Hero's step
      tick(F + T.maxStepMs + 2 * E);
      expect(playback.beatIndex()).toBe(3);                      // held after it
      expect(playback.playing()).toBeTrue();

      playback.step();
      tick(T.maxStepMs);
      expect(playback.beatIndex()).toBe(4);
      expect(playback.spotlight()?.lit).toEqual(['goblin', 'hero']);

      playback.resume();
      tick(2 * E + T.defeatMs + T.floatMs);
      expect(playback.playing()).toBeFalse();
    }));

    it('plays faster at a higher speed', fakeAsync(() => {
      playback.setSpeed(2);
      playback.receiveResolution(resolution);
      tick((F + T.maxStepMs + 2 * E + T.defeatMs) / 2);
      expect(playback.playing()).toBeFalse();
      tick(T.floatMs);
    }));

    it('fast-forwards to a beat: earlier beats applied at once, quietly, their feed lines kept', fakeAsync(() => {
      playback.pause();
      playback.receiveResolution(resolution, { fastForwardTo: 11 });
      expect(playback.beatIndex()).toBe(11);
      expect(playback.hpOf(heroOf())).toBe(7);                   // beat 6's hit is already shown
      expect(playback.floats().map(f => f.text)).not.toContain('-3');
      expect(feed()).toContain('goblin hits hero');
      expect(feed()).toContain('hero kills goblin');             // beat 11 (tick 2's log) itself played
      tick(10_000);
      expect(playback.beatIndex()).toBe(11);                     // and holds there
    }));

    it('lands a fast-forward mid-movement framed as the tick was, so the camera matches live play', fakeAsync(() => {
      playback.pause();
      playback.receiveResolution(resolution, { fastForwardTo: 2 });  // the path preview, past the camera beat
      expect(playback.frameCells()).toEqual([{ x: 0, y: 0 }, { x: 1, y: 0 }]);
      playback.reset();
      playback.receiveResolution(resolution, { fastForwardTo: 4 });  // tick 1's attacks: the walk is over
      expect(playback.frameCells()).toEqual([]);
      playback.reset();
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
