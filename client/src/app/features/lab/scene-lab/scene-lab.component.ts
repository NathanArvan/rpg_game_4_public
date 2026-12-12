import { Component, DestroyRef, OnDestroy, OnInit, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, ParamMap, Router } from '@angular/router';
import { Store } from '@ngxs/store';
import { CombatLayoutComponent } from '../../encounter/combat-layout/combat-layout.component';
import { ResolutionPlaybackService } from '../../../core/services/resolution-playback.service';
import { PLAYBACK_TIMING, buildTimeline } from '../../../core/services/playback-timeline';
import { ClearEncounter } from '../../../state/encounter/encounter.actions';
import { ClearFeed } from '../../../state/feed/feed.actions';
import { SCENES, sceneById } from '../scenes';
import { LabScene, SCENE_KINDS } from '../scenes/scene.model';
import { sceneSeedActions } from '../scene-seed';
import { describeBeat } from '../beat-label';

export type LabView = 'player' | 'gm';
export const LAB_SPEEDS = [0.25, 0.5, 1, 2] as const;

/**
 * The Scene Lab (`/lab`, docs/design/SCENE_LAB.md): puts a hand-written scene on the real combat layout and plays its
 * round back with review controls (pause, step, speed, loop, jump to a beat). Everything you'd want to link to lives in
 * the URL: `?scene=<id>&view=player|gm&beat=<n>&speed=<x>`.
 */
@Component({
  selector: 'app-scene-lab',
  standalone: true,
  imports: [CombatLayoutComponent],
  templateUrl: './scene-lab.component.html',
  styleUrl: './scene-lab.component.scss',
})
export class SceneLabComponent implements OnInit, OnDestroy {
  private readonly store = inject(Store);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  readonly playback = inject(ResolutionPlaybackService);

  readonly kinds = SCENE_KINDS;
  readonly speeds = LAB_SPEEDS;
  readonly scenesByKind = SCENE_KINDS.map(k => ({ ...k, scenes: SCENES.filter(s => s.kind === k.kind) }));

  readonly scene = signal<LabScene>(SCENES[0]);
  readonly view = signal<LabView>('player');
  readonly loop = signal(false);
  /** Set once this page starts a playback, so the loop doesn't fire on a playback it didn't start. */
  private readonly started = signal(false);

  readonly isGm = computed(() => this.view() === 'gm');
  readonly myUserId = computed(() => this.isGm() ? this.scene().viewers.gm : this.scene().viewers.player);
  /** The scene's beats, listed before it plays (same builder and inputs as playback, so the indices match). */
  readonly beats = computed(() => {
    const scene = this.scene();
    if (!scene.resolution) return [];
    const conditionsBefore = Object.fromEntries(scene.planning.map(p => [p.id, p.conditions ?? []]));
    return buildTimeline(scene.resolution, PLAYBACK_TIMING, conditionsBefore).map((beat, index) => ({ index, ...describeBeat(beat) }));
  });
  /** The beat on screen, or -1 when the round isn't playing. */
  readonly currentBeat = computed(() => this.playback.playing() ? this.playback.beatIndex() : -1);

  private beatParam: number | null = null;
  private seeded = false;

  constructor() {
    // Loop: start the round again a moment after it ends.
    effect(() => {
      const playing = this.playback.playing();
      if (playing || !untracked(this.started) || !untracked(this.loop)) return;
      setTimeout(() => { if (this.loop() && !this.playback.playing()) this.playRound(); }, 800);
    });
  }

  ngOnInit(): void {
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(p => this.applyParams(p));
  }

  ngOnDestroy(): void {
    // The playback service is app-wide: leave it as live play expects it.
    this.playback.resume();
    this.playback.setSpeed(1);
    this.playback.reset();
    this.store.dispatch([new ClearEncounter(), new ClearFeed()]);
  }

  selectScene(id: string): void {
    this.navigate({ scene: id, beat: null });
  }

  setView(view: LabView): void {
    this.navigate({ view: view === 'player' ? null : view });
  }

  setSpeed(speed: number): void {
    this.navigate({ speed: speed === 1 ? null : speed });
  }

  toggleLoop(): void {
    this.loop.update(l => !l);
  }

  /** Back to the board as the planning phase opens. */
  resetScene(): void {
    this.started.set(false);
    this.navigate({ beat: null });
    this.seed();
  }

  /** Plays the round from the start, at the chosen speed. */
  playRound(): void {
    const resolution = this.scene().resolution;
    if (!resolution) return;
    this.navigate({ beat: null });
    this.seed();
    this.playback.resume();
    this.started.set(true);
    this.playback.receiveResolution(resolution);
  }

  togglePause(): void {
    if (!this.playback.playing()) { this.playRound(); return; }
    if (this.playback.paused()) this.playback.resume(); else this.playback.pause();
  }

  /** One beat on: from the start if the round isn't playing. */
  step(): void {
    if (this.playback.playing()) { this.playback.step(); return; }
    this.focusBeat(0);
  }

  /** Links to a beat: the URL change replays the round up to it and holds there. */
  goToBeat(index: number): void {
    if (index === this.beatParam) this.focusBeat(index); // same URL: no navigation event
    else this.navigate({ beat: index });
  }

  private applyParams(p: ParamMap): void {
    const scene = sceneById(p.get('scene')) ?? SCENES[0];
    const sceneChanged = !this.seeded || scene.id !== this.scene().id;
    this.view.set(p.get('view') === 'gm' ? 'gm' : 'player');
    const speed = Number(p.get('speed'));
    this.playback.setSpeed(LAB_SPEEDS.includes(speed as never) ? speed : 1);

    const beatText = p.get('beat');
    const beat = beatText !== null && /^\d+$/.test(beatText) ? Number(beatText) : null;
    if (sceneChanged) {
      this.scene.set(scene);
      this.started.set(false);
      this.seed();
    }
    if (beat !== null && (sceneChanged || beat !== this.beatParam)) this.focusBeat(Math.min(beat, Math.max(0, this.beats().length - 1)));
    this.beatParam = beat;
  }

  /** Replays the round straight to `index` (earlier beats applied at once) and holds on it, paused. */
  private focusBeat(index: number): void {
    const resolution = this.scene().resolution;
    if (!resolution) return;
    this.seed();
    this.playback.pause();
    this.started.set(true);
    this.playback.receiveResolution(resolution, { fastForwardTo: index });
  }

  private seed(): void {
    this.seeded = true;
    this.store.dispatch(sceneSeedActions(this.scene()));
  }

  private navigate(params: Record<string, string | number | null>): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: params, queryParamsHandling: 'merge', replaceUrl: true });
  }
}
