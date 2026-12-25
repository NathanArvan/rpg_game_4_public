import { AttackResult, CombatantQueueDto, HealResult, MovementResult, QueuedActionDto, ResolutionPayload, TickResult } from '../../../contracts/hub-contracts.generated';
import {
  makeAbilityUse, makeAttack, makeBlocked, makeCallOut, makeEscape, makeConditionResult, makeEffect, makeHeal, makeMove, makePayload, makePlanningCombatant, makeQueue, makeQueuedAction, makeReaction, makeRoll, makeTick, makeUnusedReaction, makeWatching,
} from '../../../testing/builders';
import { attackDetail, buildLanes, healDetail } from './round-lanes';

const q = (id: string, maxAp: number, ...actions: [string, number, string?][]): CombatantQueueDto => makeQueue({
  combatantId: id, maxAp,
  actions: actions.map(([type, apCost, target]) => makeQueuedAction({
    type, apCost,
    targetCombatantId: type.endsWith('attack') || type === 'stabilize' ? target ?? null : null,
    targetCell: type === 'move' ? { x: 1, y: 0 } : null,
  })),
});

/** A queue of one ability. */
const abilityQueue = (id: string, maxAp: number, apCost: number, abilityId: string, extra: Partial<QueuedActionDto> = {}): CombatantQueueDto =>
  makeQueue({ combatantId: id, maxAp, actions: [makeQueuedAction({ type: 'ability', apCost, abilityId, ...extra })] });

const attack = (attackerId: string, targetId: string, extra: Partial<AttackResult> = {}): AttackResult => makeAttack({
  attackerId, targetId, hit: true, damage: 4, targetNewHp: 6, roll: makeRoll({ d20: 13, accuracy: 3, targetDodge: 12 }), ...extra,
});

const tick = (tickIndex: number, parts: Partial<TickResult> = {}): TickResult => makeTick({ tickIndex, ...parts });

const payload = (queues: CombatantQueueDto[], ...ticks: TickResult[]): ResolutionPayload => makePayload({ queues, ticks });

