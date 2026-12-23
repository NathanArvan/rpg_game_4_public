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

  it('shows a multi-target attack as one column per target, each coloured by its outcome', () => {
    playback.announcement.set({
      title: 'Kestrel → Goblin, Orc · Twin Shot', outcome: '1 HIT · 1 MISS', tone: 'hit',
      targets: [
        { name: 'Goblin', outcome: 'HIT', roll: 'd20 14 + 3 accuracy = 17', vs: 'Dodge 12 = 12', detail: '4 damage', tone: 'hit' },
        { name: 'Orc', outcome: 'MISS', roll: 'd20 3 + 3 accuracy = 6', vs: 'Dodge 12 = 12', tone: 'miss' },
      ],
    });
    fixture.detectChanges();
    const columns = el().querySelectorAll('[data-testid="announcement-target"]');
    expect(columns.length).toBe(2);
    expect(columns[0].classList).toContain('tone-hit');
    expect(columns[0].textContent).toContain('Goblin');
    expect(columns[0].textContent).toContain('4 damage');
    expect(columns[1].classList).toContain('tone-miss');
    expect(columns[1].textContent).toContain('vs Dodge 12 = 12');
    expect(el().querySelector('[data-testid="announcement-roll"]')).toBeNull();
  });

  it('takes no room while planning, and keeps its height while a round plays, between cards too', () => {
    const strip = () => el().querySelector<HTMLElement>('[data-testid="announcement-strip"]')!;
    expect(strip().classList).toContain('hidden');

    playback.playing.set(true);   // between two cards: an empty strip of the same height
    fixture.detectChanges();
    expect(strip().classList).not.toContain('hidden');
    expect(fixture.nativeElement.classList).toContain('shown');
    playback.playing.set(false);
  });
});
