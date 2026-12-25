import { BATTLE_END, BATTLE_REPORT, BATTLE_REPORT_FOGGED } from './battle-end.scene';
import { BUSY_TICK } from './busy-tick.scene';
import { ROUND_END } from './round-end.scene';
import { ELEVATION } from './elevation.scene';
import { ESCAPE } from './escape.scene';
import { LONG_MARCH } from './long-march.scene';
import { OPPORTUNITY_ATTACK } from './opportunity-attack.scene';
import { PREVIEW_FIELD } from './preview-field.scene';
import { STAMINA } from './stamina.scene';
import { STAMINA_ESCAPES } from './stamina-escapes.scene';
import { LabScene } from './scene.model';

/**
 * Every Scene Lab scene, in menu order within its kind. To add one: write `<id>.scene.ts` next to these (copy the
 * closest one) and list it here. See docs/design/SCENE_LAB.md.
 */
export const SCENES: readonly LabScene[] = [
  BUSY_TICK,
  ROUND_END,
  ESCAPE,
  STAMINA,
  STAMINA_ESCAPES,
  ELEVATION,
  LONG_MARCH,
  OPPORTUNITY_ATTACK,
  PREVIEW_FIELD,
  BATTLE_END,
  BATTLE_REPORT,
  BATTLE_REPORT_FOGGED,
];
