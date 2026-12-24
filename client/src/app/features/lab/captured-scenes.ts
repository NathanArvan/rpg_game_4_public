import { LabScene, SCENE_KINDS } from './scenes/scene.model';

/** Where the lab keeps captured rounds (📋 Copy round, then ＋ Captured round): this browser only. */
export const CAPTURED_STORAGE_KEY = 'sceneLab.captured';

export function loadCaptured(storage: Pick<Storage, 'getItem'> = localStorage): LabScene[] {
  try {
    const list = JSON.parse(storage.getItem(CAPTURED_STORAGE_KEY) ?? '[]');
    return Array.isArray(list) ? list.filter(s => !('error' in checkScene(s))) : [];
  } catch {
    return [];
  }
}

export function saveCaptured(scenes: readonly LabScene[], storage: Pick<Storage, 'setItem'> = localStorage): void {
  try { storage.setItem(CAPTURED_STORAGE_KEY, JSON.stringify(scenes)); } catch { /* storage full or unavailable */ }
}

/** Reads a pasted scene (the JSON 📋 Copy round produces, or any `LabScene` as JSON). */
export function parseScene(text: string): { scene: LabScene } | { error: string } {
  let value: unknown;
  try {
    value = JSON.parse(text);
  } catch {
    return { error: "That isn't JSON: paste what 📋 Copy round copied." };
  }
  return checkScene(value);
}

function checkScene(value: unknown): { scene: LabScene } | { error: string } {
  const s = value as Partial<LabScene> | null;
  if (!s || typeof s !== 'object') return { error: 'Expected a scene object.' };
  if (typeof s.id !== 'string' || !/^[a-z0-9-]+$/.test(s.id)) return { error: 'The scene needs an id (lowercase letters, digits and dashes).' };
  if (typeof s.title !== 'string') return { error: 'The scene needs a title.' };
  if (!SCENE_KINDS.some(k => k.kind === s.kind)) return { error: 'The scene needs a kind: still, event, round or ending.' };
  if (!s.map || typeof s.map.width !== 'number' || typeof s.map.height !== 'number') return { error: 'The scene needs a map with a width and height.' };
  if (!Array.isArray(s.combatants) || !Array.isArray(s.planning)) return { error: 'The scene needs combatants and planning rows.' };
  if (!s.positions || typeof s.positions !== 'object') return { error: 'The scene needs positions.' };
  if (typeof s.roundNumber !== 'number') return { error: 'The scene needs a roundNumber.' };
  if (!s.viewers || typeof s.viewers.player !== 'string' || typeof s.viewers.gm !== 'string') return { error: 'The scene needs viewers (player and gm user ids).' };
  if (s.resolution !== undefined && !Array.isArray(s.resolution?.ticks)) return { error: "The scene's resolution has no ticks." };
  return { scene: { summary: '', lookFor: [], ...s } as LabScene };
}

/**
 * A captured scene as a `.scene.ts` module, to keep it for good: save it as `scenes/<id>.scene.ts` and list it in
 * `scenes/index.ts`. JSON is a valid TypeScript object literal, so the scene goes in as is.
 */
export function toSceneModule(scene: LabScene): string {
  const constName = scene.id.toUpperCase().replace(/-/g, '_');
  return `import { LabScene } from './scene.model';\n\n` +
    `/** ${scene.title}. ${scene.summary.replace(/\*\//g, '* /')} */\n` +
    `export const ${constName}: LabScene = ${JSON.stringify(scene, null, 2)};\n`;
}
