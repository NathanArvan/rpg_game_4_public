import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideStore } from '@ngxs/store';
import { ComparePaneComponent } from './compare-pane.component';
import { UxVariantsService } from '../../../core/ux/ux-variants.service';
import { uxArea } from '../../../core/ux/ux-areas';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { MapState } from '../../../state/map/map.state';
import { FeedState } from '../../../state/feed/feed.state';
import { SessionState } from '../../../state/session/session.state';
import { GameHubService } from '../../../core/services/game-hub.service';
import { AuthService } from '../../../core/services/auth.service';

describe('ComparePaneComponent', () => {
  let fixture: ComponentFixture<ComparePaneComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ComparePaneComponent],
      providers: [
        provideStore([EncounterState, MapState, FeedState, SessionState]),
        { provide: GameHubService, useValue: jasmine.createSpyObj('GameHubService', ['planAction', 'lockIn']) },
        { provide: AuthService, useValue: { getUserId: () => 'lab-player' } },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(ComparePaneComponent);
    fixture.componentRef.setInput('area', uxArea('elevation')!);
    fixture.componentRef.setInput('variantId', 'plain');
    fixture.componentRef.setInput('letter', 'B');
    fixture.detectChanges();
  });

  it('draws its own variant without touching the app-wide choice', () => {
    const own = fixture.debugElement.injector.get(UxVariantsService);
    expect(own.variant('elevation')).toBe('plain');
    expect(TestBed.inject(UxVariantsService).variant('elevation')).toBe('chevrons');
  });

  it('labels itself with its letter and name', () => {
    const header = (fixture.nativeElement as HTMLElement).querySelector('.pane-header')!.textContent!;
    expect(header).toContain('B');
    expect(header).toContain('No slope marks');
    expect(header).not.toContain('current');
  });
});
