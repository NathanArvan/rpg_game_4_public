import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { BattleList, BattleReport } from '../../features/battles/battle.model';

export interface BattleFilter {
  page?: number;
  presetId?: string | null;
  /** 'party' | 'enemy' | 'draw' | 'retreat' | 'abandoned' */
  outcome?: string | null;
}

/** Past battles and their reports (H2.2b, GET /api/battles). */
@Injectable({
  providedIn: 'root'
})
export class BattleReportService {
  constructor(private http: HttpClient) { }

  /** The caller's past battles, newest first. */
  list({ page = 1, presetId, outcome }: BattleFilter = {}): Observable<BattleList> {
    let params = new HttpParams().set('page', page);
    if (presetId) params = params.set('presetId', presetId);
    if (outcome) params = params.set('outcome', outcome);
    return this.http.get<BattleList>('/api/battles', { params });
  }

  /** One battle's report. 404 while it's still being fought, or when no round of it was counted. */
  get(encounterId: string): Observable<BattleReport> {
    return this.http.get<BattleReport>(`/api/battles/${encodeURIComponent(encounterId)}`);
  }
}
