import { AttackResult, HealResult, MovementResult, ResolutionPayload, TickResult } from '../../contracts/hub-contracts.generated';
import {
  makeAbilityCondition, makeAbility, makeAbilityUse, makeActiveCondition, makeAttack, makeBleedout, makeBlocked, makeCallOut, makeConditionResult, makeEffect, makeEscape, makeHide, makeRevealed, makeSpotted,
  makeExpiredCondition, makeHeal, makeMove, makeRoll, makePayload, makePeriodic, makePlanningCombatant, makeReaction, makeStaminaChange, makeTick, makeUnusedReaction, makeWatching,
} from '../../testing/builders';
import timingFile from '../../../../../contracts/playback-timing.json';
import { PLAYBACK_TIMING, PlaybackBeat, PlaybackPhase, buildTimeline, offBoard, periodicIcon, positionsAfterResolution, positionsBeforeResolution } from './playback-timeline';

const move = (id: string, path: [number, number][], wasBlocked = false): MovementResult =>
  makeMove({ combatantId: id, path: path.map(([x, y]) => ({ x, y })), wasBlocked });

const attack = (attackerId: string, targetId: string, hit: boolean, damage = 0, targetNewHp = 10, extra: Partial<AttackResult> = {}): AttackResult =>
  makeAttack({ attackerId, targetId, hit, damage, targetNewHp, feedText: `${attackerId} → ${targetId}`, ...extra });

const tick = (tickIndex: number, parts: Partial<TickResult> = {}): TickResult => makeTick({ tickIndex, ...parts });

const payload = (...ticks: TickResult[]): ResolutionPayload => makePayload({ ticks });

/** The beats where tokens glide (after a tick's framing and path preview). */
const glides = (beats: PlaybackBeat[]): PlaybackBeat[] => beats.filter(b => b.phase === 'movement');

/**
 * A tick's exchanges (its 'attacks' beats: spotlight, card, impact, log for each) merged into one view: every aura,
 * float and feed line in order, the last HP each target was shown at, the rest merged. For checking what a tick's
 * attacks show, whatever beats it's split into.
 */
function attacksOf(beats: PlaybackBeat[], tickIndex?: number): PlaybackBeat {
  return phaseOf(beats, 'attacks', tickIndex);
}

/** A phase's beats merged into one view, as `attacksOf` does for the attacks. */
function phaseOf(beats: PlaybackBeat[], phase: PlaybackPhase, tickIndex?: number): PlaybackBeat {
  const parts = beats.filter(b => b.phase === phase && (tickIndex === undefined || b.tick === tickIndex));
  expect(parts.length).withContext(`no ${phase} beats`).toBeGreaterThan(0);
  const merged: PlaybackBeat = { tick: parts[0].tick, phase, durationMs: 0, auras: [], floats: [], feed: [] };
  for (const b of parts) {
    merged.durationMs += b.durationMs;
    merged.auras!.push(...b.auras ?? []);
    merged.floats!.push(...b.floats ?? []);
    merged.feed!.push(...b.feed ?? []);
    if (b.hp) merged.hp = { ...merged.hp, ...b.hp };
    if (b.hidden) merged.hidden = { ...merged.hidden, ...b.hidden };
    if (b.watching) merged.watching = { ...merged.watching, ...b.watching };
    if (b.conditions) merged.conditions = { ...merged.conditions, ...b.conditions };
    if (b.statuses) merged.statuses = { ...merged.statuses, ...b.statuses };
    if (b.positions) merged.positions = { ...merged.positions, ...b.positions };
    if (b.visible) merged.visible = { ...merged.visible, ...b.visible };
  }
  return merged;
}

const T = PLAYBACK_TIMING;
/** One exchange played in full: spotlight, card, impact, log. */
const EXCHANGE_MS = T.spotlightLeadMs + T.announceMs + T.impactMs + T.betweenMs;

