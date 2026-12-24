import { HttpErrorResponse } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable, of, throwError } from 'rxjs';
import { BattleReport } from '../battles/battle.model';

/** Stands in for `BattleReportService` in the Scene Lab: the scene's own report, so an ending needs no server. */
@Injectable()
export class LabBattleReportService {
  report: BattleReport | null = null;

  get(_encounterId: string): Observable<BattleReport> {
    return this.report ? of(this.report) : throwError(() => new HttpErrorResponse({ status: 404 }));
  }
}
