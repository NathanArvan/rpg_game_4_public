import { LeyPointDto, TerrainTypeDto } from '../../contracts/hub-contracts.generated';

export interface Position {
  x: number;
  y: number;
}

export interface MapStateModel {
  gridWidth: number;
  gridHeight: number;
  positions: Record<string, Position>; // keyed by combatantId
  /** The map file it came from (3M.2), or null for a blank map. */
  mapId: string | null;
  mapName: string | null;
  /** Terrain rows, top first ('.' floor, '#' wall); empty = every cell is floor. */
  terrain: string[];
  /** The server's terrain table (codes, names, costs, flags). */
  terrainTypes: TerrainTypeDto[];
  /** The map's ley points (3M PR 4); empty until then. */
  leyPoints: LeyPointDto[];
  /** Height of each cell by row (3M PR 6); null for a flat map. */
  heights: number[][] | null;
}

/** The map fields beyond size and positions that arrive with the encounter (SPRINT_3M M6). */
export type MapDetails = Partial<Pick<MapStateModel, 'mapId' | 'mapName' | 'terrain' | 'terrainTypes' | 'leyPoints' | 'heights'>>;