describe('playback timeline', () => {
  it('plays a Call Out (3C PR 3) as 📣 over the caller in the effects beat, with its feed line', () => {
    const beats = buildTimeline(payload(tick(0, { callOuts: [makeCallOut({ callerId: 'k', feedText: 'Kestrel calls out: Goblin at (3, 4)' })] })));
    const effects = phaseOf(beats, 'effects');
    expect(effects.floats).toEqual([{ combatantId: 'k', text: '📣', kind: 'status' }]);
    expect(effects.feed).toContain('Kestrel calls out: Goblin at (3, 4)');
  });

  describe('escape (SPRINT_H2_2 E8)', () => {
    const round = payload(tick(0, { escapes: [
      makeEscape({ combatantId: 'g', combatantName: 'Goblin', feedText: 'Goblin escapes off the map' }),
      makeEscape({ combatantId: 'b', combatantName: 'Bram', wastedReason: 'fell', feedText: "Bram can't escape — knocked down first" }),
    ] }));

    it('plays each as an exchange: the escaper leaves the map, a failed one says why', () => {
      const beats = buildTimeline(round).filter(b => b.phase === 'effects');
      expect(beats.map(b => b.step)).toEqual(['lead', 'announce', 'impact', 'log', 'lead', 'announce', 'log']);
      expect(beats[1].announce).toEqual(jasmine.objectContaining({ title: '🏃 Goblin escapes', tone: 'buff' }));
      expect(beats[2].exits).toEqual(['g']);
      expect(beats[2].statuses).toEqual({ g: { status: 'escaped', bleedoutRoundsLeft: 0 } });
      expect(beats[5].announce).toEqual(jasmine.objectContaining({ title: 'Bram · Escape', outcome: 'went down first', tone: 'wasted' }));
      expect(beats[6].feed).toEqual(["Bram can't escape — knocked down first"]);
    });

    it('leaves the escaper without a position after the round, and the one who failed where it was', () => {
      expect(positionsAfterResolution({ g: { x: 0, y: 3 }, b: { x: 5, y: 0 } }, round.ticks)).toEqual({ b: { x: 5, y: 0 } });
    });

    it('goes straight out from an edge, and diagonally from a corner', () => {
      expect(offBoard({ x: 0, y: 3 }, 20, 10)).toEqual({ x: -1, y: 3 });
      expect(offBoard({ x: 7, y: 9 }, 20, 10)).toEqual({ x: 7, y: 10 });
      expect(offBoard({ x: 19, y: 0 }, 20, 10)).toEqual({ x: 20, y: -1 });
    });
  });

  describe('hiding (3C PR 4)', () => {
    it('plays a Hide in the effects beat: 🫥 HIDDEN and a translucent token, or "seen" when an enemy was watching', () => {
      const beats = buildTimeline(payload(tick(0, { hides: [
        makeHide({ combatantId: 'k', feedText: 'Kestrel hides' }),
        makeHide({ combatantId: 'm', success: false, seenById: 'g', feedText: 'Mira can\'t hide — Goblin is watching' }),
      ] })));
      const effects = phaseOf(beats, 'effects');
      expect(effects.hidden).toEqual({ k: true });
      expect(effects.floats).toEqual([
        { combatantId: 'k', text: '🫥 HIDDEN', kind: 'status' },
        { combatantId: 'm', text: 'seen', kind: 'wasted' },
      ]);
      expect(effects.feed).toEqual(['— Round 1 Resolution —', 'Kestrel hides', 'Mira can\'t hide — Goblin is watching']);
    });

    it('says "springs from hiding!" before the attack it makes, with AMBUSH! on the attacks beat', () => {
      const beats = buildTimeline(payload(tick(0, {
        revealed: [makeRevealed({ combatantId: 'g', feedText: 'Goblin springs from hiding!' })],
        attacks: [attack('g', 'm', true, 4, 8)],
      })));
      const attacks = attacksOf(beats);
      expect(attacks.feed).toEqual(['— Round 1 Resolution —', 'Goblin springs from hiding!', 'g → m']);
      expect(attacks.hidden).toEqual({ g: false });
      expect(attacks.floats).toContain({ combatantId: 'g', text: 'AMBUSH!', kind: 'reaction' });
    });

    it('plays a reveal at a movement step on that step (a reaction fired from hiding)', () => {
      const beats = buildTimeline(payload(tick(0, {
        movements: [move('m', [[0, 0], [1, 0], [2, 0]])],
        revealed: [makeRevealed({ combatantId: 'w', step: 2, feedText: 'Watcher springs from hiding!' })],
      })));
      const moves = beats.filter(b => b.phase === 'movement');
      expect(moves[0].hidden).toBeUndefined();
      expect(moves[1].hidden).toEqual({ w: false });
      expect(moves[1].feed).toContain('Watcher springs from hiding!');
    });

    it('closes the tick with a spotted beat: ❗ SPOTTED, out of hiding, and in sight for the spotter\'s side', () => {
      const fog = { allies: new Set(['k']), shownAtStart: new Set(['k']) };
      const beats = buildTimeline(makePayload({ fogged: true, ticks: [tick(0, {
        spotted: [makeSpotted({ hiddenId: 'g', spotterId: 'k', feedText: 'Kestrel spots Goblin! (d20 13 + 3 = 16)' })],
      })] }), PLAYBACK_TIMING, {}, fog);
      const spotted = phaseOf(beats, 'spotted');
      expect(spotted.hidden).toEqual({ g: false });
      expect(spotted.visible).toEqual({ g: true });
      expect(spotted.floats).toEqual([{ combatantId: 'g', text: '❗ SPOTTED', kind: 'reaction' }]);
      expect(spotted.feed).toContain('Kestrel spots Goblin! (d20 13 + 3 = 16)');
      expect(beats.find(b => b.step === 'impact')!.focus).toEqual(['g', 'k']);  // the spotted and the spotter
      expect(beats.find(b => b.step === 'announce')!.announce!.outcome).toBe('❗ SPOTTED');
    });

    it('leaves sight alone when the viewer was the one spotted (no spotter named)', () => {
      const fog = { allies: new Set(['k']), shownAtStart: new Set(['k']) };
      const beats = buildTimeline(makePayload({ fogged: true, ticks: [tick(0, {
        spotted: [makeSpotted({ hiddenId: 'k', spotterId: null, spotterName: null, feedText: 'Kestrel has been spotted!' })],
      })] }), PLAYBACK_TIMING, {}, fog);
      const spotted = phaseOf(beats, 'spotted');
      expect(spotted.hidden).toEqual({ k: false });
      expect(spotted.visible).toBeUndefined();
    });
  });

  describe('positions', () => {
    const ticks = [
      tick(0, { movements: [move('a', [[0, 0], [1, 0]])] }),
      tick(1, { movements: [move('a', [[1, 0], [2, 0]])] }),
    ];

    it('starts each mover at the first cell of its first path, and leaves everyone else where they are', () => {
      // Even if the positions passed in are already the final ones.
      expect(positionsBeforeResolution({ a: { x: 2, y: 0 }, b: { x: 5, y: 5 } }, ticks))
        .toEqual({ a: { x: 0, y: 0 }, b: { x: 5, y: 5 } });
    });

    it("ends each mover at its last move's final position", () => {
      expect(positionsAfterResolution({ a: { x: 0, y: 0 }, b: { x: 5, y: 5 } }, ticks))
        .toEqual({ a: { x: 2, y: 0 }, b: { x: 5, y: 5 } });
    });
  });

  it('uses the timing in contracts/playback-timing.json (the server waits out playback with it too)', () => {
    const { _comment, ...timing } = timingFile;
    expect(_comment).toBeDefined();
    expect(PLAYBACK_TIMING).toEqual(timing);
  });

  it('plays movement one cell per beat, every mover stepping together', () => {
    const beats = buildTimeline(payload(tick(0, {
      movements: [move('a', [[0, 0], [1, 0], [2, 0]]), move('b', [[5, 5], [5, 4]]), move('c', [[9, 9]], true)],
    })));

    expect(beats.map(b => b.phase)).toEqual(['frame', 'frame', 'paths', 'movement', 'movement']);
    const [, , , first, second] = beats;
    expect(first.positions).toEqual({ a: { x: 1, y: 0 }, b: { x: 5, y: 4 } });
    expect(second.positions).toEqual({ a: { x: 2, y: 0 } });
    expect(first.moveMs).toBe(PLAYBACK_TIMING.maxStepMs);       // 1200ms / 2 steps, capped
    expect(first.durationMs).toBe(first.moveMs!);
    expect(first.feed).toEqual(['a moves to (2, 0)', 'b moves to (5, 4)', 'c moves to (9, 9) (blocked)']);
  });

  it('pauses, frames every walk, then shows the paths before anyone moves', () => {
    const beats = buildTimeline(payload(tick(0, {
      movements: [move('a', [[0, 0], [1, 0], [2, 0]]), move('b', [[5, 5], [5, 4]]), move('c', [[9, 9]], true)],
    })));
    const [pause, camera, paths] = beats;

    expect(pause.durationMs).toBe(PLAYBACK_TIMING.framePauseMs);
    expect(pause.feed).toEqual(['— Round 1 Resolution —']);
    expect(pause.positions).toBeUndefined();
    expect(camera.durationMs).toBe(PLAYBACK_TIMING.cameraMs);
    // Where the walkers start, step and end; not someone who stays put.
    expect(camera.frame).toEqual([{ x: 0, y: 0 }, { x: 1, y: 0 }, { x: 2, y: 0 }, { x: 5, y: 5 }, { x: 5, y: 4 }]);
    expect(paths.durationMs).toBe(PLAYBACK_TIMING.pathPreviewMs);
    expect(paths.paths).toEqual({
      a: [{ x: 0, y: 0 }, { x: 1, y: 0 }, { x: 2, y: 0 }],
      b: [{ x: 5, y: 5 }, { x: 5, y: 4 }],
    });
  });

  it('skips the framing for a tick where nobody walks', () => {
    const beats = buildTimeline(payload(tick(0, { movements: [move('c', [[9, 9]])], attacks: [attack('c', 'd', true, 2)] })));
    expect(beats.map(b => b.step ?? b.phase)).toEqual(['lead', 'announce', 'impact', 'log']);
  });

  it('eases each mover in on its first step and out on its last, gliding evenly in between', () => {
    const beats = glides(buildTimeline(payload(tick(0, {
      movements: [move('a', [[0, 0], [1, 0], [2, 0], [3, 0]]), move('b', [[5, 5], [5, 4]])],
    }))));
    expect(beats.map(b => b.easing)).toEqual([{ a: 'in', b: 'in-out' }, { a: 'linear' }, { a: 'out' }]);
  });

  it('slows movers into a step a reaction stops the board on, and sets them off again after it', () => {
    const beats = glides(buildTimeline(payload(tick(0, {
      movements: [move('a', [[0, 0], [1, 0], [2, 0], [3, 0], [4, 0]])],
      reactions: [makeReaction({ reactorId: 'g', triggerId: 'a', step: 2 })],
    }))));
    expect(beats.map(b => b.easing!['a'])).toEqual(['in', 'out', 'in', 'out']);
  });

  it('shows a hit as green on the attacker and red on the target, and a miss as grey on the attacker', () => {
    const beats = buildTimeline(payload(tick(0, {
      attacks: [attack('a', 'b', true, 4, 6), attack('b', 'a', false, 0, 10)],
    })));
    const beat = attacksOf(beats);

    expect(beats.every(b => b.phase === 'attacks')).toBeTrue();
    expect(beat.durationMs).toBe(2 * EXCHANGE_MS);
    expect(beat.auras).toEqual([
      { combatantId: 'a', kind: 'hit' },
      { combatantId: 'b', kind: 'hurt' },
      { combatantId: 'b', kind: 'miss' },
    ]);
    expect(beat.floats).toEqual([
      { combatantId: 'b', text: '-4', kind: 'damage' },
      { combatantId: 'a', text: 'MISS', kind: 'miss' },
    ]);
    expect(beat.hp).toEqual({ b: 6, a: 10 });
  });

  it('resolves each tick before the next: both first attacks, then both second attacks', () => {
    const beats = buildTimeline(payload(
      tick(0, { attacks: [attack('a', 'b', true, 3, 7), attack('b', 'a', true, 2, 8)] }),
      tick(1, { attacks: [attack('a', 'b', true, 3, 4), attack('b', 'a', false)] }),
    ));

    expect(beats.map(b => b.tick)).toEqual([0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1]);
    expect(attacksOf(beats, 0).hp).toEqual({ b: 7, a: 8 });
    expect(attacksOf(beats, 1).hp).toEqual({ b: 4, a: 10 });
    expect(attacksOf(beats, 0).feed).toEqual(['— Round 1 Resolution —', 'Tick 1', 'a → b', 'b → a']);
    expect(attacksOf(beats, 1).feed).toEqual(['Tick 2', 'a → b', 'b → a']);
  });

  describe('one exchange at a time', () => {
    const rolled = (d20: number, accuracy: number, targetDodge: number) => ({ roll: makeRoll({ d20, accuracy, targetDodge }) });

    it('plays each attack as spotlight → card → impact → log, the line only after the card', () => {
      const beats = buildTimeline(payload(tick(0, { attacks: [attack('a', 'b', true, 4, 6, rolled(14, 3, 12))] })));
      expect(beats.map(b => b.step)).toEqual(['lead', 'announce', 'impact', 'log']);
      expect(beats.map(b => b.durationMs)).toEqual([T.spotlightLeadMs, T.announceMs, T.impactMs, T.betweenMs]);
      const [lead, card, impact, log] = beats;

      expect(lead.spotlight).toEqual({ lit: ['a', 'b'], actor: 'a', targets: ['b'] });
      expect(lead.announce).toBeUndefined();
      expect(lead.hp).toBeUndefined();
      expect(card.announce).toEqual({ title: 'a → b', roll: 'd20 14 + 3 accuracy = 17', vs: 'Dodge 12 = 12', outcome: 'HIT', detail: '4 damage', tone: 'hit' });
      expect(card.hp).toBeUndefined();
      expect(impact.hp).toEqual({ b: 6 });
      expect(impact.announce).toEqual(card.announce);  // the card stays up as it lands
      expect(log.spotlight).toBeUndefined();          // lets go
      expect(log.announce).toBeUndefined();
      expect(log.feed).toEqual(['a → b']);
      expect(lead.feed).toEqual(['— Round 1 Resolution —']);
    });

    it('plays the exchanges in log order: attack triggers, then attacks, then heals', () => {
      const beats = buildTimeline(payload(tick(0, {
        reactions: [makeReaction({ reactorId: 'p', reactorName: 'p', triggerId: 'g', kind: 'prepared', abilityId: 'parry', abilityName: 'Parry', step: 0, attack: null, feedText: 'p parries' })],
        attacks: [attack('g', 'p', false, 0, 10)],
        heals: [makeHeal({ healerId: 'm', targetId: 'p', amount: 2, targetNewHp: 10, feedText: 'm heals p' })],
      })));
      expect(beats.filter(b => b.step === 'log').map(b => b.feed)).toEqual([['p parries'], ['g → p'], ['m heals p']]);
      const parry = beats.find(b => b.step === 'impact')!;
      expect(parry.announce!.outcome).toBe('⚡ PARRY');
      expect(parry.watching).toEqual({ p: null });
    });

    it('runs HP down hit by hit, ending the tick on the server\'s netted HP', () => {
      const beats = buildTimeline(payload(tick(0, {
        attacks: [attack('a', 'z', true, 4, 3), attack('b', 'z', true, 5, 3)],
        heals: [makeHeal({ healerId: 'm', targetId: 'z', amount: 2, targetNewHp: 3 })],
      })), PLAYBACK_TIMING, {}, undefined, { z: 10 });
      expect(beats.filter(b => b.step === 'impact').map(b => b.hp)).toEqual([{ z: 6 }, { z: 1 }, { z: 3 }]);
    });

    it('works HP out from the netted HP when it isn\'t given', () => {
      const beats = buildTimeline(payload(tick(0, { attacks: [attack('a', 'z', true, 4, 6)] })));
      expect(beats.find(b => b.step === 'impact')!.hp).toEqual({ z: 6 });
    });

    it('keeps someone at 0 staggered (they still act) until everyone who fell drops together after the last exchange', () => {
      const kill = attack('a', 'g', true, 5, 0, { targetDefeated: true, targetStatus: 'dead', targetName: 'Goblin' });
      const beats = buildTimeline(payload(tick(0, {
        attacks: [kill, attack('g', 'a', true, 3, 7)],
      })), PLAYBACK_TIMING, {}, undefined, { g: 5, a: 10 });
      const impacts = beats.filter(b => b.step === 'impact');
      expect(impacts[0].staggered).toEqual({ g: true });
      expect(impacts[1].spotlight).toEqual({ lit: ['g', 'a'], actor: 'g', targets: ['a'] });  // the Goblin still swings
      const falls = beats[beats.length - 1];
      expect(falls.phase).toBe('defeats');
      expect(falls.staggered).toEqual({ g: false });
      expect(falls.announce).toEqual({ title: 'Falls this tick', outcome: 'Goblin falls', tone: 'fall' });
      expect(falls.durationMs).toBe(T.defeatMs);
    });

    it('lifts the stagger when a heal brings them back above 0 in the same tick', () => {
      const beats = buildTimeline(payload(tick(0, {
        attacks: [attack('a', 'z', true, 5, 2)],
        heals: [makeHeal({ healerId: 'm', targetId: 'z', amount: 2, targetNewHp: 2 })],
      })), PLAYBACK_TIMING, {}, undefined, { z: 5 });
      expect(beats.filter(b => b.step === 'impact').map(b => b.staggered)).toEqual([{ z: true }, { z: false }]);
      expect(beats.some(b => b.phase === 'defeats')).toBeFalse();
    });

    it("doesn't stagger or name a finishing blow: they were already down", () => {
      const beats = buildTimeline(payload(tick(0, {
        attacks: [attack('a', 'z', true, 0, 0, { targetDefeated: true, targetStatus: 'dead', finishingBlow: true })],
      })));
      expect(beats.find(b => b.step === 'impact')!.staggered).toBeUndefined();
      expect(beats[beats.length - 1].announce).toBeUndefined();
    });

    describe('an ability that attacks several targets (Twin Shot, Cleave)', () => {
      const shot = (targetId: string, hit: boolean, damage: number, newHp: number, extra: Partial<AttackResult> = {}) =>
        attack('k', targetId, hit, damage, newHp, { abilityId: 'twin_shot', feedText: `k shoots ${targetId}`, ...rolled(14, 3, 12), ...extra });
      const twinShot = makeAbilityUse({ combatantId: 'k', abilityId: 'twin_shot', abilityName: 'Twin Shot' });

      it('plays as one exchange: every target lit, one card with each outcome, all landing together', () => {
        const beats = buildTimeline(payload(tick(0, {
          abilityUses: [twinShot],
          attacks: [shot('g', true, 4, 6), shot('o', false, 0, 10)],
        })), PLAYBACK_TIMING, {}, undefined, { g: 10, o: 10 });
        expect(beats.map(b => b.step)).toEqual(['lead', 'announce', 'impact', 'log']);
        const [lead, card, impact, log] = beats;
        expect(lead.spotlight).toEqual({ lit: ['k', 'g', 'o'], actor: 'k', targets: ['g', 'o'] });
        expect(card.announce!.title).toBe('k → g, o · Twin Shot');
        expect(card.announce!.outcome).toBe('1 HIT · 1 MISS');
        expect(card.announce!.targets!.map(t => [t.name, t.outcome, t.detail])).toEqual([['g', 'HIT', '4 damage'], ['o', 'MISS', undefined]]);
        expect(impact.hp).toEqual({ g: 6, o: 10 });
        expect(impact.auras).toEqual([{ combatantId: 'k', kind: 'hit' }, { combatantId: 'g', kind: 'hurt' }]);
        expect(impact.floats!.map(f => [f.combatantId, f.text])).toEqual([['k', 'Twin Shot'], ['g', '-4'], ['o', 'MISS']]);
        expect(log.feed).toEqual(['k shoots g', 'k shoots o']);
        expect(log.acted).toEqual(['k']);
      });

      it("keeps other attackers' attacks as their own exchanges, the group where its first attack was", () => {
        const beats = buildTimeline(payload(tick(0, {
          abilityUses: [twinShot],
          attacks: [shot('g', true, 4, 6), attack('b', 'g', true, 2, 6), shot('o', true, 3, 7)],
        })), PLAYBACK_TIMING, {}, undefined, { g: 10, o: 10 });
        expect(beats.filter(b => b.step === 'log').map(b => b.feed)).toEqual([['k shoots g', 'k shoots o'], ['b → g']]);
        expect(beats.filter(b => b.step === 'impact').map(b => b.hp)).toEqual([{ g: 6, o: 7 }, { g: 6 }]);
      });

      it('runs HP down through both shots on one target and staggers everyone it drops to 0', () => {
        const beats = buildTimeline(payload(tick(0, {
          abilityUses: [twinShot],
          attacks: [shot('g', true, 3, 0), shot('g', true, 4, 0, { targetDefeated: true, targetStatus: 'dead' })],
        })), PLAYBACK_TIMING, {}, undefined, { g: 7 });
        const impact = beats.find(b => b.step === 'impact')!;
        expect(impact.hp).toEqual({ g: 0 });
        expect(impact.staggered).toEqual({ g: true });
        expect(impact.spotlight!.targets).toEqual(['g']);
      });

      it('shows a wasted target as a column and still lands the rest; wasted on every target, nothing lands', () => {
        const some = buildTimeline(payload(tick(0, {
          abilityUses: [twinShot],
          attacks: [shot('g', true, 4, 6), shot('o', false, 0, 10, { wasted: true, wastedReason: 'out_of_range', roll: null })],
        })));
        const card = some.find(b => b.step === 'announce')!.announce!;
        expect(card.outcome).toBe('1 HIT · 1 WASTED');
        expect(card.targets![1]).toEqual({ name: 'o', outcome: 'out of range', tone: 'wasted' });
        expect(some.map(b => b.step)).toContain('impact');

        const none = buildTimeline(payload(tick(0, {
          abilityUses: [twinShot],
          attacks: ['g', 'o'].map(id => shot(id, false, 0, 10, { wasted: true, wastedReason: 'out_of_range', roll: null })),
        })));
        expect(none.map(b => b.step)).toEqual(['lead', 'announce', 'log']);
        expect(none[1].announce!.tone).toBe('wasted');
      });
    });

    it('lights only who the viewer can see: an unseen attacker leaves just the target lit', () => {
      const beats = buildTimeline(payload(tick(0, {
        attacks: [attack('g', 'm', true, 4, 6, { attackerId: null, attackerName: null, targetName: 'Mira' })],
      })));
      expect(beats[0].spotlight).toEqual({ lit: ['m'], targets: ['m'] });
      expect(beats[1].announce!.title).toBe('An unseen enemy → Mira');
    });
  });

  it('fades defeated targets after the attack that defeated them', () => {
    const beats = buildTimeline(payload(tick(0, { attacks: [attack('a', 'b', true, 9, 0, { targetDefeated: true, targetStatus: 'dead' })] })));
    expect(beats.map(b => b.phase)).toEqual(['attacks', 'attacks', 'attacks', 'attacks', 'defeats']);
    expect(beats[4].statuses).toEqual({ b: { status: 'dead', bleedoutRoundsLeft: 0 } });
  });

  it('labels a wasted attack above the attacker, with no aura or HP change', () => {
    const beats = buildTimeline(payload(
      tick(0, { attacks: [attack('a', 'b', false, 0, 10, { wasted: true, wastedReason: 'out_of_melee_reach', feedText: 'wasted' })] }),
      tick(1),
    ));
    // A short exchange: spotlight, the card saying why (no impact), the line.
    expect(beats.map(b => [b.tick, b.step ?? b.phase])).toEqual([[0, 'lead'], [0, 'announce'], [0, 'log'], [1, 'idle']]);
    expect(beats[1].durationMs).toBe(PLAYBACK_TIMING.wastedMs);
    expect(beats[1].announce).toEqual({ title: 'a → b', outcome: 'out of reach', tone: 'wasted' });
    const seen = attacksOf(beats, 0);
    expect(seen.floats).toEqual([{ combatantId: 'a', text: 'out of reach', kind: 'wasted' }]);
    expect(seen.auras).toEqual([]);
    expect(seen.hp).toBeUndefined();
    expect(seen.feed).toEqual(['— Round 1 Resolution —', 'Tick 1', 'wasted']);
    expect(beats[3].durationMs).toBe(PLAYBACK_TIMING.idleMs);  // a quiet tick: a short beat
  });

  describe('bleedout (3B.5)', () => {
    const downedRow = makePlanningCombatant({ id: 'hero', currentHp: 0, isDefeated: true, status: 'downed', bleedoutRoundsLeft: 2 });

    it('shows a hero going down: damage, then DOWN with the rounds left', () => {
      const beats = buildTimeline({
        ...payload(tick(0, { attacks: [attack('ogre', 'hero', true, 6, 0, { targetDefeated: true, targetStatus: 'downed' })] })),
        updatedCombatants: [downedRow],
      });
      expect(beats.map(b => b.phase)).toEqual(['attacks', 'attacks', 'attacks', 'attacks', 'defeats']);
      expect(attacksOf(beats).floats).toEqual([{ combatantId: 'hero', text: '-6', kind: 'damage' }]);
      expect(beats[4].statuses).toEqual({ hero: { status: 'downed', bleedoutRoundsLeft: 2 } });
      expect(beats[4].floats).toEqual([{ combatantId: 'hero', text: 'DOWN', kind: 'damage' }]);
      expect(beats[4].announce!.outcome).toBe('hero goes down');
    });

    it('labels a finishing blow instead of showing 0 damage', () => {
      const beat = attacksOf(buildTimeline(payload(tick(0, {
        attacks: [attack('ogre', 'hero', true, 0, 0, { targetDefeated: true, targetStatus: 'dead', finishingBlow: true })],
      }))));
      expect(beat.floats).toEqual([{ combatantId: 'hero', text: 'finished', kind: 'damage' }]);
    });

    it('plays stabilizes after the tick\'s attacks, with a teal aura on the saved ally', () => {
      const beats = buildTimeline(payload(tick(0, { effects: [
        makeEffect({ combatantId: 'knight', effectType: 'stabilize', description: 'knight stabilizes hero', targetCombatantId: 'hero' }),
        makeEffect({ combatantId: 'medic', effectType: 'stabilize', description: "medic's stabilize on x fails", targetCombatantId: 'x', wastedReason: 'out_of_melee_reach' }),
        makeEffect({ combatantId: 'scout', effectType: 'defend', description: 'scout holds position' }),
      ] })));
      const effects = phaseOf(beats, 'effects');
      expect(effects.statuses).toEqual({ hero: { status: 'stable', bleedoutRoundsLeft: 0 } });
      expect(effects.auras).toEqual([{ combatantId: 'hero', kind: 'stabilize' }]);
      expect(effects.floats).toEqual([
        { combatantId: 'hero', text: 'stabilized', kind: 'status' },
        { combatantId: 'medic', text: 'out of reach', kind: 'wasted' },
      ]);
      expect(effects.feed).toEqual(['— Round 1 Resolution —', 'knight stabilizes hero', "medic's stabilize on x fails"]);
    });

    it('ends the round with the bleedout countdown', () => {
      const beats = buildTimeline({
        ...payload(tick(0)),
        endOfRound: [
          makeBleedout({ combatantId: 'a', roundsLeft: 1, feedText: 'a is bleeding out — 1 round left' }),
          makeBleedout({ combatantId: 'b', roundsLeft: 0, died: true, feedText: 'b bleeds out' }),
        ],
      });
      // A card for each: "a" bleeding out (1 round left), "b" bled out.
      expect(beats.filter(b => b.step === 'announce').map(b => b.announce!.outcome)).toEqual(['BLEEDING OUT', 'BLED OUT']);
      const last = phaseOf(beats, 'bleedout');
      expect(last.statuses).toEqual({ a: { status: 'downed', bleedoutRoundsLeft: 1 }, b: { status: 'dead', bleedoutRoundsLeft: 0 } });
      expect(last.floats).toEqual([
        { combatantId: 'a', text: 'bleeding: 1', kind: 'status' },
        { combatantId: 'b', text: 'bled out', kind: 'damage' },
      ]);
      expect(last.feed).toEqual(['End of round', 'a is bleeding out — 1 round left', 'b bleeds out']);
    });
  });

  it('floats the ability name over its user as its attack lands (3B.3)', () => {
    const use = makeAbilityUse({ combatantId: 'hero', abilityId: 'power_strike', abilityName: 'Power Strike',
      targetIds: ['ogre'], feedText: 'hero uses Power Strike on ogre' });
    const beats = buildTimeline(payload(tick(0, {
      attacks: [attack('hero', 'ogre', true, 9, 11, { abilityId: 'power_strike', feedText: "hero's Power Strike hits ogre" })],
      abilityUses: [use],
    })));
    const attacks = attacksOf(beats);
    expect(attacks.floats).toEqual([
      { combatantId: 'hero', text: 'Power Strike', kind: 'ability' },
      { combatantId: 'ogre', text: '-9', kind: 'damage' },
    ]);
    expect(beats[1].announce!.title).toBe('hero → ogre · Power Strike');
    // The attack line names the ability; the "uses" line isn't repeated.
    expect(attacks.feed).toEqual(['— Round 1 Resolution —', "hero's Power Strike hits ogre"]);
  });

  it('shows a refused ability (on cooldown) with its own feed line and label (3B.3)', () => {
    const use = makeAbilityUse({ combatantId: 'hero', abilityId: 'power_strike', abilityName: 'Power Strike',
      targetIds: ['ogre'], wastedReason: 'on_cooldown', feedText: "hero can't use Power Strike — still on cooldown" });
    const beats = buildTimeline(payload(tick(0, { abilityUses: [use] })));
    expect(attacksOf(beats).floats).toEqual([{ combatantId: 'hero', text: 'on cooldown', kind: 'wasted' }]);
    expect(attacksOf(beats).feed).toContain("hero can't use Power Strike — still on cooldown");
    expect(beats[1].announce).toEqual({ title: 'hero · Power Strike', outcome: 'on cooldown', tone: 'wasted' });
  });
});

