import { BattleReport } from '../../battles/battle.model';
import { EncounterOutcome } from '../../../state/encounter/encounter.model';
import { CombatantDto, PlanningCombatantDto, ResolutionPayload, StaminaRulesDto } from '../../../contracts/hub-contracts.generated';
import { MapDetails, Position } from '../../../state/map/map.state.model';

/**
 * What a scene is for (docs/design/SCENE_LAB.md):
 * - `still`: a board with nothing happening (terrain, elevation, fog, ley points) — review how mechanics look.
 * - `event`: one thing happening (an opportunity attack, a spell landing) — review one cue on its own.
 * - `round`: a whole round with several actors — review how it reads when a lot happens at once.
 * - `ending`: a battle that's over (H2.2b): the result overlay on the board, or the report page.
 */
export type SceneKind = 'still' | 'event' | 'round' | 'ending';

export const SCENE_KINDS: readonly { kind: SceneKind; label: string }[] = [
  { kind: 'still', label: 'Still scenes' },
  { kind: 'event', label: 'Single events' },
  { kind: 'round', label: 'Full rounds' },
  { kind: 'ending', label: 'After the battle' },
];

export interface SceneMap {
  width: number;
  height: number;
  /** Terrain rows, heights, ley points…; terrain types default to the server's table. */
  details?: MapDetails;
}

/**
 * One Scene Lab scene: the board as a planning phase opens, and optionally a round to play back on it. Build everything
 * with `testing/builders.ts`, so a contract that grows only needs a new default there.
 */
export interface LabScene {
  /** URL id: `/lab?scene=<id>`. Lowercase, dashes. */
  id: string;
  title: string;
  kind: SceneKind;
  /** One or two sentences: what's on the board and what happens. */
  summary: string;
  /** What to review in this scene, shown beside it (and the questions a variant should answer). */
  lookFor: string[];
  map: SceneMap;
  /** The `EncounterStarted` rows. */
  combatants: CombatantDto[];
  /** The `PlanningPhaseStarted` rows the scene opens on (round `roundNumber`). */
  planning: PlanningCombatantDto[];
  /** The battle uses the stamina rules (SPRINT_STAMINA_PROTOTYPE): the numbers `PlanningPhaseStarted` carries. */
  staminaRules?: StaminaRulesDto;
  positions: Record<string, Position>;
  roundNumber: number;
  /** Earlier feed lines, oldest first. */
  feed?: string[];
  /** Names shown as already locked in. */
  lockedIn?: string[];
  /** The user ids the Player and GM views log in as. */
  viewers: { player: string; gm: string };
  /** The view the scene opens in when the URL doesn't say (default player); a round captured by the GM opens as the GM. */
  defaultView?: 'player' | 'gm';
  /** The round to play back (its `newRoundNumber` is `roundNumber + 1`); none for a still scene. */
  resolution?: ResolutionPayload;
  /** An ending: how the battle ended (shows the result overlay). */
  outcome?: EncounterOutcome;
  /** An ending: the battle's report, which the lab serves instead of the API. */
  report?: BattleReport;
  /** An ending: show the report page instead of the board. */
  showReport?: boolean;
}
