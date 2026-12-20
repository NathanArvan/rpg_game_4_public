import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideStore } from '@ngxs/store';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { RoundBannerComponent } from './round-banner.component';
import { ResolutionPlaybackService, SPEED_STORAGE_KEY } from '../../../core/services/resolution-playback.service';

describe('RoundBannerComponent', () => {
  let component: RoundBannerComponent;
  let fixture: ComponentFixture<RoundBannerComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [RoundBannerComponent],
      providers: [provideStore([EncounterState])],
    }).compileComponents();

    fixture = TestBed.createComponent(RoundBannerComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  describe('playback controls', () => {
    let playback: ResolutionPlaybackService;
    const el = (): HTMLElement => fixture.nativeElement;

    beforeEach(() => {
      playback = TestBed.inject(ResolutionPlaybackService);
    });

    afterEach(() => {
      playback.playing.set(false);
      playback.setSpeed(1);
      localStorage.removeItem(SPEED_STORAGE_KEY);
    });

    it('shows Skip and the speeds only while a round plays back', () => {
      expect(el().querySelector('[data-testid="playback-skip"]')).toBeNull();
      playback.playing.set(true);
      fixture.detectChanges();
      expect(el().querySelector('[data-testid="playback-skip"]')).not.toBeNull();
      expect([...el().querySelectorAll('.speed')].map(b => b.textContent!.trim())).toEqual(['1×', '1.5×', '2×']);
    });

    it('sets and remembers the speed, and skips to the end of the round', () => {
      const skip = spyOn(playback, 'skipToEnd');
      playback.playing.set(true);
      fixture.detectChanges();

      (el().querySelector('[data-testid="playback-speed-1.5"]') as HTMLButtonElement).click();
      fixture.detectChanges();
      expect(playback.speed()).toBe(1.5);
      expect(localStorage.getItem(SPEED_STORAGE_KEY)).toBe('1.5');
      expect(el().querySelector('.speed.active')!.textContent!.trim()).toBe('1.5×');

      (el().querySelector('[data-testid="playback-skip"]') as HTMLButtonElement).click();
      expect(skip).toHaveBeenCalled();
    });
  });
});