describe('playback timeline: movement abilities (3B.3)', () => {
  const use = (abilityId: string, abilityName: string, targetIds: string[] = []) =>
    makeAbilityUse({ combatantId: 'hero', abilityId, abilityName, targetIds });

  it('shows a Charge as the run starts, names it in the move line, then lands the strike', () => {
    const run = { ...move('hero', [[5, 9], [5, 8], [5, 7], [5, 6]]), abilityId: 'charge' };
    const beats = buildTimeline(payload(tick(0, {
      movements: [run],
      attacks: [attack('hero', 'ogre', true, 7, 13, { abilityId: 'charge', moveBonus: 3, feedText: "hero's Charge hits ogre" })],
      abilityUses: [use('charge', 'Charge', ['ogre'])],
    })));
    expect(beats.map(b => b.step ?? b.phase)).toEqual(['frame', 'frame', 'paths', 'movement', 'movement', 'movement', 'lead', 'announce', 'impact', 'log']);
    const [firstStep] = glides(beats);
    expect(firstStep.floats).toEqual([{ combatantId: 'hero', text: 'Charge', kind: 'ability' }]);
    expect(firstStep.feed).toContain('hero moves to (5, 6) with Charge');
    expect(beats[8].floats).toEqual([{ combatantId: 'ogre', text: '-7', kind: 'damage' }]);  // the name showed with the run
    expect(beats[7].announce!.detail).toBe('7 damage (4 roll + 3 charge)');
  });

  it('plays a Dash as movement only, with no attacks beat', () => {
    const dash = { ...move('hero', [[0, 0], [1, 0], [2, 0], [3, 0]]), abilityId: 'dash' };
    const beats = buildTimeline(payload(tick(0, { movements: [dash], abilityUses: [use('dash', 'Dash')] })));
    expect(beats.every(b => ['frame', 'paths', 'movement'].includes(b.phase))).toBeTrue();
    expect(glides(beats)[0].floats).toEqual([{ combatantId: 'hero', text: 'Dash', kind: 'ability' }]);
  });
});

