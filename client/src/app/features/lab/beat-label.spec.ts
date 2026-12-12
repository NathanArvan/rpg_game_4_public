import { describeBeat } from './beat-label';

describe('describeBeat', () => {
  it('names the tick and phase, with the feed lines minus headings', () => {
    expect(describeBeat({
      tick: 1, phase: 'attacks', durationMs: 0, feed: ['— Round 3 Resolution —', 'Tick 2', 'Zara strikes Goblin', 'Goblin misses'],
    })).toEqual({ heading: 'Tick 2 · Attacks', detail: 'Zara strikes Goblin · Goblin misses' });
  });

  it('falls back to the floating text', () => {
    expect(describeBeat({ tick: 0, phase: 'movement', durationMs: 0, floats: [{ combatantId: 'a', text: 'OPPORTUNITY', kind: 'reaction' }] }))
      .toEqual({ heading: 'Tick 1 · Movement', detail: 'OPPORTUNITY' });
  });

  it('puts end-of-round beats under the end of round', () => {
    expect(describeBeat({ tick: 2, phase: 'bleedout', durationMs: 0 }).heading).toBe('End of round · Bleedout');
  });
});
