import { MapDetails, Position } from './map.state.model';

export class MapInitialized {
  static readonly type = '[Map] Initialized';
  constructor(
    public encounterId: string,
    public gridWidth: number,
    public gridHeight: number,
    public positions: Record<string, Position>,
    /** The map file's id, name, terrain and so on (3M.2); left out: a blank map. */
    public details: MapDetails = {},
  ) {}
}

export class ApplyResolutionPositions {
  static readonly type = '[Map] Apply Resolution Positions';
  constructor(public positions: Record<string, Position>) {}
}
