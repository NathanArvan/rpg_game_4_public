import { CAPTURED_STORAGE_KEY, loadCaptured, parseScene, saveCaptured, toSceneModule } from './captured-scenes';
import { OPPORTUNITY_ATTACK } from './scenes/opportunity-attack.scene';

describe('captured scenes', () => {
  it('parses a scene pasted as JSON', () => {
    const result = parseScene(JSON.stringify(OPPORTUNITY_ATTACK));
    expect('scene' in result && result.scene.id).toBe('opportunity-attack');
  });

  it('says what is wrong with a bad paste', () => {
    expect(parseScene('not json')).toEqual({ error: jasmine.stringContaining("isn't JSON") });
    expect(parseScene(JSON.stringify({ ...OPPORTUNITY_ATTACK, id: 'Bad Id' }))).toEqual({ error: jasmine.stringContaining('id') });
    expect(parseScene(JSON.stringify({ ...OPPORTUNITY_ATTACK, positions: undefined }))).toEqual({ error: jasmine.stringContaining('positions') });
  });

  it('round-trips through storage, dropping broken entries', () => {
    const store: Record<string, string> = {};
    const storage = { getItem: (k: string) => store[k] ?? null, setItem: (k: string, v: string) => { store[k] = v; } };
    saveCaptured([OPPORTUNITY_ATTACK], storage);
    store[CAPTURED_STORAGE_KEY] = JSON.stringify([...JSON.parse(store[CAPTURED_STORAGE_KEY]), { id: 'broken' }]);
    expect(loadCaptured(storage).map(s => s.id)).toEqual(['opportunity-attack']);
    expect(loadCaptured({ getItem: () => '{nope' })).toEqual([]);
  });

  it('writes a .scene.ts module', () => {
    const module = toSceneModule(OPPORTUNITY_ATTACK);
    expect(module).toContain("import { LabScene } from './scene.model';");
    expect(module).toContain('export const OPPORTUNITY_ATTACK: LabScene = {');
    expect(module).toContain('"id": "opportunity-attack"');
  });
});
