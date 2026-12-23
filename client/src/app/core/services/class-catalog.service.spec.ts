import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';

import { ClassCatalogService } from './class-catalog.service';
import { ClassSummaryDto } from '../../contracts/api-contracts.generated';

describe('ClassCatalogService', () => {
  let service: ClassCatalogService;
  let http: HttpTestingController;
  const ranger: ClassSummaryDto = { id: 'ranger', name: 'Ranger', role: 'Archer', description: 'Shoots.' };

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(ClassCatalogService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('fetches the classes once and caches them', () => {
    let first: ClassSummaryDto[] = [];
    let second: ClassSummaryDto[] = [];
    service.getClasses().subscribe(c => first = c);
    service.getClasses().subscribe(c => second = c);

    http.expectOne('/api/classes').flush([ranger]);

    expect(first.map(c => c.id)).toEqual(['ranger']);
    expect(second).toBe(first);
  });
});