describe('playback timeline: heals (3B.3)', () => {
  const heal = (healerId: string, targetId: string, extra: Partial<HealResult> = {}): HealResult =>
    makeHeal({ healerId, targetId, amount: 6, targetNewHp: 6, feedText: `${healerId} heals ${targetId}`, ...extra });

  it('plays heals in the attacks beat: a green aura, +n and the netted HP', () => {
    const beats = buildTimeline(payload(tick(0, { heals: [heal('mira', 'hero', { targetNewHp: 9 })] })));
    const attacks = attacksOf(beats);
    expect(attacks.auras).toContain({ combatantId: 'hero', kind: 'heal' });
    expect(attacks.floats).toContain({ combatantId: 'hero', text: '+6', kind: 'heal' });
    expect(attacks.hp).toEqual({ hero: 9 });
    expect(attacks.durationMs).toBe(EXCHANGE_MS);
    expect(attacks.feed).toContain('mira heals hero');
    expect(beats.some(b => b.phase === 'revives')).toBeFalse();
  });

  it('gets a revived combatant back up in its own beat, after the attacks', () => {
    const beats = buildTimeline(payload(tick(0, { heals: [heal('mira', 'hero', { revived: true })] })));
    const phases = beats.map(b => b.phase);
    expect(phases.indexOf('revives')).toBeGreaterThan(phases.indexOf('attacks'));
    const revive = beats.find(b => b.phase === 'revives')!;
    expect(revive.statuses).toEqual({ hero: { status: 'standing', bleedoutRoundsLeft: 0 } });
    expect(revive.floats).toEqual([{ combatantId: 'hero', text: 'UP', kind: 'heal' }]);
  });

  it('labels a wasted heal above the healer, and changes no HP', () => {
    const beats = buildTimeline(payload(tick(0, { heals: [heal('mira', 'hero', { amount: 0, wastedReason: 'out_of_range' })] })));
    const attacks = attacksOf(beats);
    expect(attacks.floats).toEqual([{ combatantId: 'mira', text: 'out of range', kind: 'wasted' }]);
    expect(attacks.hp).toBeUndefined();
    expect(attacks.durationMs).toBe(T.spotlightLeadMs + T.wastedMs + T.betweenMs);
  });
});

