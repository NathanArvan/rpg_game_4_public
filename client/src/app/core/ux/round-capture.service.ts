import { Injectable, inject, signal } from '@angular/core';
import { Actions, ofActionDispatched, Store } from '@ngxs/store';
import { CombatantDto, PlanningCombatantDto, StaminaRulesDto } from '../../contracts/hub-contracts.generated';
import { ClearEncounter, EncounterStarted, PlanningPhaseStarted, ResolutionCompleted } from '../../state/encounter/encounter.actions';
import { MapStateModel } from '../../state/map/map.state.model';
import { FeedState } from '../../state/feed/feed.state';
import { SessionState } from '../../state/session/session.state';
import { AuthService } from '../services/auth.service';
import type { LabScene } from '../../features/lab/scenes/scene.model';

/** How many earlier log lines a captured scene keeps. */
export const CAPTURED_FEED_LINES = 40;

/**
 * Remembers the last round played in a real game as a Scene Lab scene (`LabScene`), for the dev-only 📋 Copy round button
 * (docs/design/SCENE_LAB.md): the encounter's combatant rows, the planning rows and board the round started from, the
 * earlier log and the `ResolutionCompleted` payload this screen got (a fogged player's copy stays fogged). A monster
 * added mid-round isn't in the scene's starting rows.
 */
@Injectable({ providedIn: 'root' })
export class RoundCaptureService {
  private readonly store = inject(Store);
  private readonly auth = inject(AuthService);

  /** The last round played, as a scene; null before the first resolution of an encounter. */
  readonly lastRound = signal<LabScene | null>(null);

  private combatants: CombatantDto[] = [];
  private planning: { round: number; rows: PlanningCombatantDto[]; staminaRules: StaminaRulesDto | null } | null = null;

  constructor() {
    const actions$ = inject(Actions);
    actions$.pipe(ofActionDispatched(EncounterStarted)).subscribe((a: EncounterStarted) => {
      this.combatants = a.combatants;
      this.planning = null;
      this.lastRound.set(null);
    });
    actions$.pipe(ofActionDispatched(ClearEncounter)).subscribe(() => {
      this.combatants = [];
      this.planning = null;
      this.lastRound.set(null);
    });
    actions$.pipe(ofActionDispatched(PlanningPhaseStarted)).subscribe((a: PlanningPhaseStarted) => {
      this.planning = { round: a.roundNumber, rows: a.combatants, staminaRules: a.staminaRules };
    });
    // Dispatched by playback before the round's end positions are applied: the map still shows where the round began.
    actions$.pipe(ofActionDispatched(ResolutionCompleted)).subscribe((a: ResolutionCompleted) => this.capture(a));
  }

  private capture({ payload }: ResolutionCompleted): void {
    if (!this.planning || this.combatants.length === 0) return;
    const map = this.store.selectSnapshot<MapStateModel>(s => s.map);
    const userId = this.auth.getUserId();
    const isGm = this.store.selectSnapshot(SessionState.isGm);
    const preset = this.store.selectSnapshot(SessionState.quickBattlePresetId);
    const feed = this.store.selectSnapshot(FeedState.entries).map(e => e.text).slice(-CAPTURED_FEED_LINES);
    const round = this.planning.round;
    const mapName = map.mapName ?? 'Blank map';
    const stamp = new Date().toISOString().slice(0, 16).replace(/[-:T]/g, '');
    this.lastRound.set(structuredClone({
      id: `captured-${slug(preset ?? map.mapId ?? 'game')}-r${round}-${stamp}`,
      title: `Captured: ${mapName}, round ${round}`,
      kind: 'round',
      summary: `Captured from ${preset ? `the ${preset} Quick Battle` : 'a game'} on ${new Date().toLocaleString()}: ` +
        `${this.planning.rows.length} combatants, ${payload.ticks.length} ticks${payload.fogged ? ', fogged (this viewer\'s copy)' : ''}.`,
      lookFor: ['(Say what reads badly in this round.)'],
      map: {
        width: map.gridWidth,
        height: map.gridHeight,
        details: {
          mapId: map.mapId, mapName: map.mapName, terrain: map.terrain, terrainTypes: map.terrainTypes,
          leyPoints: map.leyPoints, aspects: map.aspects, heights: map.heights, fogOfWar: map.fogOfWar,
        },
      },
      combatants: this.combatants,
      planning: this.planning.rows,
      ...(this.planning.staminaRules ? { staminaRules: this.planning.staminaRules } : {}),
      positions: map.positions,
      roundNumber: round,
      feed,
      viewers: { player: userId, gm: userId },
      defaultView: isGm ? 'gm' : 'player',
      resolution: payload,
    } satisfies LabScene));
  }
}

function slug(text: string): string {
  return text.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '') || 'game';
}
