import { SCENES } from './index';
import { sideTotals } from '../../battles/battle-format';

describe('Scene Lab scenes', () => {
  it('have unique, URL-safe ids', () => {
    const ids = SCENES.map(s => s.id);
    expect(new Set(ids).size).toBe(ids.length);
    for (const id of ids) expect(id).toMatch(/^[a-z0-9-]+$/);
  });

  for (const scene of SCENES) {
    describe(scene.id, () => {
      it('places every combatant on the map, with a planning row', () => {
        for (const c of scene.combatants) {
          const at = scene.positions[c.id];
          expect(at).withContext(c.id).toBeDefined();
          expect(at.x >= 0 && at.x < scene.map.width && at.y >= 0 && at.y < scene.map.height).withContext(c.id).toBeTrue();
          expect(scene.planning.some(p => p.id === c.id)).withContext(c.id).toBeTrue();
        }
      });

      it('sizes its terrain and heights to the map', () => {
        const { terrain, heights } = scene.map.details ?? {};
        if (terrain?.length) {
          expect(terrain.length).toBe(scene.map.height);
          expect(terrain.every(r => r.length === scene.map.width)).toBeTrue();
        }
        if (heights) {
          expect(heights.length).toBe(scene.map.height);
          expect(heights.every(r => r.length === scene.map.width)).toBeTrue();
        }
      });

      it('plays a round only if it is an event or a round, and the round follows the scene', () => {
        expect(!!scene.resolution).toBe(scene.kind === 'event' || scene.kind === 'round');
        if (scene.resolution) expect(scene.resolution.newRoundNumber).toBe(scene.roundNumber + 1);
      });

      it('has an outcome and a report only as an ending, with numbers that add up', () => {
        expect(!!scene.outcome).toBe(scene.kind === 'ending');
        expect(!!scene.report).toBe(scene.kind === 'ending');
        if (!scene.report) return;
        const { combatants, roundDetails } = scene.report;
        const taken = (side: string) => combatants.filter(c => c.side === side).reduce((sum, c) => sum + c.stats.damageTaken, 0);
        const against = (side: string) => combatants.filter(c => c.side === side).reduce((sum, c) => sum + c.stats.attacksAgainst, 0);
        const party = sideTotals(combatants, 'party'), enemy = sideTotals(combatants, 'enemy');
        expect([party.damageDealt, enemy.damageDealt]).toEqual([taken('enemy'), taken('party')]);
        expect([party.attacksRolled, enemy.attacksRolled]).toEqual([against('enemy'), against('party')]);
        for (const c of combatants) {
          const rounds = roundDetails.flatMap(r => r.combatants).filter(r => r.id === c.id);
          const sum = (of: (r: (typeof rounds)[number]) => number) => rounds.reduce((total, r) => total + of(r), 0);
          expect([sum(r => r.damageDealt), sum(r => r.damageTaken), sum(r => r.healingDone), sum(r => r.falls)]).withContext(c.name)
            .toEqual([c.stats.damageDealt, c.stats.damageTaken, c.stats.healingDone, c.stats.falls]);
          if (!c.unseen) expect(c.endHp).withContext(c.name).toBe(c.startHp! - c.stats.damageTaken + c.stats.healingReceived);
        }
      });
    });
  }
});