describe('buildLanes', () => {
  it('shows a Call Out (3C PR 3) with what it reported', () => {
    const lanes = buildLanes(payload([q('k', 4, ['call_out', 1])],
      tick(0, { callOuts: [makeCallOut({ callerId: 'k', feedText: 'k calls out: no enemies in sight' })] })));
    expect(lanes[0].slots[0]).toEqual(jasmine.objectContaining({ kind: 'call_out', icon: '📣', label: 'Call Out (1 AP)' }));
    expect(lanes[0].slots[0].detail).toBe('k calls out: no enemies in sight.');
  });

  it('shows an Escape: gone, or why not (H2.2)', () => {
    const lanes = buildLanes(payload([q('g', 4, ['escape', 1]), q('b', 4, ['escape', 1])], tick(0, { escapes: [
      makeEscape({ combatantId: 'g', feedText: 'g escapes off the map' }),
      makeEscape({ combatantId: 'b', wastedReason: 'fell', feedText: "b can't escape — knocked down first" }),
    ] })));
    expect(lanes[0].slots[0]).toEqual(jasmine.objectContaining({ icon: '🏃', outcome: 'escaped', label: 'Escape (1 AP)', detail: 'g escapes off the map.' }));
    expect(lanes[1].slots[0]).toEqual(jasmine.objectContaining({ outcome: 'wasted', detail: "b can't escape — knocked down first." }));
  });

  it('puts action i of every queue in column i: both first attacks, then both second attacks', () => {
    // Two 4-AP combatants trade two melee attacks each.
    const lanes = buildLanes(payload(
      [q('A', 4, ['melee_attack', 2, 'B'], ['melee_attack', 2, 'B']), q('B', 4, ['melee_attack', 2, 'A'], ['melee_attack', 2, 'A'])],
      tick(0, { attacks: [attack('A', 'B'), attack('B', 'A', { hit: false, damage: 0, targetNewHp: 10 })] }),
      tick(1, { attacks: [attack('A', 'B', { targetNewHp: 2 }), attack('B', 'A')] }),
    ));

    expect(lanes.map(l => l.slots.map(s => `${s.kind}:${s.outcome}`))).toEqual([
      ['melee_attack:hit', 'melee_attack:hit'],
      ['melee_attack:miss', 'melee_attack:hit'],
    ]);
    expect(lanes[0].apSpent).toBe(4);
    expect(lanes[0].slots[0].label).toBe('Melee attack on B (2 AP)');
    expect(lanes[0].slots[0].detail).toBe('A → B: rolled 13 + 3 = 16 vs dodge 12, hit for 4 (B now 6 HP).');
    expect(lanes[1].slots[0].detail).toBe('B → A: rolled 13 + 3 = 16 vs dodge 12, miss.');
  });

  it('shows a cheap action and an expensive one each taking one tick', () => {
    // A: move (1) + melee (2); B: melee (2) + melee (2). A's attack lands in tick 2, alongside B's second.
    const lanes = buildLanes(payload(
      [q('A', 4, ['move', 1], ['melee_attack', 2, 'B']), q('B', 4, ['melee_attack', 2, 'A'], ['melee_attack', 2, 'A'])],
      tick(0, {
        movements: [makeMove({ combatantId: 'A', path: [{ x: 0, y: 0 }, { x: 1, y: 0 }] })],
        attacks: [attack('B', 'A')],
      }),
      tick(1, { attacks: [attack('A', 'B'), attack('B', 'A')] }),
    ));

    expect(lanes[0].slots.map(s => [s.kind, s.apCost])).toEqual([['move', 1], ['melee_attack', 2]]);
    expect(lanes[0].slots[0].detail).toBe('A moves 1 cell to (1, 0).');
    expect(lanes[0].apSpent).toBe(3);
  });

  it('marks blocked moves, wasted attacks and defends', () => {
    const lanes = buildLanes(payload(
      [q('A', 4, ['move', 1]), q('B', 4, ['melee_attack', 2, 'C']), q('C', 4, ['defend', 1])],
      tick(0, {
        movements: [makeMove({ combatantId: 'A', path: [{ x: 0, y: 0 }], wasBlocked: true, blockedByCombatantId: 'C' })],
        attacks: [attack('B', 'C', { wasted: true, hit: false, roll: null, wastedReason: 'out_of_melee_reach' })],
        effects: [makeEffect({ combatantId: 'C', effectType: 'defend' })],
        conditions: [makeConditionResult({ sourceId: 'C', targetId: 'C', conditionId: 'guarded', conditionName: 'Guarded', abilityId: null, harmful: false, roundsLeft: 0 })],
      }),
    ));

    expect(lanes.map(l => l.slots[0].outcome)).toEqual(['blocked', 'wasted', 'defended']);
    expect(lanes[0].slots[0].detail).toBe('A is blocked by C after 0 cells, stopping at (0, 0).');
    expect(lanes[1].slots[0].detail).toBe("B's melee attack on C is wasted (out of reach).");
    expect(lanes[2].slots[0].detail).toBe('C defends: Guarded (+3 Dodge) until the end of the round.');
  });

  it('shows an action a condition stopped as struck out (3B.4 PR 3)', () => {
    const lanes = buildLanes(payload(
      [q('G', 4, ['defend', 1], ['melee_attack', 2, 'A'])],
      tick(0, { effects: [makeEffect({ combatantId: 'G', effectType: 'defend' })] }),
      tick(1, { blocked: [makeBlocked({ combatantId: 'G', feedText: "G is Stunned and can't act" })] }),
    ));

    const slot = lanes[0].slots[1];
    expect(slot.outcome).toBe('stopped');
    expect(slot.detail).toMatch(/^G is Stunned and can't act: this melee attack on .+ never happens\.$/);
  });

  it('shows a used-up queue as idle and the actions of a defeated combatant as lost', () => {
    const lanes = buildLanes(payload(
      [q('A', 4, ['melee_attack', 2, 'B']), q('B', 4, ['melee_attack', 2, 'A'], ['melee_attack', 2, 'A'])],
      tick(0, { attacks: [attack('A', 'B', { targetNewHp: 0, targetDefeated: true, targetStatus: 'dead' }), attack('B', 'A')] }),
      tick(1),
    ));

    expect(lanes[0].slots[1]).toEqual(jasmine.objectContaining({ kind: 'idle', apCost: 0 }));
    // B still struck in tick 1 (attacks in a tick are simultaneous), but its tick-2 attack is lost.
    expect(lanes[1].slots.map(s => s.kind)).toEqual(['melee_attack', 'lost']);
    expect(lanes[1].slots[1].detail).toBe('B went down, so this melee attack on A never happens.');
    expect(lanes[0].slots[0].detail).toBe('A → B: rolled 13 + 3 = 16 vs dodge 12, hit for 4 (B is defeated).');
  });

  it('orders lanes like the tracker', () => {
    const lanes = buildLanes(payload([q('A', 4, ['defend', 1]), q('B', 4, ['defend', 1]), q('X', 4, ['defend', 1])], tick(0)), ['B', 'A']);
    expect(lanes.map(l => l.combatantId)).toEqual(['B', 'A', 'X']);
  });

  it('shows stabilizes, saved or wasted (3B.5)', () => {
    // A and B have no queue (downed combatants can't plan): their names come from the end-of-round rows.
    const row = (id: string) => makePlanningCombatant({ id, currentHp: 0, isDefeated: true, status: 'downed', bleedoutRoundsLeft: 1 });
    const lanes = buildLanes({
      ...payload(
        [q('K', 4, ['stabilize', 2, 'A']), q('M', 4, ['stabilize', 2, 'B'])],
        tick(0, { effects: [
          makeEffect({ combatantId: 'K', effectType: 'stabilize', targetCombatantId: 'A' }),
          makeEffect({ combatantId: 'M', effectType: 'stabilize', targetCombatantId: 'B', wastedReason: 'target_not_downed' }),
        ] }),
      ),
      updatedCombatants: [row('A'), row('B')],
    });
    expect(lanes.map(l => [l.slots[0].kind, l.slots[0].outcome, l.slots[0].icon])).toEqual([
      ['stabilize', 'stabilized', '✚'], ['stabilize', 'wasted', '✚'],
    ]);
    expect(lanes[1].slots[0].detail).toBe("M's stabilize on B is wasted (not bleeding out).");
  });

  it('names ability slots and reports their attacks (3B.3)', () => {
    const queue = abilityQueue('B', 4, 3, 'power_strike', { targetCombatantId: 'G' });
    const use = makeAbilityUse({ combatantId: 'B', abilityId: 'power_strike', abilityName: 'Power Strike', targetIds: ['G'] });
    const [lane] = buildLanes(payload([queue],
      tick(0, { attacks: [attack('B', 'G', { abilityId: 'power_strike', damage: 9 })], abilityUses: [use] })));
    const s0 = lane.slots[0];
    expect([s0.kind, s0.icon, s0.outcome, s0.label]).toEqual(['ability', '✦', 'hit', 'Power Strike on G (3 AP)']);
    expect(s0.detail).toContain('Power Strike: B → G');
  });
});

describe('buildLanes: multi-target & heals (3B.3)', () => {
  const use = (abilityId: string, abilityName: string, wastedReason: string | null = null) =>
    makeAbilityUse({ combatantId: 'M', abilityId, abilityName, wastedReason });

  it('reports a heal and names every picked target', () => {
    const queue = abilityQueue('M', 4, 2, 'mend', { targetCombatantId: 'H' });
    const heal: HealResult = makeHeal({ healerId: 'M', targetId: 'H', amount: 6, targetNewHp: 6, revived: true });
    const [lane] = buildLanes(payload([queue], tick(0, { abilityUses: [use('mend', 'Mend')], heals: [heal] })));
    expect([lane.slots[0].outcome, lane.slots[0].label]).toEqual(['healed', 'Mend on H (2 AP)']);
    expect(lane.slots[0].detail).toBe('Mend: M → H: healed 6 (H now 6 HP, back on their feet).');

    const twin = abilityQueue('M', 4, 3, 'twin_shot', { targetCombatantIds: ['A', 'B'] });
    const [lane2] = buildLanes(payload([twin], tick(0, { abilityUses: [use('twin_shot', 'Twin Shot')], attacks: [
      attack('M', 'A', { abilityId: 'twin_shot' }), attack('M', 'B', { abilityId: 'twin_shot', hit: false }),
    ] })));
    expect([lane2.slots[0].outcome, lane2.slots[0].label]).toEqual(['hit', 'Twin Shot on A, B (3 AP)']);
  });

  it('says so when an auto ability found nobody', () => {
    const queue = abilityQueue('M', 4, 3, 'cleave');
    const [lane] = buildLanes(payload([queue], tick(0, { abilityUses: [use('cleave', 'Cleave', 'no_targets')] })));
    expect([lane.slots[0].outcome, lane.slots[0].detail]).toEqual(['wasted', "M uses Cleave, but there's nobody in reach."]);
  });
});

describe('buildLanes: movement abilities (3B.3)', () => {
  const run = (abilityId: string, path: [number, number][], extra: Partial<MovementResult> = {}): MovementResult =>
    makeMove({ combatantId: 'K', path: path.map(([x, y]) => ({ x, y })), abilityId, ...extra });
  const use = (abilityId: string, abilityName: string) => makeAbilityUse({ combatantId: 'K', abilityId, abilityName });

  it('labels a Dash with its cell and reports the move', () => {
    const queue = abilityQueue('K', 5, 1, 'dash', { targetCell: { x: 3, y: 0 } });
    const [lane] = buildLanes(payload([queue],
      tick(0, { movements: [run('dash', [[0, 0], [1, 0], [2, 0], [3, 0]])], abilityUses: [use('dash', 'Dash')] })));
    const s0 = lane.slots[0];
    expect([s0.outcome, s0.label]).toEqual(['moved', 'Dash to (3, 0) (1 AP)']);
    expect(s0.detail).toBe('Dash: K moves 3 cells to (3, 0).');
  });

  it('reports a Charge run before its strike, with the move bonus', () => {
    const queue = abilityQueue('K', 5, 3, 'charge', { targetCombatantId: 'G' });
    const [lane] = buildLanes(payload([queue], tick(0, {
      movements: [run('charge', [[5, 9], [5, 8], [5, 7], [5, 6]])],
      attacks: [attack('K', 'G', { abilityId: 'charge', damage: 7, moveBonus: 3, targetNewHp: 13 })],
      abilityUses: [use('charge', 'Charge')],
    })));
    expect(lane.slots[0].detail).toBe(
      'Charge: K moves 3 cells to (5, 6). K → G: rolled 13 + 3 = 16 vs dodge 12, hit for 7, incl. +3 from moving (G now 13 HP).');
  });

  it('describes conditions an ability applied, and how conditions changed a roll and its damage (3B.4)', () => {
    const lanes = buildLanes(payload(
      [abilityQueue('K', 4, 1, 'mark', { targetCombatantId: 'G' }), q('F', 4, ['melee_attack', 2, 'G'])],
      tick(0, {
        abilityUses: [makeAbilityUse({ combatantId: 'K', abilityId: 'mark', abilityName: 'Mark', targetIds: ['G'] })],
        attacks: [attack('F', 'G', {
          hit: true, damage: 6, targetNewHp: 14, conditionDamage: 2,
          roll: makeRoll({ d20: 8, accuracy: 2, targetDodge: 7, conditionAccuracy: 2, conditionDodge: -3 }),
        })],
        conditions: [
          makeConditionResult({ sourceId: 'K', targetId: 'G', targetName: 'G', conditionName: 'Marked', roundsLeft: 1 }),
          makeConditionResult({ sourceId: 'K', targetId: 'G', targetName: 'G', conditionId: 'exposed', conditionName: 'Exposed', result: 'refreshed', roundsLeft: 2 }),
        ],
      }),
    ));

    expect(lanes[0].slots[0].outcome).toBe('hit');
    expect(lanes[0].slots[0].detail).toBe('Mark: G is Marked until end of next round. G is still Exposed, now for 2 more rounds.');
    expect(lanes[1].slots[0].detail).toBe(
      'F → G: rolled 8 + 2 (+2 from conditions) = 10 vs dodge 7 (-3 from conditions), hit for 6, incl. +2 from conditions (G now 14 HP).');
  });

  it("calls out Channeling's share of a roll, damage and a heal (3M.5)", () => {
    const attack = makeAttack({
      attackerId: 'B', targetId: 'G', targetName: 'G', hit: true, damage: 8, targetNewHp: 12, channelingDamage: 3,
      roll: makeRoll({ d20: 10, accuracy: 5, targetDodge: 12, channelingAccuracy: 3, channelingDodge: 2 }),
    });
    expect(attackDetail('B', attack)).toBe('B → G: rolled 10 + 5 (+3 Channeling) = 15 vs dodge 12 (+2 Channeling), hit for 8 (+3 Channeling) (G now 12 HP).');
    expect(healDetail('M', makeHeal({ targetName: 'H', amount: 7, targetNewHp: 12, channelingHealing: 2 })))
      .toBe('M → H: healed 7 (+2 Channeling) (H now 12 HP).');
  });

  it('calls out the high-ground bonus on a roll, hit or miss (3M PR 6)', () => {
    const roll = makeRoll({ d20: 8, accuracy: 3, targetDodge: 12, heightAccuracy: 2 });
    expect(attackDetail('A', makeAttack({ targetName: 'G', hit: false, roll })))
      .toBe('A → G: rolled 8 + 3 (+2 high ground) = 11 vs dodge 12, miss.');
    expect(attackDetail('A', makeAttack({ targetName: 'G', hit: false, roll: makeRoll({ d20: 8, accuracy: 3, targetDodge: 12 }) })))
      .toBe('A → G: rolled 8 + 3 = 11 vs dodge 12, miss.');
  });

  it('calls out the ambush bonus on a roll (3C PR 4)', () => {
    const roll = makeRoll({ d20: 9, accuracy: 5, targetDodge: 12, ambushAccuracy: 2 });
    expect(attackDetail('L', makeAttack({ targetName: 'M', hit: true, damage: 4, targetNewHp: 8, roll })))
      .toBe('L → M: rolled 9 + 5 (+2 ambush) = 14 vs dodge 12, hit for 4 (M now 8 HP).');
  });

  describe('reactions (3B.6)', () => {
    const disengageQueue = (id: string) => makeQueue({ combatantId: id, maxAp: 4, actions: [
      makeQueuedAction({ type: 'disengage', apCost: 2, targetCell: { x: 2, y: 5 } })] });

    it('marks a move that drew an opportunity attack with ⚔ and adds the roll to its detail', () => {
      const [lane] = buildLanes(payload([q('A', 4, ['move', 1])],
        tick(0, { movements: [makeMove({ combatantId: 'A', path: [{ x: 5, y: 5 }, { x: 4, y: 5 }] })],
          reactions: [makeReaction({ reactorId: 'G', reactorName: 'Goblin', triggerId: 'A', triggerName: 'A' })] })));
      const [slot] = lane.slots;
      expect(slot.provoked).toBeTrue();
      expect(slot.outcome).toBe('moved');
      expect(slot.detail).toContain('⚔ Opportunity attack (step 1): Goblin → A: rolled 12 + 0 = 12 vs dodge 10, hit for 3');
    });

    it('shows a Disengage with its own icon and label', () => {
      const [lane] = buildLanes(payload([disengageQueue('A')],
        tick(0, { movements: [makeMove({ combatantId: 'A', path: [{ x: 5, y: 5 }, { x: 4, y: 5 }, { x: 3, y: 5 }, { x: 2, y: 5 }], disengaging: true })] })));
      expect(lane.slots[0]).toEqual(jasmine.objectContaining({ kind: 'disengage', icon: '🏃', label: 'Disengage to (2, 5) (2 AP)', provoked: false }));
    });

    it('stops a mover a reaction dropped: that move is cut and the rest of its queue is lost', () => {
      const [lane] = buildLanes(payload([q('A', 4, ['move', 1], ['melee_attack', 2, 'G'])],
        tick(0, {
          movements: [makeMove({ combatantId: 'A', path: [{ x: 5, y: 5 }, { x: 4, y: 5 }], stopReason: 'fell' })],
          reactions: [makeReaction({ reactorId: 'G', triggerId: 'A',
            attack: attack('G', 'A', { targetNewHp: 0, targetDefeated: true, targetStatus: 'downed' }) })],
        }),
        tick(1)));
      expect(lane.slots.map(s => `${s.kind}:${s.outcome}`)).toEqual(['move:stopped', 'lost:none']);
      expect(lane.slots[0].detail).toContain('A falls at (4, 5) after 1 cell.');
    });
  });

  describe('prepared reactions (3B.6 PR 2)', () => {
    const braceQueue = (id: string) => makeQueue({ combatantId: id, maxAp: 4, actions: [
      makeQueuedAction({ type: 'defend', apCost: 1 }), makeQueuedAction({ type: 'ability', apCost: 2, abilityId: 'brace' })] });

    it('shows 👁 on the reaction\'s tick and a watching bar until it fires (⚡, with the roll)', () => {
      const [lane] = buildLanes(payload([braceQueue('W')],
        tick(0, { effects: [makeEffect({ combatantId: 'W', effectType: 'defend' })] }),
        tick(1, { watching: [makeWatching({ combatantId: 'W' })] }),
        tick(2, { reactions: [makeReaction({ reactorId: 'W', reactorName: 'W', triggerId: 'G', triggerName: 'G', kind: 'prepared',
          abilityId: 'brace', abilityName: 'Brace', step: 2 })] }),
        tick(3)));
      expect(lane.slots.map(s => [s.icon, s.outcome, s.watching, s.reacted])).toEqual([
        ['🛡', 'defended', null, false],
        ['👁', 'watching', 'start', false],
        ['·', 'none', 'on', true],
        ['·', 'none', null, false],
      ]);
      expect(lane.slots[1].label).toBe('Brace (2 AP)');
      expect(lane.slots[1].detail).toBe('W prepares Brace: watching until it fires or the round ends.');
      expect(lane.slots[2].detail).toContain('⚡ Brace (step 2): W → G: rolled 12 + 0 = 12 vs dodge 10, hit for 3');
    });

    it('shows a Parry\'s +4 next to the dodge and its line on the parrier and the attacker (3B.6 PR 3)', () => {
      const parryQueue = makeQueue({ combatantId: 'K', maxAp: 4, actions: [makeQueuedAction({ type: 'ability', apCost: 1, abilityId: 'parry' })] });
      const goblinQueue = makeQueue({ combatantId: 'G', maxAp: 4, actions: [makeQueuedAction({ type: 'melee_attack', apCost: 2, targetCombatantId: 'K' })] });
      const [k, g] = buildLanes(payload([parryQueue, goblinQueue], tick(0, {
        watching: [makeWatching({ combatantId: 'K', abilityName: 'Parry' })],
        reactions: [makeReaction({ reactorId: 'K', reactorName: 'K', triggerId: 'G', triggerName: 'G', kind: 'prepared', abilityId: 'parry',
          abilityName: 'Parry', step: 0, attack: null, feedText: 'K parries (+4 Dodge)' })],
        attacks: [attack('G', 'K', { hit: false, roll: makeRoll({ d20: 11, accuracy: 0, targetDodge: 14, reactionDodge: 4 }) })],
      })));
      expect(k.slots[0].reacted).toBeTrue();
      expect(k.slots[0].detail).toContain('⚡ K parries (+4 Dodge).');
      expect(g.slots[0].provoked).toBeFalse();
      expect(g.slots[0].detail).toContain('vs dodge 14 (+4 Parry), miss.');
      expect(g.slots[0].detail).toContain('K parries (+4 Dodge).');
    });

    it('names the interceptor as the target of an intercepted attack (3B.6 PR 3)', () => {
      const goblinQueue = makeQueue({ combatantId: 'G', maxAp: 4, actions: [makeQueuedAction({ type: 'melee_attack', apCost: 2, targetCombatantId: 'M' })] });
      const [g] = buildLanes(payload([goblinQueue], tick(0, {
        attacks: [attack('G', 'B', { targetName: 'B', interceptedFromId: 'M' })],
      })));
      expect(g.slots[0].detail).toContain('G → B (intercepted): rolled 13 + 3 = 16 vs dodge 12, hit for 4');
    });

    it('says an unused reaction goes unused on the last tick', () => {
      const [lane] = buildLanes(makePayload({
        queues: [braceQueue('W')],
        ticks: [tick(0), tick(1, { watching: [makeWatching({ combatantId: 'W' })] }), tick(2)],
        unusedReactions: [makeUnusedReaction({ combatantId: 'W' })],
      }));
      expect(lane.slots.map(s => s.watching)).toEqual([null, 'start', 'on']);
      expect(lane.slots[2].detail).toBe('W has no action left. 👁 Still watching with Brace. Brace goes unused.');
    });
  });

  describe('fog of war (3C PR 2)', () => {
    it("shows an enemy's actions only in the ticks the viewer saw it, and says when it was out of sight", () => {
      const queue = makeQueue({ combatantId: 'G', combatantName: 'Goblin', maxAp: 4, actions: [
        makeQueuedAction({ type: 'move', apCost: 1, tick: 1 })] });
      const seen = makeMove({ combatantId: 'G', combatantName: 'Goblin', path: [{ x: 3, y: 0 }, { x: 4, y: 0 }],
        pathSteps: [2, 3], finalPosition: { x: 4, y: 0 } });
      const [lane] = buildLanes(payload([queue], tick(0), tick(1, { movements: [seen] })));
      expect(lane.slots.map(s => `${s.label}:${s.outcome}`)).toEqual(['Out of sight:none', 'Move (1 AP):moved']);
      expect(lane.slots[1].detail).toBe('Goblin comes into sight and ends at (4, 0).');
    });

    it('says a move went out of sight', () => {
      const queue = makeQueue({ combatantId: 'G', combatantName: 'Goblin', actions: [makeQueuedAction({ type: 'move', apCost: 1, tick: 0 })] });
      const gone = makeMove({ combatantId: 'G', combatantName: 'Goblin', path: [{ x: 3, y: 0 }], pathSteps: [0], finalPosition: null });
      const [lane] = buildLanes(payload([queue], tick(0, { movements: [gone] })));
      expect(lane.slots[0].detail).toBe('Goblin moves out of sight.');
    });

    it('adds attacks from the fog to the target\'s slot, and a shot into the fog says only hit or miss', () => {
      const fromFog = attack('G', 'A', { attackerId: null, attackerName: null, damage: 3, targetNewHp: 9, roll: null });
      const [lane] = buildLanes(payload([q('A', 4, ['defend', 1])], tick(0, {
        attacks: [fromFog], effects: [makeEffect({ combatantId: 'A', effectType: 'defend' })] })));
      expect(lane.slots[0].detail).toContain('🌫 Attacked from the fog: hit for 3 (now 9 HP).');
      expect(attackDetail('A', makeAttack({ targetId: null, targetName: null, hit: true, roll: makeRoll({ d20: 12, accuracy: 2, targetDodge: 0 }) })))
        .toBe('A → an unseen enemy: rolled 12 + 2 = 14, hit.');
    });
  });
});
