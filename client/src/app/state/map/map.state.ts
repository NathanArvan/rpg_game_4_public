import { Injectable } from '@angular/core';
import { Action, Selector, State, StateContext } from '@ngxs/store';
import { ApplyResolutionPositions, MapInitialized } from './map.actions';
import { MapStateModel, Position } from './map.state.model';
import { MonsterAdded } from '../encounter/encounter.actions';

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
    heights: null,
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

  @Selector()
  static mapName(state: MapStateModel): string | null {
    return state.mapName;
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
      heights: details.heights ?? null,
    });
  }

  @Action(ApplyResolutionPositions)
  applyResolutionPositions(ctx: StateContext<MapStateModel>, { positions }: ApplyResolutionPositions) {
    console.log('[map] ApplyResolutionPositions:', JSON.stringify(positions));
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
