import { Injectable } from '@angular/core';
import { Subject } from 'rxjs';
import { Position } from '../../state/map/map.state.model';

/** Ask the map camera to centre on a cell; with `onlyIfOffscreen`, only when the cell isn't in view already. */
export interface CenterRequest {
  cell: Position;
  onlyIfOffscreen: boolean;
}

/**
 * Lets components outside the map ask its camera to move (SPRINT_3M M3), e.g. the encounter tracker centring on a
 * combatant whose token is off screen. The camera itself is view state owned by `MapViewportComponent`.
 */
@Injectable({ providedIn: 'root' })
export class MapCameraService {
  private readonly requests = new Subject<CenterRequest>();
  readonly centerRequests$ = this.requests.asObservable();

  centerOn(cell: Position, onlyIfOffscreen = false): void {
    this.requests.next({ cell, onlyIfOffscreen });
  }
}
