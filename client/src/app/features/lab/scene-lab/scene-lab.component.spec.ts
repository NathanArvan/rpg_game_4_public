import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { provideStore, Store } from '@ngxs/store';
import { GameHubService } from '../../../core/services/game-hub.service';
import { AuthService } from '../../../core/services/auth.service';
import { QuickBattleService } from '../../../core/services/quick-battle.service';
import { SceneLabComponent } from './scene-lab.component';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { MapState } from '../../../state/map/map.state';
import { FeedState } from '../../../state/feed/feed.state';
import { SessionState } from '../../../state/session/session.state';
import { ResolutionPlaybackService } from '../../../core/services/resolution-playback.service';
import { SCENES } from '../scenes';
import { UxVariantsService } from '../../../core/ux/ux-variants.service';
import { ReviewFocusService } from '../../../core/ux/review-focus.service';
import { CAPTURED_STORAGE_KEY } from '../captured-scenes';
import { OPPORTUNITY_ATTACK } from '../scenes/opportunity-attack.scene';

describe('SceneLabComponent', () => {
  let fixture: ComponentFixture<SceneLabComponent>;
  let store: Store;
  let router: Router;
  let playback: ResolutionPlaybackService;

  const open = async (url: string) => {
    await router.navigateByUrl(url);
    fixture.detectChanges();
    await fixture.whenStable();
  };

  beforeEach(async () => {
    localStorage.removeItem(CAPTURED_STORAGE_KEY);
    await TestBed.configureTestingModule({
      imports: [SceneLabComponent],
      providers: [
        provideRouter([{ path: 'lab', component: SceneLabComponent }]),
        provideStore([EncounterState, MapState, FeedState, SessionState]),
        { provide: GameHubService, useValue: jasmine.createSpyObj('GameHubService', ['planAction', 'lockIn', 'forceResolve', 'planEnemyAction', 'lockInEnemies']) },
        { provide: AuthService, useValue: { getUserId: () => 'lab-player' } },
        { provide: QuickBattleService, useValue: jasmine.createSpyObj('QuickBattleService', ['start', 'leave']) },
      ],
    }).compileComponents();
    router = TestBed.inject(Router);
    store = TestBed.inject(Store);
    playback = TestBed.inject(ResolutionPlaybackService);
    fixture = TestBed.createComponent(SceneLabComponent);
  });

  afterEach(() => fixture.destroy());

  it('opens the scene named in the URL on the real board', async () => {
    await open('/lab?scene=opportunity-attack');
    expect(fixture.componentInstance.scene().id).toBe('opportunity-attack');
    expect(store.selectSnapshot(MapState.positions)['hero']).toEqual({ x: 3, y: 2 });
    expect(store.selectSnapshot(EncounterState.combatants).map(c => c.id)).toEqual(['hero', 'goblin']);
  });

  it('falls back to the first scene for an unknown id', async () => {
    await open('/lab?scene=nope');
    expect(fixture.componentInstance.scene().id).toBe(SCENES[0].id);
  });

  it('views as the GM with view=gm', async () => {
    await open('/lab?scene=opportunity-attack&view=gm');
    expect(fixture.componentInstance.isGm()).toBeTrue();
    expect(fixture.componentInstance.myUserId()).toBe('lab-gm');
  });

  it('lists the beats and holds on the one in the URL', async () => {
    await open('/lab?scene=opportunity-attack');
    const lab = fixture.componentInstance;
    const hit = lab.beats().findIndex(b => b.detail.includes('opportunity attack'));
    expect(hit).toBeGreaterThanOrEqual(0);

    await open(`/lab?scene=opportunity-attack&beat=${hit}`);
    expect(playback.paused()).toBeTrue();
    expect(lab.currentBeat()).toBe(hit);
    expect(playback.hpOf(store.selectSnapshot(EncounterState.combatants).find(c => c.id === 'hero')!)).toBe(11);
  });

  it('sets the playback speed from the URL, and puts the playback service back on leaving', async () => {
    await open('/lab?scene=opportunity-attack&speed=0.5');
    expect(playback.speed()).toBe(0.5);
    fixture.destroy();
    expect(playback.speed()).toBe(1);
    expect(playback.paused()).toBeFalse();
  });

  it('draws the variants named in the URL, and puts the defaults back on leaving', async () => {
    const variants = TestBed.inject(UxVariantsService);
    await open('/lab?scene=elevation&variant=elevation:plain');
    expect(variants.variant('elevation')).toBe('plain');
    fixture.destroy();
    expect(variants.variant('elevation')).toBe('chevrons');
  });

  it('compares an area: one lettered pane per variant, the default first, instead of the board', async () => {
    await open('/lab?scene=elevation&compare=elevation');
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('app-combat-layout')).toBeNull();
    const panes = Array.from(el.querySelectorAll('app-compare-pane'));
    expect(panes.map(p => p.querySelector('.letter')!.textContent)).toEqual(['A', 'B']);
    expect(panes[0].textContent).toContain('current');
    expect(el.querySelectorAll('app-compare-pane app-grid').length).toBe(2);
  });

  it('ignores an unknown compare area', async () => {
    await open('/lab?scene=elevation&compare=nope');
    expect(fixture.componentInstance.compareArea()).toBeNull();
    expect((fixture.nativeElement as HTMLElement).querySelector('app-combat-layout')).not.toBeNull();
  });

  it('focuses on one actor from the URL, only someone in the scene, and lets go on leaving', async () => {
    const focus = TestBed.inject(ReviewFocusService);
    await open('/lab?scene=opportunity-attack&focus=goblin');
    expect(focus.focusId()).toBe('goblin');
    expect(focus.isDimmed('hero')).toBeTrue();
    await open('/lab?scene=opportunity-attack&focus=nobody');
    expect(focus.focusId()).toBeNull();
    await open('/lab?scene=opportunity-attack&focus=goblin');
    fixture.destroy();
    expect(focus.focusId()).toBeNull();
  });

  it('adds a pasted captured round, opens it in its default view, and keeps it in this browser', async () => {
    await open('/lab?scene=elevation');
    const lab = fixture.componentInstance;
    const captured = { ...OPPORTUNITY_ATTACK, id: 'captured-test-r1', title: 'Captured: test', defaultView: 'gm' };
    lab.addCaptured(JSON.stringify(captured));
    await fixture.whenStable();
    expect(lab.scene().id).toBe('captured-test-r1');
    expect(lab.isGm()).toBeTrue();
    expect(JSON.parse(localStorage.getItem(CAPTURED_STORAGE_KEY)!).map((s: { id: string }) => s.id)).toEqual(['captured-test-r1']);

    lab.removeCaptured('captured-test-r1');
    await fixture.whenStable();
    expect(lab.captured()).toEqual([]);
    expect(lab.scene().id).toBe(SCENES[0].id);
  });

  it('refuses a bad paste, or one that would replace a built-in scene', async () => {
    await open('/lab?scene=elevation');
    const lab = fixture.componentInstance;
    lab.addCaptured('nope');
    expect(lab.pasteError()).toContain('JSON');
    lab.addCaptured(JSON.stringify(OPPORTUNITY_ATTACK));
    expect(lab.pasteError()).toContain('built-in');
    expect(lab.captured()).toEqual([]);
  });
});