describe('playback timeline: conditions (3B.4)', () => {
  const guard = makeConditionResult({
    sourceId: 'g', targetId: 'g', conditionId: 'guarded', conditionName: 'Guarded', abilityId: null, harmful: false, roundsLeft: 0,
    feedText: 'g is Guarded until the end of the round',
  });
  const marked = makeConditionResult({ sourceId: 'k', targetId: 'g', conditionName: 'Marked', feedText: "k's Mark: g is Marked until the end of next round" });

  it('shows Guarded with the first beat of its tick, before anything else happens', () => {
    const beats = buildTimeline(payload(tick(0, {
      movements: [move('k', [[0, 0], [1, 0]])],
      effects: [makeEffect({ combatantId: 'g', effectType: 'defend' })],
      conditions: [guard],
    })));

    const first = beats[0];
    expect(first.phase).toBe('frame');
    expect(first.conditions!['g'].map(c => c.condition.id)).toEqual(['guarded']);
    expect(first.floats).toContain({ combatantId: 'g', text: 'Guarded', kind: 'buff' });
    expect(first.auras).toContain({ combatantId: 'g', kind: 'buff' });
    expect(first.feed).toContain('g is Guarded until the end of the round');
  });

  it('shows a blocked action on the first beat of its tick: ⛔ and the feed line (3B.4 PR 3)', () => {
    const beats = buildTimeline(payload(
      tick(0, { attacks: [attack('a', 'g', true, 2)] }),
      tick(1, { blocked: [makeBlocked({ combatantId: 'g', feedText: 'g is Stunned and can\'t act' })] }),
    ));

    const first = beats.find(b => b.tick === 1)!;
    expect(first.phase).toBe('idle');
    expect(first.floats).toContain({ combatantId: 'g', text: '⛔ STUNNED', kind: 'debuff' });
    expect(first.auras).toContain({ combatantId: 'g', kind: 'debuff' });
    expect(first.feed).toEqual(['Tick 2', 'g is Stunned and can\'t act']);
  });

  it('plays ability conditions in the effects beat, with the definition from the caster\'s loadout', () => {
    const kestrel = makePlanningCombatant({
      id: 'k', abilities: [makeAbility({ id: 'mark', appliesConditions: [makeAbilityCondition({ condition: { id: 'marked', name: 'Marked', description: 'Takes 2 more.' } })] })],
    });
    const p = makePayload({
      ticks: [tick(0, { abilityUses: [makeAbilityUse({ combatantId: 'k', abilityId: 'mark', abilityName: 'Mark' })], conditions: [marked] })],
      updatedCombatants: [kestrel],
    });

    const effects = phaseOf(buildTimeline(p), 'effects');
    const shown = effects.conditions!['g'];
    expect(shown.map(c => [c.condition.id, c.condition.description, c.roundsLeft, c.sourceId])).toEqual([['marked', 'Takes 2 more.', 1, 'k']]);
    expect(effects.floats).toEqual([{ combatantId: 'g', text: 'Marked', kind: 'debuff' }]);
    expect(effects.auras).toEqual([{ combatantId: 'g', kind: 'debuff' }]);
    expect(effects.feed).toContain("k's Mark: g is Marked until the end of next round");
  });

  it('keeps conditions from before the round and refreshes in place', () => {
    const before = { g: [makeActiveCondition({ condition: { id: 'blessed', name: 'Blessed', harmful: false }, roundsLeft: 1 }), makeActiveCondition({ roundsLeft: 0 })] };
    const refreshed = makeConditionResult({ targetId: 'g', result: 'refreshed', roundsLeft: 2 });

    const effects = phaseOf(buildTimeline(payload(tick(0, { conditions: [refreshed] })), PLAYBACK_TIMING, before), 'effects');

    expect(effects.conditions!['g'].map(c => [c.condition.id, c.roundsLeft])).toEqual([['blessed', 1], ['marked', 2]]);
  });

  it('a miss shows no extra label; another waste says why above the user; a resist floats RESISTED', () => {
    const beats = buildTimeline(payload(tick(0, { conditions: [
      makeConditionResult({ result: 'wasted', wastedReason: 'missed', roundsLeft: 0 }),
      makeConditionResult({ sourceId: 'k', result: 'wasted', wastedReason: 'out_of_range', roundsLeft: 0 }),
      makeConditionResult({ targetId: 'z', result: 'resisted', roundsLeft: 0 }),
    ] })));
    const effects = phaseOf(beats, 'effects');

    expect(effects.floats).toEqual([
      { combatantId: 'k', text: 'out of range', kind: 'wasted' },
      { combatantId: 'z', text: 'RESISTED', kind: 'miss' },
    ]);
    expect(effects.conditions).toBeUndefined();
  });

  it("plays each ability's conditions as one exchange on all its targets, after the attacks", () => {
    const cry = (target: string) => makeConditionResult({ sourceId: 'z', targetId: target, conditionName: 'Blessed', harmful: false, abilityId: 'battle_cry', feedText: `${target} is Blessed` });
    const beats = buildTimeline(payload(tick(0, {
      conditions: [cry('m'), cry('k')],
      abilityUses: [makeAbilityUse({ combatantId: 'z', abilityId: 'battle_cry', abilityName: 'Battle Cry' })],
    })));
    expect(beats.map(b => b.step)).toEqual(['lead', 'announce', 'impact', 'log']);
    expect(beats[0].spotlight).toEqual({ lit: ['z', 'm', 'k'], actor: 'z', targets: ['m', 'k'], helps: true });  // green rings: it helps them
    expect(beats[1].announce!.title).toBe('z · Battle Cry');
    expect(Object.keys(beats[2].conditions!)).toEqual(['m', 'k']);
    expect(beats[3].feed).toEqual(['m is Blessed', 'k is Blessed']);
    expect(beats[3].acted).toEqual(['z']);
  });

  it('lights the enemies a Call Out reports, without a ring', () => {
    const beats = buildTimeline(payload(tick(0, { callOuts: [makeCallOut({ callerId: 'k' })] })));
    expect(beats[0].spotlight).toEqual({ lit: ['k', 'b'], actor: 'k' });
  });

  it('clears the conditions of someone who falls', () => {
    const before = { b: [makeActiveCondition()] };
    const beats = buildTimeline(payload(tick(0, {
      attacks: [attack('a', 'b', true, 9, 0, { targetDefeated: true, targetStatus: 'dead' })],
    })), PLAYBACK_TIMING, before);

    expect(beats.find(b => b.phase === 'defeats')!.conditions).toEqual({ b: [] });
  });

  it('ends with an expiries beat that drops what ran out and lands on the server\'s lists', () => {
    const p = makePayload({
      ticks: [tick(0)],
      expiredConditions: [makeExpiredCondition({ combatantId: 'g', conditionName: 'Marked', feedText: 'g is no longer Marked' })],
      updatedCombatants: [makePlanningCombatant({ id: 'g', conditions: [makeActiveCondition({ condition: { id: 'blessed' }, roundsLeft: 0 })] })],
    });

    const beats = buildTimeline(p);
    const last = beats.find(b => b.phase === 'expiries')!;
    expect(last.feed).toEqual(['End of round', 'g is no longer Marked']);
    expect(last.conditions!['g'].map(c => c.condition.id)).toEqual(['blessed']);
    expect(last.durationMs).toBe(PLAYBACK_TIMING.expiryMs);
  });

  describe('periodic effects at the end of the round (3B.4 PR 2)', () => {
    it('plays periodic damage and healing first, then bleedout, then expiries', () => {
      const p = makePayload({
        ticks: [tick(0)],
        periodic: [
          makePeriodic({ combatantId: 'g', amount: 3, newHp: 4, feedText: 'g takes 3 damage from Burning (HP: 7 → 4)' }),
          makePeriodic({ combatantId: 'm', conditionId: 'regenerating', conditionName: 'Regenerating', harmful: false, tags: [],
            kind: 'heal', amount: 2, newHp: 9, feedText: 'm heals 2 from Regenerating (HP: 7 → 9)' }),
        ],
        endOfRound: [makeBleedout({ combatantId: 'h', roundsLeft: 1, feedText: 'h is bleeding out — 1 round left' })],
        expiredConditions: [makeExpiredCondition({ combatantId: 'g', feedText: 'g is no longer Burning' })],
      });

      const beats = buildTimeline(p, PLAYBACK_TIMING, {}, undefined, { g: 7, m: 7 });
      // A card for each combatant's periodic effects, one for each bleedout, then one for what wears off.
      expect(beats.filter(b => b.step === 'announce' || b.phase === 'expiries').map(b => [b.phase, b.announce!.title]))
        .toEqual([['periodic', 'g · Burning'], ['periodic', 'm · Regenerating'], ['bleedout', 'h'], ['expiries', 'End of round']]);
      const periodic = phaseOf(beats, 'periodic');
      expect(periodic.floats).toEqual([
        { combatantId: 'g', text: '🔥-3', kind: 'periodic' },
        { combatantId: 'm', text: '+2', kind: 'heal' },
      ]);
      expect(periodic.auras).toEqual([{ combatantId: 'g', kind: 'hurt' }, { combatantId: 'm', kind: 'heal' }]);
      expect(periodic.hp).toEqual({ g: 4, m: 9 });
      expect(beats.find(b => b.phase === 'periodic' && b.step === 'announce')!.announce!.outcome).toBe('-3 HP');
      // One "End of round" heading, before the first end-of-round line.
      expect(periodic.feed).toEqual(['End of round', 'g takes 3 damage from Burning (HP: 7 → 4)', 'm heals 2 from Regenerating (HP: 7 → 9)']);
      expect(phaseOf(beats, 'bleedout').feed).toEqual(['h is bleeding out — 1 round left']);
      const expiries = beats.find(b => b.phase === 'expiries')!;
      expect(expiries.feed).toEqual(['g is no longer Burning']);
      expect(expiries.durationMs).toBe(T.expiryMs);
    });

    it('drops anyone it downs or kills in a defeats beat, clearing their conditions', () => {
      const before = { hero: [makeActiveCondition({ condition: { id: 'burning' } })], g: [makeActiveCondition({ condition: { id: 'poisoned' } })] };
      const p = makePayload({
        ticks: [tick(0)],
        updatedCombatants: [makePlanningCombatant({ id: 'hero', currentHp: 0, isDefeated: true, status: 'downed', bleedoutRoundsLeft: 2 })],
        periodic: [
          makePeriodic({ combatantId: 'hero', newHp: 0, status: 'downed', fell: true }),
          makePeriodic({ combatantId: 'g', conditionId: 'poisoned', tags: ['poison'], amount: 2, newHp: 0, status: 'dead', fell: true }),
        ],
      });

      const beats = buildTimeline(p, PLAYBACK_TIMING, before);
      expect(phaseOf(beats, 'periodic').floats![1].text).toBe('☠-2');
      const fall = beats[beats.length - 1];
      expect(fall.phase).toBe('defeats');
      expect(fall.announce!.outcome).toMatch(/fall$/);
      expect(fall.statuses).toEqual({ hero: { status: 'downed', bleedoutRoundsLeft: 2 }, g: { status: 'dead', bleedoutRoundsLeft: 0 } });
      expect(fall.floats).toEqual([{ combatantId: 'hero', text: 'DOWN', kind: 'damage' }]);
      expect(fall.conditions).toEqual({ hero: [], g: [] });
    });

    it('icons follow the tags', () => {
      expect(periodicIcon(['flame'])).toBe('🔥');
      expect(periodicIcon(['poison'])).toBe('☠');
      expect(periodicIcon([])).toBe('');
    });
  });

  describe('reactions (3B.6)', () => {
    it('plays an opportunity attack as an exchange while the walk waits at the step it fired on', () => {
      const beats = buildTimeline(payload(tick(0, {
        movements: [move('a', [[5, 5], [4, 5], [3, 5]])],
        reactions: [makeReaction({ reactorId: 'g', triggerId: 'a', step: 1 })],
      }), ), PLAYBACK_TIMING);

      expect(beats.map(b => b.step ?? b.phase)).toEqual(['frame', 'frame', 'paths', 'movement', 'lead', 'announce', 'impact', 'log', 'movement']);
      const [first, second] = glides(beats);
      expect(first.durationMs).toBe(first.moveMs!);   // the walk isn't held: the exchange is
      expect(first.feed).toEqual(['a moves to (3, 5)']);
      const reaction = phaseOf(beats, 'reaction');
      expect(beats[4].spotlight).toEqual({ lit: ['g', 'a'], actor: 'g', targets: ['a'] });
      expect(beats[5].announce!.title).toBe('g → a · Opportunity attack');
      expect(reaction.auras).toEqual([{ combatantId: 'g', kind: 'lunge' }, { combatantId: 'a', kind: 'hurt' }]);
      expect(reaction.floats).toEqual([
        { combatantId: 'g', text: 'OPPORTUNITY', kind: 'reaction' },
        { combatantId: 'a', text: '⚔ -3', kind: 'damage' },
      ]);
      expect(reaction.hp).toEqual({ a: 7 });
      expect(reaction.feed).toEqual(["g's opportunity attack on a hits for 3 damage (HP: 10 → 7)"]);
      expect(second.auras).toBeUndefined();
      expect(second.easing).toEqual({ a: 'in-out' });  // sets off again
    });

    it('shows MISS over the mover for a miss', () => {
      const beat = phaseOf(buildTimeline(payload(tick(0, {
        movements: [move('a', [[5, 5], [4, 5]])],
        reactions: [makeReaction({ reactorId: 'g', triggerId: 'a', attack: makeAttack({ attackerId: 'g', targetId: 'a', hit: false }) })],
      }))), 'reaction');
      expect(beat.floats).toContain({ combatantId: 'a', text: 'MISS', kind: 'miss' });
      expect(beat.hp).toEqual({ a: 10 });  // unchanged, as for any miss
    });

    it('stops a mover dropped mid-path where it fell, with DOWN and "falls at" after the reaction line', () => {
      const fell = makeMove({ combatantId: 'a', path: [{ x: 5, y: 5 }, { x: 4, y: 5 }], stopReason: 'fell' });
      const beats = buildTimeline(makePayload({
        ticks: [tick(0, {
          movements: [fell, move('b', [[0, 0], [1, 0], [2, 0]])],
          reactions: [makeReaction({
            reactorId: 'g', triggerId: 'a', feedText: 'g hits a — goes down!',
            attack: makeAttack({ attackerId: 'g', targetId: 'a', hit: true, damage: 5, targetNewHp: 0, targetDefeated: true, targetStatus: 'downed' }),
          })],
        })],
        updatedCombatants: [makePlanningCombatant({ id: 'a', status: 'downed', bleedoutRoundsLeft: 2, isDefeated: true })],
      }));

      const [first, second] = glides(beats);
      expect(first.positions).toEqual({ a: { x: 4, y: 5 }, b: { x: 1, y: 0 } });
      const reaction = phaseOf(beats, 'reaction');
      // It falls right there, as the reaction lands (not with the tick's other fallen).
      expect(beats.find(b => b.phase === 'reaction' && b.step === 'impact')!.statuses).toEqual({ a: { status: 'downed', bleedoutRoundsLeft: 2 } });
      expect(reaction.floats).toContain({ combatantId: 'a', text: 'DOWN', kind: 'damage' });
      expect(first.feed).toEqual(['b moves to (2, 0)']);
      expect(reaction.feed).toEqual(['g hits a — goes down!', 'a falls at (4, 5)']);
      expect(second.positions).toEqual({ b: { x: 2, y: 0 } }); // the fallen mover takes no more steps
    });

    it('plays the step a mover fell on even when its body went back to the last free cell (SPRINT_3M B2)', () => {
      // Dropped stepping onto an ally's cell: the path stops at the start, but the reaction fired at step 1.
      const fell = makeMove({ combatantId: 'a', path: [{ x: 5, y: 5 }], stopReason: 'fell' });
      const beats = buildTimeline(makePayload({
        ticks: [tick(0, {
          movements: [fell],
          reactions: [makeReaction({
            reactorId: 'g', triggerId: 'a', step: 1, feedText: 'g hits a — goes down!',
            attack: makeAttack({ attackerId: 'g', targetId: 'a', hit: true, damage: 5, targetNewHp: 0, targetDefeated: true, targetStatus: 'downed' }),
          })],
        })],
        updatedCombatants: [makePlanningCombatant({ id: 'a', status: 'downed', bleedoutRoundsLeft: 2, isDefeated: true })],
      }));

      expect(beats[0].phase).toBe('movement');
      expect(beats[0].positions).toEqual({});
      const reaction = phaseOf(beats, 'reaction');
      expect(reaction.floats).toContain({ combatantId: 'a', text: 'DOWN', kind: 'damage' });
      expect(beats[0].feed).toEqual(['— Round 1 Resolution —']);
      expect(reaction.feed).toEqual(['g hits a — goes down!', 'a falls at (5, 5)']);
    });

    it('says "disengages to" for a Disengage', () => {
      const [beat] = glides(buildTimeline(payload(tick(0, {
        movements: [makeMove({ combatantId: 'a', path: [{ x: 5, y: 5 }, { x: 4, y: 5 }], disengaging: true })],
      }))));
      expect(beat.feed).toContain('a disengages to (4, 5)');
    });
  });

  describe('prepared reactions (3B.6 PR 2)', () => {
    it('puts the 👁 badge on with the first beat of the watcher\'s tick, with the "prepares" line', () => {
      const [beat] = buildTimeline(payload(tick(0, { watching: [makeWatching({ combatantId: 'w' })] })));
      expect(beat.phase).toBe('idle');
      expect(beat.watching).toEqual({ w: 'Brace' });
      expect(beat.floats).toContain({ combatantId: 'w', text: '👁 Brace', kind: 'status' });
      expect(beat.feed).toContain('w prepares Brace');
    });

    it('labels a prepared reaction with its name and takes the badge off when it fires', () => {
      const beats = buildTimeline(payload(
        tick(0, { watching: [makeWatching({ combatantId: 'w' })] }),
        tick(1, {
          movements: [move('g', [[8, 5], [7, 5], [6, 5]])],
          reactions: [makeReaction({ reactorId: 'w', triggerId: 'g', kind: 'prepared', abilityId: 'brace', abilityName: 'Brace', step: 2,
            feedText: "w's Brace hits g for 6 damage (HP: 10 → 4)" })],
        }),
      ));
      const fired = phaseOf(beats, 'reaction', 1);
      expect(fired.floats).toContain({ combatantId: 'w', text: '⚡ BRACE', kind: 'reaction' });
      expect(fired.watching).toEqual({ w: null });
      expect(fired.feed).toContain("w's Brace hits g for 6 damage (HP: 10 → 4)");
      expect(beats.find(b => b.tick === 1 && b.step === 'announce')!.announce!.title).toBe('w → g · Brace');
    });

    it('cues a Parry on the attacks beat: shield aura, its name, the line first, and the badge off (3B.6 PR 3)', () => {
      const parry = makeReaction({ reactorId: 'k', triggerId: 'g', kind: 'prepared', abilityId: 'parry', abilityName: 'Parry', step: 0,
        attack: null, feedText: 'k parries (+4 Dodge)' });
      const beat = attacksOf(buildTimeline(payload(tick(0, {
        watching: [makeWatching({ combatantId: 'k', abilityName: 'Parry' })],
        movements: [move('x', [[0, 0], [1, 0]])],
        reactions: [parry],
        attacks: [attack('g', 'k', false)],
      }))));
      expect(beat.auras).toContain({ combatantId: 'k', kind: 'buff' });
      expect(beat.floats).toContain({ combatantId: 'k', text: '⚡ PARRY', kind: 'reaction' });
      expect(beat.floats).toContain({ combatantId: 'k', text: 'MISS', kind: 'miss' });
      expect(beat.watching).toEqual({ k: null });
      expect(beat.feed).toEqual(['k parries (+4 Dodge)', 'g → k']);
    });

    it('cues an Intercept on the interceptor, who takes the hit (3B.6 PR 3)', () => {
      const intercept = makeReaction({ reactorId: 'b', triggerId: 'g', kind: 'prepared', abilityId: 'intercept', abilityName: 'Intercept',
        step: 0, attack: null, feedText: "b intercepts g's attack on m" });
      const beat = attacksOf(buildTimeline(payload(tick(0, {
        reactions: [intercept],
        attacks: [attack('g', 'b', true, 5, 15, { interceptedFromId: 'm' })],
      }))));
      expect(beat.floats).toContain({ combatantId: 'b', text: '⚡ INTERCEPT', kind: 'reaction' });
      expect(beat.floats).toContain({ combatantId: 'b', text: '-5', kind: 'damage' });
      expect(beat.auras).not.toContain({ combatantId: 'b', kind: 'buff' });
      expect(beat.hp).toEqual({ b: 15 });
      expect(beat.feed).toEqual(['— Round 1 Resolution —', "b intercepts g's attack on m", 'g → b']);
    });

    it('ends with an unused note that takes the badge off', () => {
      const beats = buildTimeline(makePayload({
        ticks: [tick(0, { watching: [makeWatching({ combatantId: 'w', abilityName: 'Overwatch' })] })],
        unusedReactions: [makeUnusedReaction({ combatantId: 'w', abilityName: 'Overwatch' })],
      }));
      const last = beats[beats.length - 1];
      expect(last.phase).toBe('unused');
      expect(last.watching).toEqual({ w: null });
      expect(last.floats).toEqual([{ combatantId: 'w', text: '👁 unused', kind: 'status' }]);
      expect(last.feed).toEqual(['End of round', "w's Overwatch goes unused"]);
    });
  });
});

