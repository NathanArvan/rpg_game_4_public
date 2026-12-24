import { Component, DestroyRef, OnDestroy, OnInit, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, ParamMap, Router } from '@angular/router';
import { Store } from '@ngxs/store';
import { CombatLayoutComponent } from '../../encounter/combat-layout/combat-layout.component';
import { ResolutionPlaybackService } from '../../../core/services/resolution-playback.service';
import { PLAYBACK_TIMING, buildTimeline } from '../../../core/services/playback-timeline';
import { ClearEncounter } from '../../../state/encounter/encounter.actions';
import { ClearFeed } from '../../../state/feed/feed.actions';
import { SCENES } from '../scenes';
import { loadCaptured, parseScene, saveCaptured, toSceneModule } from '../captured-scenes';
import { ReviewFocusService } from '../../../core/ux/review-focus.service';
import { CameraLinkService } from '../../../core/ux/camera-link.service';
import { copyOrDownload } from '../../../core/ux/clipboard';
import { BattleReportViewComponent } from '../../battles/battle-report-view/battle-report-view.component';
import { BattleReportService } from '../../../core/services/battle-report.service';
import { LabBattleReportService } from '../lab-battle-report.service';
import { LabScene, SCENE_KINDS } from '../scenes/scene.model';
import { sceneSeedActions } from '../scene-seed';
import { describeBeat } from '../beat-label';
import { parseTimingParam } from '../timing-param';
import { ComparePaneComponent } from '../compare-pane/compare-pane.component';
import { UxVariantsService } from '../../../core/ux/ux-variants.service';
import { UX_AREAS, UxArea, formatVariantParam, parseVariantParam, uxArea } from '../../../core/ux/ux-areas';

export type LabView = 'player' | 'gm';
export const LAB_SPEEDS = [0.25, 0.5, 1, 2] as const;

/**
 * The Scene Lab (`/lab`, docs/design/SCENE_LAB.md): puts a hand-written scene on the real combat layout and plays its
 * round back with review controls (pause, step, speed, loop, jump to a beat). Everything you'd want to link to lives in
 * the URL: `?scene=<id>&view=player|gm&beat=<n>&speed=<x>&variant=<area>:<variant>,…&compare=<area>&focus=<combatantId>`
 * `&timing=<name>:<ms>,…` (other pause lengths to try, see `timing-param.ts`).
 *
 * UX variants (`core/ux/ux-areas.ts`): `variant` draws the board in other variants; `compare` swaps the board for one
 * pane per variant of an area, side by side, all showing the same scene and playback.
 */
@Component({
  selector: 'app-scene-lab',
  standalone: true,
  imports: [CombatLayoutComponent, ComparePaneComponent, BattleReportViewComponent],
  templateUrl: './scene-lab.component.html',
  styleUrl: './scene-lab.component.scss',
  // Compare panes' cameras move together (each viewport finds this one).
  // The result overlay gets the scene's report instead of asking the API.
  providers: [CameraLinkService, LabBattleReportService, { provide: BattleReportService, useExisting: LabBattleReportService }],
})
export class SceneLabComponent implements OnInit, OnDestroy {
  private readonly store = inject(Store);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  readonly playback = inject(ResolutionPlaybackService);
  readonly variants = inject(UxVariantsService);
  readonly areas = UX_AREAS;
  readonly reviewFocus = inject(ReviewFocusService);
  readonly cameraLink = inject(CameraLinkService);
  private readonly labReports = inject(LabBattleReportService);

  readonly kinds = SCENE_KINDS;
  readonly speeds = LAB_SPEEDS;
  readonly scenesByKind = SCENE_KINDS.map(k => ({ ...k, scenes: SCENES.filter(s => s.kind === k.kind) }));
  /** Rounds captured with 📋 Copy round and pasted in (this browser only). */
  readonly captured = signal<LabScene[]>(loadCaptured());
  readonly allScenes = computed(() => [...SCENES, ...this.captured()]);
  /** The ＋ Captured round box is open, and what's wrong with the last paste. */
  readonly pasteOpen = signal(false);
  readonly pasteError = signal<string | null>(null);
  readonly copied = signal<string | null>(null);

  readonly scene = signal<LabScene>(SCENES[0]);
  readonly view = signal<LabView>('player');
  readonly loop = signal(false);
  /** The area being compared, or null for the normal board. */
  readonly compareArea = signal<UxArea | null>(null);
  /** Compare panes: one per variant, lettered, the default first. */
  readonly panes = computed(() => (this.compareArea()?.variants ?? []).map((v, i) => ({ id: v.id, letter: String.fromCharCode(65 + i) })));
  /** Columns for the compare grid: side by side up to three, then rows. */
  readonly compareColumns = computed(() => {
    const n = this.panes().length;
    return n <= 3 ? n : n === 4 ? 2 : 3;
  });
  /** Set once this page starts a playback, so the loop doesn't fire on a playback it didn't start. */
  private readonly started = signal(false);

