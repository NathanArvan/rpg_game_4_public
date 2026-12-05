import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';

import { MapCatalogService } from './map-catalog.service';
import { MapSummaryDto } from '../../contracts/api-contracts.generated';

describe('MapCatalogService', () => {
  let service: MapCatalogService;
  let http: HttpTestingController;
  const farmstead: MapSummaryDto = { id: 'farmstead', name: 'Farmstead', description: 'A farm', width: 24, height: 20 };

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(MapCatalogService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('fetches the maps once and caches them', () => {
    let first: MapSummaryDto[] = [];
    let second: MapSummaryDto[] = [];
    service.getMaps().subscribe(m => first = m);
    service.getMaps().subscribe(m => second = m);

    http.expectOne('/api/maps').flush([farmstead]);

    expect(first.map(m => m.id)).toEqual(['farmstead']);
    expect(second).toBe(first);
  });

  it('labels a map with its size', () => {
    expect(MapCatalogService.label(farmstead)).toBe('Farmstead (24×20)');
  });
});
