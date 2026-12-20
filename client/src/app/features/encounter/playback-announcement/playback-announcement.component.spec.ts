import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideStore } from '@ngxs/store';
import { PlaybackAnnouncementComponent } from './playback-announcement.component';
import { ResolutionPlaybackService } from '../../../core/services/resolution-playback.service';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { MapState } from '../../../state/map/map.state';

describe('PlaybackAnnouncementComponent', () => {
  let fixture: ComponentFixture<PlaybackAnnouncementComponent>;
  let playback: ResolutionPlaybackService;
  const el = (): HTMLElement => fixture.nativeElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [PlaybackAnnouncementComponent],
      providers: [provideStore([EncounterState, MapState])],
    }).compileComponents();
    playback = TestBed.inject(ResolutionPlaybackService);
    fixture = TestBed.createComponent(PlaybackAnnouncementComponent);
    fixture.detectChanges();
  });

  afterEach(() => playback.announcement.set(null));

  it('shows no card without one', () => {
    expect(el().querySelector('[data-testid="playback-announcement"]')).toBeNull();
  });

  it('shows the card: who, the roll, what it had to beat and the outcome, coloured by its tone', () => {
    playback.announcement.set({
      title: 'Mira → Goblin · Power Strike', roll: 'd20 14 + 3 accuracy + 2 high ground = 19', vs: 'Dodge 12 = 12',
      outcome: 'HIT', detail: '6 damage', tone: 'hit',
    });
    fixture.detectChanges();
    const card = el().querySelector('[data-testid="playback-announcement"]')!;
    expect(card.classList).toContain('tone-hit');
    expect(card.textContent).toContain('Mira → Goblin · Power Strike');
    expect(card.querySelector('[data-testid="announcement-roll"]')!.textContent).toContain('+ 2 high ground = 19');
    expect(card.textContent).toContain('vs Dodge 12 = 12');
    expect(card.querySelector('[data-testid="announcement-outcome"]')!.textContent!.trim()).toBe('HIT');
  });

  it('keeps its strip when there is no card, with a hint while no round is playing', () => {
    expect(el().querySelector('[data-testid="announcement-strip"]')).not.toBeNull();
    expect(el().querySelector('.idle')!.textContent).toContain('explained here');

    playback.playing.set(true);   // between two cards: an empty strip, no hint
    fixture.detectChanges();
    expect(el().querySelector('[data-testid="announcement-strip"]')).not.toBeNull();
    expect(el().querySelector('.idle')).toBeNull();
    playback.playing.set(false);
  });
});
