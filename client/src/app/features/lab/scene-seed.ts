import { ClearEncounter, EncounterEnded, EncounterStarted, PlanningPhaseStarted, PlayerLockedIn } from '../../state/encounter/encounter.actions';
import { AddFeedBatch, ClearFeed } from '../../state/feed/feed.actions';
import { MapInitialized } from '../../state/map/map.actions';
import { TERRAIN_TYPES } from '../../testing/builders';
import { LabScene } from './scenes/scene.model';

export const LAB_ENCOUNTER_ID = 'lab-encounter';

/**
 * The store actions that put a scene's board on screen, in order: clear whatever was there, then the same actions the
 * hub would dispatch when an encounter starts (so the real combat layout renders it). No planning timer.
 */
export function sceneSeedActions(scene: LabScene): object[] {
  const details = { mapId: `lab-${scene.id}`, mapName: scene.title, ...scene.map.details };
  if (!details.terrainTypes?.length) details.terrainTypes = TERRAIN_TYPES.map(t => ({ ...t }));
  return [
    new ClearEncounter(),
    new ClearFeed(),
    new EncounterStarted(LAB_ENCOUNTER_ID, scene.combatants),
    new MapInitialized(LAB_ENCOUNTER_ID, scene.map.width, scene.map.height, scene.positions, details),
    new PlanningPhaseStarted(scene.roundNumber, 0, scene.planning, undefined, undefined, scene.staminaRules),
    ...(scene.feed?.length ? [new AddFeedBatch(scene.feed)] : []),
    ...(scene.lockedIn ?? []).map(name => new PlayerLockedIn(name)),
    ...(scene.outcome ? [new EncounterEnded(scene.outcome.winningSide, scene.outcome.finalRoundNumber, scene.outcome.results)] : []),
  ];
}