  readonly isGm = computed(() => this.view() === 'gm');
  readonly myUserId = computed(() => this.isGm() ? this.scene().viewers.gm : this.scene().viewers.player);
  /** Pause and animation lengths being tried (`?timing=`), over the defaults. */
  readonly timing = signal(PLAYBACK_TIMING);
  /** The scene's beats, listed before it plays (same builder and inputs as playback, so the indices match). */
  readonly beats = computed(() => {
    const scene = this.scene();
    if (!scene.resolution) return [];
    const conditionsBefore = Object.fromEntries(scene.planning.map(p => [p.id, p.conditions ?? []]));
    const hpBefore = Object.fromEntries(scene.planning.map(p => [p.id, p.currentHp]));
    return buildTimeline(scene.resolution, this.timing(), conditionsBefore, undefined, hpBefore).map((beat, index) => ({ index, ...describeBeat(beat) }));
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
    this.playback.restoreSpeed();
    this.playback.setTiming({});
    this.playback.reset();
    this.variants.reset();
    this.reviewFocus.focusId.set(null);
    this.store.dispatch([new ClearEncounter(), new ClearFeed()]);
  }

  selectScene(id: string): void {
    this.navigate({ scene: id, beat: null, view: null, focus: null });
  }

  setView(view: LabView): void {
    this.navigate({ view: view === (this.scene().defaultView ?? 'player') ? null : view });
  }

  /** Dims everyone but this combatant (null: nobody). */
  setFocus(combatantId: string | null): void {
    this.navigate({ focus: combatantId || null });
  }

  toggleCameraLink(): void {
    this.cameraLink.enabled.update(on => !on);
  }

  /** Adds a scene pasted from 📋 Copy round (replacing one with the same id) and opens it. */
  addCaptured(text: string): void {
    const result = parseScene(text);
    if ('error' in result) {
      this.pasteError.set(result.error);
      return;
    }
    if (SCENES.some(s => s.id === result.scene.id)) {
      this.pasteError.set(`"${result.scene.id}" is already a built-in scene.`);
      return;
    }
    const list = [...this.captured().filter(s => s.id !== result.scene.id), result.scene];
    this.captured.set(list);
    saveCaptured(list);
    this.pasteError.set(null);
    this.pasteOpen.set(false);
    this.selectScene(result.scene.id);
  }

  removeCaptured(id: string): void {
    const list = this.captured().filter(s => s.id !== id);
    this.captured.set(list);
    saveCaptured(list);
    if (this.scene().id === id) this.selectScene(SCENES[0].id);
  }

  /** Copies a captured scene as a `.scene.ts` module, to keep it in the repo. */
  async copyAsModule(scene: LabScene): Promise<void> {
    const how = await copyOrDownload(toSceneModule(scene), `${scene.id}.scene.ts`);
    this.copied.set(how === 'copied'
      ? `Copied as ${scene.id}.scene.ts: save it in features/lab/scenes/ and list it in scenes/index.ts.`
      : `Saved ${scene.id}.scene.ts: move it to features/lab/scenes/ and list it in scenes/index.ts.`);
  }

  setSpeed(speed: number): void {
    this.navigate({ speed: speed === 1 ? null : speed });
  }

  /** Draws the board with this variant of an area. */
  setVariant(areaId: string, variantId: string): void {
    this.navigate({ variant: formatVariantParam({ ...this.variants.all(), [areaId]: variantId }) });
  }

  /** Shows every variant of an area side by side (null: back to the board). */
  compare(areaId: string | null): void {
    this.navigate({ compare: areaId });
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
    const scene = this.allScenes().find(s => s.id === p.get('scene')) ?? SCENES[0];
    const sceneChanged = !this.seeded || scene.id !== this.scene().id;
    const view = p.get('view') ?? scene.defaultView;
    this.view.set(view === 'gm' ? 'gm' : 'player');
    const focus = p.get('focus');
    this.reviewFocus.focusId.set(focus && scene.combatants.some(c => c.id === focus) ? focus : null);
    this.variants.setAll(parseVariantParam(p.get('variant')));
    this.compareArea.set(uxArea(p.get('compare')) ?? null);
    const speed = Number(p.get('speed'));
    this.playback.setSpeed(LAB_SPEEDS.includes(speed as never) ? speed : 1);
    this.playback.setTiming(parseTimingParam(p.get('timing')));
    this.timing.set(this.playback.timing);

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
    this.labReports.report = this.scene().report ?? null;
    this.store.dispatch(sceneSeedActions(this.scene()));
  }

  private navigate(params: Record<string, string | number | null>): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: params, queryParamsHandling: 'merge', replaceUrl: true });
  }
}
