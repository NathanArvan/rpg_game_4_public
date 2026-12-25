import { makeBattleCombatant, makeBattleReport, makeBattleStats } from '../../testing/builders';
import {
  counts, endLabel, highlights, niceScale, outcomeLabel, percent, roundDamage, sideTotals, sortCombatants, swingLines, wastedLabel,
} from './battle-format';

describe('battle-format', () => {
  it('shows percentages with their counts, and a dash without a roll', () => {
    expect([percent(5, 8), counts(5, 8)]).toEqual(['63%', '5 / 8']);
    expect([percent(0, 0), counts(0, 0)]).toEqual(['–', '']);
    expect(percent(0, 3)).toBe('0%');
  });

  it('names the outcome from the side of whoever is reading', () => {
    expect(outcomeLabel('party', true)).toBe('Victory');
    expect(outcomeLabel('enemy', true)).toBe('Defeat');
    expect(outcomeLabel('enemy', false)).toBe('Enemies win');
    expect(outcomeLabel('abandoned', true)).toBe('Abandoned');
    expect(outcomeLabel('retreat', true)).toBe('Retreat');
  });

  it('picks up to three highlights, naming ties and skipping zeros', () => {
    const kestrel = makeBattleCombatant({ name: 'Kestrel', stats: { damageDealt: 12, biggestHit: 7 } });
    const mira = makeBattleCombatant({ name: 'Mira', stats: { damageDealt: 12, biggestHit: 4, missesAgainst: 2 } });
    expect(highlights([kestrel, mira])).toEqual([
      { label: 'Most damage', names: 'Kestrel and Mira', value: 12 },
      { label: 'Biggest hit', names: 'Kestrel', value: 7 },
      { label: 'Most attacks dodged', names: 'Mira', value: 2 },
    ]);
    expect(highlights([makeBattleCombatant()])).toEqual([]);
    expect(highlights([])).toEqual([]);
  });

  it('adds up one side only', () => {
    const totals = sideTotals([
      makeBattleCombatant({ stats: { damageDealt: 5, hits: 1, attacksRolled: 2, attacksWasted: [{ reason: 'out_of_range', count: 2 }] } }),
      makeBattleCombatant({ stats: { damageDealt: 3, hits: 1, attacksRolled: 1 } }),
      makeBattleCombatant({ side: 'enemy', stats: { damageDealt: 50 } }),
    ], 'party');
    expect(totals).toEqual(jasmine.objectContaining({ damageDealt: 8, hits: 2, attacksRolled: 3, attacksWasted: 2 }));
  });

  it('sorts with nothing-rolled last either way, and unseen enemies always last', () => {
    const rows = [
      makeBattleCombatant({ name: 'unseen', unseen: true, stats: { attacksRolled: 1, hits: 1 } }),
      makeBattleCombatant({ name: 'none' }),
      makeBattleCombatant({ name: 'half', stats: { attacksRolled: 2, hits: 1 } }),
      makeBattleCombatant({ name: 'all', stats: { attacksRolled: 2, hits: 2 } }),
    ];
    expect(sortCombatants(rows, 'hit', true).map(c => c.name)).toEqual(['all', 'half', 'none', 'unseen']);
    expect(sortCombatants(rows, 'hit', false).map(c => c.name)).toEqual(['half', 'all', 'none', 'unseen']);
    expect(rows[0].name).toBe('unseen'); // the input is left alone
  });

  it('sums each round by side and names who fell', () => {
    const report = makeBattleReport({
      combatants: [makeBattleCombatant({ id: 'a', name: 'Mira' }), makeBattleCombatant({ id: 'g', name: 'Goblin', side: 'enemy' })],
      roundDetails: [{ roundNumber: 1, combatants: [
        { id: 'a', damageDealt: 6, damageTaken: 2, healingDone: 0, falls: 0 }, { id: 'g', damageDealt: 2, damageTaken: 6, healingDone: 0, falls: 1 },
      ] }],
    });
    expect(roundDamage(report)).toEqual([{ round: 1, party: 6, enemy: 2, partyFell: [], enemyFell: ['Goblin'] }]);
  });

  it('gives the axis whole, round steps that reach the highest value', () => {
    expect(niceScale(1)).toEqual({ top: 1, step: 1 });
    expect(niceScale(16)).toEqual({ top: 20, step: 5 });
    expect(niceScale(41)).toEqual({ top: 60, step: 20 });
    for (const max of [1, 3, 9, 77, 640, 9000]) expect(niceScale(max).top).toBeGreaterThanOrEqual(max);
  });

  it('puts swings and wasted attacks in words', () => {
    expect(swingLines([
      { modifier: 'high_ground', hitsGained: 1, hitsLost: 0, hitsAvoided: 0, hitsSuffered: 0 },
      { modifier: 'reaction', hitsGained: 0, hitsLost: 0, hitsAvoided: 2, hitsSuffered: 0 },
    ])).toEqual(['High ground turned 1 miss into a hit', 'Parry made 2 attacks miss them']);
    expect(wastedLabel(makeBattleStats({ attacksWasted: [{ reason: 'no_line_of_sight', count: 1 }] }))).toBe('1 (no line of sight)');
    expect(wastedLabel(makeBattleStats({ attacksWasted: [{ reason: 'out_of_melee_reach', count: 2 }, { reason: 'target_hidden', count: 1 }] })))
      .toBe('3 (2 out of reach, 1 target hidden)');
  });

  it('says how someone ended the battle', () => {
    expect(endLabel(makeBattleCombatant({ endHp: 4 }))).toBe('4 / 10 HP');
    expect(endLabel(makeBattleCombatant({ status: 'dead', endHp: 0 }))).toBe('Dead');
    expect(endLabel(makeBattleCombatant({ unseen: true, status: null }))).toBe('');
  });
});