describe('playback timeline: camera focus (SPRINT_3M M4)', () => {
  it('focuses each movement step on its movers, and an attacks beat on attackers and targets', () => {
    const beats = buildTimeline(payload(
      tick(0, { movements: [move('a', [[0, 0], [1, 0], [2, 0]]), move('b', [[5, 5], [5, 4]])] }),
      tick(1, { attacks: [attack('a', 'c', true, 3, 7)] }),
    ));

    // The exchange keeps its pair in view from the spotlight to the impact; its log beat lets go.
    expect(beats.filter(b => b.phase !== 'frame' && b.phase !== 'paths').map(b => b.focus))
      .toEqual([['a', 'b'], ['a'], ['a', 'c'], ['a', 'c'], ['a', 'c'], undefined]);
  });

  it('focuses a reaction on the reactor as well as the mover', () => {
    const beats = buildTimeline(payload(tick(0, {
      movements: [move('hero', [[3, 3], [4, 3]])],
      reactions: [makeReaction({ reactorId: 'goblin', triggerId: 'hero', step: 1,
        attack: makeAttack({ attackerId: 'goblin', targetId: 'hero', hit: true, damage: 2, targetNewHp: 8 }) })],
    })));

    // The step: the mover; the reaction's exchange: the reactor and the mover.
    expect(glides(beats)[0].focus).toEqual(['hero']);
    expect(beats.find(b => b.phase === 'reaction')!.focus).toEqual(['goblin', 'hero']);
  });

  it('leaves out focus on a beat that involves no one (a quiet tick)', () => {
    const beats = buildTimeline(payload(tick(0)));
    expect(beats.map(b => b.phase)).toEqual(['idle']);
    expect(beats[0].focus).toBeUndefined();
  });
});

