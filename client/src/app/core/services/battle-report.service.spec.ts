import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { makeBattleReport } from '../../testing/builders';
import { BattleReportService } from './battle-report.service';

describe('BattleReportService', () => {
  let service: BattleReportService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(BattleReportService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('asks for a page, sending only the filters that are set', () => {
    service.list().subscribe();
    http.expectOne('/api/battles?page=1');
    service.list({ page: 2, presetId: 'skirmish', outcome: '' }).subscribe();
    http.expectOne('/api/battles?page=2&presetId=skirmish');
  });

  it('gets one report', () => {
    let name = '';
    service.get('enc-1').subscribe(r => name = r.name);
    http.expectOne('/api/battles/enc-1').flush(makeBattleReport({ name: 'Ruins' }));
    expect(name).toBe('Ruins');
  });
});
