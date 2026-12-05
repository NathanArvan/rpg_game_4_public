import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable, shareReplay } from 'rxjs';
import { MapSummaryDto } from '../../contracts/api-contracts.generated';

/** The map files (3M.2) the GM can pick before Start Encounter (GET /api/maps). */
@Injectable({
  providedIn: 'root'
})
export class MapCatalogService {
  private maps$?: Observable<MapSummaryDto[]>;

  constructor(private http: HttpClient) { }

  /** Every map file, by name. Fetched once and cached; they only change when the server restarts. */
  getMaps(): Observable<MapSummaryDto[]> {
    this.maps$ ??= this.http.get<MapSummaryDto[]>('/api/maps').pipe(shareReplay(1));
    return this.maps$;
  }

  /** "Farmstead (24×20)", for the picker. */
  static label(m: MapSummaryDto): string {
    return `${m.name} (${m.width}×${m.height})`;
  }
}
