import { AspectsDto, LeyPointDto, TerrainTypeDto } from '../../contracts/hub-contracts.generated';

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
  /** Terrain rows, top first (codes from terrainTypes: '.' floor, '#' wall, '~' water, …); empty = every cell is floor. */
  terrain: string[];
  /** The server's terrain table (codes, names, costs, flags). */
  terrainTypes: TerrainTypeDto[];
  /** The map's ley points as authored (3M PR 4); empty for none. */
  leyPoints: LeyPointDto[];
  /** The server's aspect table (3M PR 4): which aspects oppose each other. Null before a map arrives. */
  aspects: AspectsDto | null;
  /** Height of each cell by row (3M PR 6); null for a flat map. */
  heights: number[][] | null;
  /** Fog of war is on (3C, SPRINT_3C V5): cells the viewer's characters don't see are fogged. */
  fogOfWar: boolean;
}

/** The map fields beyond size and positions that arrive with the encounter (SPRINT_3M M6). */
export type MapDetails = Partial<Pick<MapStateModel, 'mapId' | 'mapName' | 'terrain' | 'terrainTypes' | 'leyPoints' | 'aspects' | 'heights' | 'fogOfWar'>>;
