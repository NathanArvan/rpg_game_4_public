import { Injectable } from '@angular/core';
import { Action, Selector, State, StateContext } from '@ngxs/store';
import { ApplyResolutionPositions, MapInitialized } from './map.actions';
import { MapStateModel, Position } from './map.state.model';
import { MonsterAdded, PlanningPhaseStarted, RestoreEncounter } from '../encounter/encounter.actions';
import { DEFAULT_ASPECTS, EMPTY_LEY_FIELD, LeyField, compileLeyField } from '../../rules/ley-field';
import { BattleGrid, gridFor } from '../../rules/pathfinder';
import { TerrainTypeDto } from '../../contracts/hub-contracts.generated';

@State<MapStateModel>({
  name: 'map',
  defaults: {
    gridWidth: 20,
    gridHeight: 20,
    positions: {},
    mapId: null,
    mapName: null,
    terrain: [],
    terrainTypes: [],
    leyPoints: [],
    aspects: null,
    heights: null,
    fogOfWar: false,
  },
})
@Injectable()
export class MapState {
  @Selector()
  static gridWidth(state: MapStateModel): number {
    return state.gridWidth;
  }

  @Selector()
  static gridHeight(state: MapStateModel): number {
    return state.gridHeight;
  }

  @Selector()
  static positions(state: MapStateModel): Record<string, Position> {
    return state.positions;
  }

  /** Terrain rows, top first; empty for a blank map (3M.2). */
  @Selector()
  static terrain(state: MapStateModel): string[] {
    return state.terrain;
  }

  /** The server's terrain table (3M PR 5): codes, names, movement costs and flags. */
  @Selector()
  static terrainTypes(state: MapStateModel): TerrainTypeDto[] {
    return state.terrainTypes;
  }

  /**
   * The map as the pathfinder and line of sight see it (terrain rows + the server's terrain table, 3M PR 5, + heights,
   * 3M PR 6). Memoized
   * on the map slice, so planning clicks don't rebuild it.
   */
  @Selector()
  static grid(state: MapStateModel): BattleGrid {
    return gridFor(state.terrain, state.gridWidth, state.gridHeight, state.terrainTypes, state.heights);
  }

  /** Height of each cell by row (3M PR 6); null for a flat map. */
  @Selector()
  static heights(state: MapStateModel): number[][] | null {
    return state.heights;
  }

  /** Fog of war is on (3C): the viewer sees only what their characters see. */
  @Selector()
  static fogOfWar(state: MapStateModel): boolean {
    return state.fogOfWar;
  }

  @Selector()
  static mapName(state: MapStateModel): string | null {
    return state.mapName;
  }

  /** The map's ley points as authored (3M.5). */
  @Selector()
  static leyPoints(state: MapStateModel) {
    return state.leyPoints;
  }

  /**
   * The ley points compiled per cell (3M.5, rules/ley-field.ts) with the server's aspect table: what each cell carries.
   * Worked out once per map (the selector is memoized on the map slice).
   */
  @Selector()
  static leyField(state: MapStateModel): LeyField {
    if (state.leyPoints.length === 0) return EMPTY_LEY_FIELD;
    const grid = gridFor(state.terrain, state.gridWidth, state.gridHeight, state.terrainTypes);
    return compileLeyField(state.leyPoints, grid, state.aspects ?? DEFAULT_ASPECTS);
  }

  @Action(MapInitialized)
  mapInitialized(ctx: StateContext<MapStateModel>, { gridWidth, gridHeight, positions, details }: MapInitialized) {
    ctx.patchState({
      gridWidth, gridHeight, positions,
      mapId: details.mapId ?? null,
      mapName: details.mapName ?? null,
      // An all-floor map is stored as no terrain, so blank maps take the cheap path everywhere.
      terrain: (details.terrain ?? []).some(row => /[^.]/.test(row)) ? [...details.terrain!] : [],
      terrainTypes: details.terrainTypes ?? [],
      leyPoints: details.leyPoints ?? [],
      aspects: details.aspects ?? null,
      // A map with every cell at 0 is flat: stored as no heights (3M PR 6).
      heights: details.heights?.some(row => row.some(h => h !== 0)) ? details.heights.map(row => [...row]) : null,
      fogOfWar: details.fogOfWar ?? false,
    });
  }

  /** Back in the battle (SPRINT_H2_1 R7): the encounter's map, with everyone the viewer knows where they stand now. */
  @Action(RestoreEncounter)
  restoreEncounter(ctx: StateContext<MapStateModel>, { result }: RestoreEncounter) {
    const snapshot = result.encounter;
    if (!snapshot) return;
    const map = snapshot.started.map;
    this.mapInitialized(ctx, new MapInitialized(snapshot.started.encounterId, map.gridWidth, map.gridHeight, map.positions, {
      mapId: map.mapId, mapName: map.mapName, terrain: map.terrain, terrainTypes: map.terrainTypes,
      leyPoints: map.leyPoints, heights: map.heights, aspects: map.aspects, fogOfWar: snapshot.started.fogOfWar ?? false,
    }));
    this.planningPhaseStarted(ctx, new PlanningPhaseStarted(
      snapshot.planning.roundNumber, 0, snapshot.planning.combatants, snapshot.planning.apCosts));
  }

  @Action(ApplyResolutionPositions)
  applyResolutionPositions(ctx: StateContext<MapStateModel>, { positions }: ApplyResolutionPositions) {
    console.log('[map] ApplyResolutionPositions:', JSON.stringify(positions));
    ctx.patchState({ positions });
  }

  /**
   * Planning rows carry each combatant's cell (3C PR 2): in a fogged encounter an enemy that comes into sight between
   * rounds is placed from them. Rows without one leave positions as they are.
   */
  @Action(PlanningPhaseStarted)
  planningPhaseStarted(ctx: StateContext<MapStateModel>, { combatants }: PlanningPhaseStarted) {
    const placed = combatants.filter(c => c.position);
    if (placed.length === 0) return;
    const positions = { ...ctx.getState().positions };
    for (const c of placed) positions[c.id] = { x: c.position!.x, y: c.position!.y };
    ctx.patchState({ positions });
  }

    @Action(MonsterAdded)
  monsterAdded(ctx: StateContext<MapStateModel>, { payload }: MonsterAdded) {
    const state = ctx.getState();
    ctx.patchState({
      positions: {
        ...state.positions,
        [payload.monster.id]: { x: payload.spawnPosition.x, y: payload.spawnPosition.y },
      },
    });
  }
}
