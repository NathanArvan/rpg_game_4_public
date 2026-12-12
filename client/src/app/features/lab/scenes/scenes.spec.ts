import { SCENES } from './index';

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
        expect(!!scene.resolution).toBe(scene.kind !== 'still');
        if (scene.resolution) expect(scene.resolution.newRoundNumber).toBe(scene.roundNumber + 1);
      });
    });
  }
});
