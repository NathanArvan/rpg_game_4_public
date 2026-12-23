import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable, shareReplay } from 'rxjs';
import { ClassSummaryDto } from '../../contracts/api-contracts.generated';

/** The classes (H2.1) for the character screen's class picker (GET /api/classes, SPRINT_H2_1 K1, P3). */
@Injectable({
  providedIn: 'root'
})
export class ClassCatalogService {
  private classes$?: Observable<ClassSummaryDto[]>;

  constructor(private http: HttpClient) { }

  /** Every class, in file order. Fetched once and cached; they only change when the server restarts. */
  getClasses(): Observable<ClassSummaryDto[]> {
    this.classes$ ??= this.http.get<ClassSummaryDto[]>('/api/classes').pipe(shareReplay(1));
    return this.classes$;
  }
}