describe('playback timeline: fog of war (3C PR 2)', () => {
  const fog = { allies: new Set(['me']), shownAtStart: new Set(['me', 'gob']) };
  const fogged = (...ticks: TickResult[]): ResolutionPayload => makePayload({ ticks, fogged: true });

  it('shows a fogged mover only at the steps it was seen, and hides it when it walks out of sight', () => {
    // The goblin walks 3 cells; the viewer sees steps 0–1 and then loses it.
    const m = makeMove({ combatantId: 'gob', path: [{ x: 0, y: 5 }, { x: 1, y: 5 }], pathSteps: [0, 1], finalPosition: null });
    const beats = buildTimeline(fogged(tick(0, { movements: [m, move('me', [[9, 9], [9, 8], [9, 7], [9, 6]])] })),
      PLAYBACK_TIMING, {}, fog);
    const moves = beats.filter(b => b.phase === 'movement');
    expect(moves.length).toBe(3);
    expect(moves[0].positions!['gob']).toEqual({ x: 1, y: 5 });
    expect(moves[0].visible).toBeUndefined();
    expect(moves[1].positions!['gob']).toBeUndefined();
    expect(moves[1].visible).toEqual({ gob: false });
  });

  it("draws and frames only walks the viewer sees whole: not an enemy's that leaves or enters sight", () => {
    const leaves = makeMove({ combatantId: 'gob', path: [{ x: 0, y: 5 }, { x: 1, y: 5 }], pathSteps: [0, 1], finalPosition: null });
    const enters = makeMove({ combatantId: 'new', path: [{ x: 4, y: 4 }, { x: 5, y: 4 }], pathSteps: [2, 3], finalPosition: { x: 5, y: 4 } });
    const beats = buildTimeline(fogged(tick(0, { movements: [leaves, enters, move('me', [[9, 9], [9, 8]])] })),
      PLAYBACK_TIMING, {}, fog);
    expect(beats.find(b => b.phase === 'paths')!.paths).toEqual({ me: [{ x: 9, y: 9 }, { x: 9, y: 8 }] });
    expect(beats.find(b => b.frame)!.frame).toEqual([{ x: 9, y: 9 }, { x: 9, y: 8 }]);
  });

  it('brings an enemy that walks into view onto the board at the step it was first seen', () => {
    const m = makeMove({ combatantId: 'new', path: [{ x: 4, y: 4 }, { x: 5, y: 4 }], pathSteps: [2, 3], finalPosition: { x: 5, y: 4 } });
    const beats = buildTimeline(fogged(tick(0, { movements: [m] })), PLAYBACK_TIMING, {}, fog);
    const moves = beats.filter(b => b.phase === 'movement');
    expect(moves.map(b => b.positions?.['new'])).toEqual([undefined, { x: 4, y: 4 }, { x: 5, y: 4 }]);
    // The goblin the tick says nothing about goes out of sight; the newcomer appears at step 2.
    expect(moves[0].visible).toEqual({ gob: false });
    expect(moves[1].visible).toEqual({ new: true });
  });

  it('shows a still enemy from its sighting: in view from the step the viewer walked to see it', () => {
    const sighting = { combatantId: 'far', combatantName: 'Far', position: { x: 9, y: 0 }, steps: [2], seenAfterMovement: true };
    const beats = buildTimeline(fogged(tick(0, {
      movements: [move('me', [[0, 0], [0, 1], [0, 2]])], sightings: [sighting, { ...sighting, combatantId: 'gob', steps: [1, 2] }],
    })), PLAYBACK_TIMING, {}, fog);
    const moves = beats.filter(b => b.phase === 'movement');
    expect(moves[0].visible).toBeUndefined();
    expect(moves[1].visible).toEqual({ far: true });
  });

  it('says an unseen attacker hit from the fog, with an edge flash; a shot into the fog shows only hit or miss', () => {
    const fromFog = attack('gob', 'me', true, 4, 8, { attackerId: null, attackerName: null });
    const intoFog = attack('me', 'gob', false, 0, 0, { targetId: null, targetName: null });
    const beats = buildTimeline(fogged(tick(0, { attacks: [fromFog, intoFog] })), PLAYBACK_TIMING, {}, fog);
    const hits = attacksOf(beats);
    expect(hits.floats).toContain(jasmine.objectContaining({ combatantId: 'me', text: '⚔ -4 from the fog' }));
    expect(hits.auras).toContain(jasmine.objectContaining({ combatantId: 'me', kind: 'fog' }));
    expect(hits.floats).toContain(jasmine.objectContaining({ combatantId: 'me', text: '🌫 miss' }));
    expect(hits.hp).toEqual({ me: 8 });
  });

  it('ignores sight unless the payload is a fogged copy', () => {
    const m = makeMove({ combatantId: 'gob', path: [{ x: 0, y: 5 }, { x: 1, y: 5 }] });
    const beats = buildTimeline(payload(tick(0, { movements: [m] })), PLAYBACK_TIMING, {}, fog);
    expect(beats.some(b => b.visible)).toBeFalse();
  });

  it('leaves a mover first seen mid-way where the board had it, and ends where the end-of-round rows say', () => {
    const m = makeMove({ combatantId: 'gob', path: [{ x: 3, y: 3 }], pathSteps: [4], finalPosition: { x: 3, y: 3 } });
    expect(positionsBeforeResolution({ gob: { x: 0, y: 0 } }, [tick(0, { movements: [m] })])).toEqual({ gob: { x: 0, y: 0 } });
    expect(positionsAfterResolution({}, [], [makePlanningCombatant({ id: 'still', position: { x: 7, y: 7 } })]))
      .toEqual({ still: { x: 7, y: 7 } });
  });

  describe('stamina rules (SPRINT_STAMINA_PROTOTYPE P6)', () => {
    const round = (over = {}) => makePayload({ ticks: [tick(0, {
      attacks: [
        attack('g', 'b', false, 1, 9, { defended: 'blocked', staminaDamage: 1 }),
        attack('o', 'b', false, 0, 9, { defended: 'dodged', staminaDamage: 2 }),
        attack('b', 'g', true, 3, 7, { staminaDamage: 2 }),
      ],
      stamina: [
        makeStaminaChange({ combatantId: 'b', before: 8, stamina: 2 }),
        makeStaminaChange({ combatantId: 'g', before: 4, stamina: -1, winded: true, feedText: 'g is Winded' }),
        makeStaminaChange({ combatantId: 'x', before: 9, stamina: 7 }), // a Dash: no exchange
      ],
    })], ...over });

    it('says BLOCKED and DODGED instead of MISS, and takes a blocked hit off the HP', () => {
      const shown = attacksOf(buildTimeline(round(), T, {}, undefined, { b: 10, g: 10 }));
      expect(shown.floats!.map(f => f.text)).toEqual(jasmine.arrayContaining(['BLOCKED -1', 'DODGED']));
      expect(shown.floats!.some(f => f.text === 'MISS')).toBeFalse();
      expect(shown.hp).toEqual({ b: 9, g: 7 });
    });

    it('runs stamina down exchange by exchange and ends on the server\'s numbers', () => {
      const beats = buildTimeline(round());
      const steps = (id: string) => beats.flatMap(b => b.stamina && id in b.stamina ? [b.stamina[id]] : []);
      expect(steps('b')).toEqual([7, 5, 2]); // blocks, dodges, then pays 3 for its own attack
      expect(steps('g')).toEqual([1, -1]); // pays for its attack, then is hit
      expect(steps('x')).toEqual([7]);
    });

    it('shows WINDED with the blow that did it, and its line after that blow\'s', () => {
      const beats = buildTimeline(round());
      const at = beats.findIndex(b => b.floats?.some(f => f.text === 'WINDED'));
      expect(beats[at].step).toBe('impact');
      expect(beats[at + 1].feed).toEqual(['b → g', 'g is Winded']);
    });

    it('shows Hold Fast before anyone moves, and runs the blows down from there (PR 3)', () => {
      const beats = buildTimeline(makePayload({ ticks: [tick(0, {
        movements: [move('g', [[3, 3], [3, 4]])],
        abilityUses: [makeAbilityUse({ combatantId: 'b', abilityId: 'hold_fast', abilityName: 'Hold Fast', staminaRestored: 4, feedText: 'b holds fast' })],
        attacks: [
          attack('g', 'b', false, 1, 9, { defended: 'blocked', staminaDamage: 1 }),
          attack('o', 'b', false, 1, 8, { defended: 'blocked', staminaDamage: 1 }),
        ],
        stamina: [makeStaminaChange({ combatantId: 'b', before: -2, stamina: 0 })],
      })] }));
      expect(beats[0].feed).toContain('b holds fast');
      expect(beats[0].floats).toEqual([{ combatantId: 'b', text: 'Hold Fast +4 stamina', kind: 'stamina' }]);
      expect(beats.flatMap(b => b.stamina && 'b' in b.stamina ? [b.stamina['b']] : [])).toEqual([2, 1, 0]);
      expect(beats.flatMap(b => b.floats ?? []).filter(f => f.text.startsWith('Hold Fast')).length).toBe(1);
    });

    it('gives stamina back on the closing beat, under End of round', () => {
      const beats = buildTimeline(round({
        staminaRecovered: [{ combatantId: 'b', combatantName: 'b', amount: 4, stamina: 6, feedText: 'b recovers 4 stamina' }],
      }));
      const last = beats[beats.length - 1];
      expect(last.feed).toEqual(['End of round', 'b recovers 4 stamina']);
      expect(last.stamina).toEqual({ b: 6 });
    });
  });
});
