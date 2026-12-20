import {
  AfterViewInit, ChangeDetectionStrategy, Component, DestroyRef, ElementRef, HostListener, NgZone, ViewChild, computed,
  effect, inject, input, model, signal, untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Actions, ofActionDispatched } from '@ngxs/store';
import { EncounterStarted } from '../../../state/encounter/encounter.actions';
import { Position } from '../../../state/map/map.state.model';
import { ResolutionPlaybackService } from '../../../core/services/resolution-playback.service';
import { MapCameraService } from '../../../core/services/map-camera.service';
import {
  Camera, DRAG_THRESHOLD_PX, Size, boardSize, cellCenter, centerOnPoint, clampPan, fitCamera, frameTarget, isCellInView,
  lerpCamera, startCamera, zoomAround,
} from './camera';
import { UxVariantsService } from '../../../core/ux/ux-variants.service';
import { PlaybackAnnouncementComponent } from '../playback-announcement/playback-announcement.component';
import { CameraLinkService } from '../../../core/ux/camera-link.service';
import { DEFAULT_PALETTE, FOG_LEGEND_ENTRY, MapPalette, drawMap, readPalette, terrainLegend } from './map-render';
import { TerrainInfo } from '../../../rules/pathfinder';
import { EMPTY_LEY_FIELD, LeyField, LeyPointSpec } from '../../../rules/ley-field';

/** `localStorage` key for the 🎥 follow toggle (SPRINT_3M M4). */
export const FOLLOW_STORAGE_KEY = 'rpg.map.followPlayback';
/** How long the camera takes to ease to a new spot (follow, center on). */
export const EASE_MS = 250;
/** Zoom step of the + / − buttons and keys. */
const ZOOM_STEP = 1.25;
/** Pan step of the arrow / WASD keys, in screen pixels. */
const KEY_PAN_PX = 64;

interface Press {
  pointerId: number;
  startX: number;
  startY: number;
  camera: Camera;
}

/**
 * The map's viewport (SPRINT_3M M2–M4): owns the camera and hosts the board, projected in by the grid.
 *
 * Three layers: a canvas the size of the viewport under everything, redrawn for the visible part of the map when the
 * camera, the viewport's size or the map changes (`map-render.ts`); then the board (the grid's transparent cell layer
 * and its token layer), moved by one CSS `transform`.
 *
 * Camera: drag to pan (a press that moves less than 5 px is still a click), middle-drag, arrow keys / WASD, edge
 * buttons; wheel zooms around the pointer, + / −, Fit; C or ◎ centres on the selected character. At the start of an
 * encounter it fits the map if cells stay at least ~20 px, else centres on the party at zoom 1, and keeps doing so on
 * resizes until the camera is moved. During playback it follows the cells each beat involves, unless the user moves
 * it (paused until the next round) or turns 🎥 off (kept in `localStorage`). Camera state is view state: here, not in
 * the store.
 */
@Component({
  selector: 'app-map-viewport',
  imports: [PlaybackAnnouncementComponent],
  templateUrl: './map-viewport.component.html',
  styleUrl: './map-viewport.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MapViewportComponent implements AfterViewInit {
  readonly gridWidth = input.required<number>();
  readonly gridHeight = input.required<number>();
  /** The map's terrain rows (3M.2); empty for a blank map. The canvas draws its walls. */
  readonly terrain = input<readonly string[]>([]);
  /** The server's terrain table (3M PR 5): names, costs and flags for the legend. */
  readonly terrainTypes = input<readonly TerrainInfo[]>([]);
  /** The ley points compiled per cell, and as authored (3M.5): the canvas draws their glow. */
  readonly ley = input<LeyField>(EMPTY_LEY_FIELD);
  readonly leyPoints = input<readonly LeyPointSpec[]>([]);
  /** Height of each cell by row (3M PR 6); null for a flat map. The canvas shades levels and draws cliffs and slopes. */
  readonly heights = input<readonly (readonly number[])[] | null>(null);
  /** The Heights overlay is showing each cell's level (view state, 3M PR 6). */
  readonly showHeights = signal(false);
  /** The map has heights (3M PR 6): the toolbar offers the Heights overlay. */
  readonly hasHeights = computed(() => !!this.heights()?.some(row => row.some(h => h !== 0)));
  /**
   * The cells the viewer sees with fog of war on (3C, `cellKey`s); the canvas fogs the rest. Null: no fog (off, or the
   * GM's full view).
   */
  readonly lit = input<ReadonlySet<string> | null>(null);
  /** Fog of war is on (3C): the legend lists fogged cells. */
  readonly fogOfWar = input(false);
  /** Offer the GM's 👁 Party vision toggle (3C, SPRINT_3C V14): a fogged encounter seen by the GM. */
  readonly partyVisionAvailable = input(false);
  /** The GM is looking through the party's eyes (the toggle's state). */
  readonly partyVision = model(false);
  /** Where the user's combatants stand: framed at the start when the whole map doesn't fit. */
  readonly partyCells = input<Position[]>([]);
  /** Where the character being planned for stands: C and ◎ centre on it. */
  readonly selectedCell = input<Position | null>(null);

  @ViewChild('viewport', { static: true }) private viewportRef!: ElementRef<HTMLDivElement>;
  @ViewChild('canvas', { static: true }) private canvasRef!: ElementRef<HTMLCanvasElement>;

  private readonly playback = inject(ResolutionPlaybackService);
  /** UX variants to draw (the Scene Lab's compare panes provide their own). */
  private readonly variants = inject(UxVariantsService);
  /** Linked cameras (the Scene Lab's compare panes); absent in the app. */
  private readonly link = inject(CameraLinkService, { optional: true });
  private readonly linkId = this.link?.register() ?? -1;
  private readonly zone = inject(NgZone);
  private readonly destroyRef = inject(DestroyRef);

  readonly camera = signal<Camera>({ x: 0, y: 0, zoom: 1 });
  readonly viewSize = signal<Size>({ width: 0, height: 0 });
  /** Playback follow is on (the 🎥 toggle). */
  readonly follow = signal(loadFollow());
  readonly dragging = signal(false);

  readonly board = computed(() => boardSize(this.gridWidth(), this.gridHeight()));
  readonly transform = computed(() => {
    const { x, y, zoom } = this.camera();
    return `translate(${x}px, ${y}px) scale(${zoom})`;
  });
  /** The board is wider / taller than the viewport at this zoom: the edge buttons for that axis show. */
  readonly overflowsX = computed(() => this.board().width * this.camera().zoom > this.viewSize().width + 1);
  readonly overflowsY = computed(() => this.board().height * this.camera().zoom > this.viewSize().height + 1);
  readonly zoomPercent = computed(() => Math.round(this.camera().zoom * 100));
  /** The terrain types this map uses (3M PR 5), for the legend: swatch, name and what it costs. */
  readonly legend = computed(() => {
    const terrain = terrainLegend(this.terrain(), this.terrainTypes());
    return this.fogOfWar() ? [...terrain, FOG_LEGEND_ENTRY] : terrain;
  });
  /** The terrain legend is showing (view state). */
  readonly legendOpen = signal(false);

  /** Keep re-applying the start framing (on resizes, map changes) until the camera is moved. */
  private readonly autoFrame = signal(true);
  private readonly frameRequest = signal(0);
  private readonly hasParty = computed(() => this.partyCells().length > 0);
  /** The user moved the camera during this playback: follow waits for the next round. */
  private followPaused = false;
  private wasPlaying = false;
  /** The zoom as the round's playback started: framing a tick's movement may zoom back in up to it, never past. */
  private roundZoom = 1;
  private press: Press | null = null;
  private suppressClick = false;
  private animation: number | null = null;
  private drawScheduled = false;
  private palette: MapPalette = DEFAULT_PALETTE;

  constructor() {
    // Start-of-encounter framing, re-applied while nobody has moved the camera.
    effect(() => {
      this.frameRequest();
      const view = this.viewSize();
      const board = this.board();
      this.hasParty();
      if (!this.autoFrame() || view.width <= 0 || view.height <= 0) return;
      untracked(() => this.setCamera(startCamera(board, view, this.partyCells())));
    });

    // Redraw the canvas when the camera, the viewport or the map changes (at most once per frame).
    effect(() => {
      this.camera();
      this.viewSize();
      this.board();
      this.terrain();
      this.ley();
      this.heights();
      this.showHeights();
      this.lit();
      this.variants.variant('elevation');
      untracked(() => this.scheduleDraw());
    });

    // Linked cameras: another viewport's user move moves this one too (and counts as the user moving it).
    effect(() => {
      const shared = this.link?.latest();
      if (!shared || shared.source === this.linkId) return;
      untracked(() => {
        this.userMoved();
        this.setCamera(shared.camera);
      });
    });

    // Playback follow (M4): before a tick's movement, fit every walk (zooming out if needed, over the beat's camera
    // time); otherwise keep the cells the beat involves in view by panning.
    effect(() => {
      const playing = this.playback.playing();
      const frame = this.playback.frameCells();
      const cells = this.playback.focusCells();
      const follow = this.follow();
      // Not before the viewport is measured: a target worked out for a 0×0 view frames the wrong cells.
      const measured = this.viewSize().width > 0 && this.viewSize().height > 0;
      untracked(() => {
        if (playing && !this.wasPlaying) { // a new round: follow again
          this.followPaused = false;
          this.roundZoom = this.camera().zoom;
        }
        this.wasPlaying = playing;
        if (!playing || !follow || this.followPaused || !measured) return;
        const framing = frame.length > 0;
        const target = framing
          ? frameTarget(this.camera(), frame, this.board(), this.viewSize(), this.roundZoom)
          : frameTarget(this.camera(), cells, this.board(), this.viewSize());
        if (target) {
          this.autoFrame.set(false);
          this.animateTo(target, framing ? this.playback.timing.cameraMs / this.playback.speed() : EASE_MS);
        }
      });
    });

    inject(Actions).pipe(ofActionDispatched(EncounterStarted), takeUntilDestroyed()).subscribe(() => {
      this.followPaused = false;
      this.autoFrame.set(true);
      this.frameRequest.update(n => n + 1);
    });

    inject(MapCameraService).centerRequests$.pipe(takeUntilDestroyed()).subscribe(({ cell, onlyIfOffscreen }) => {
      if (onlyIfOffscreen && isCellInView(this.camera(), cell, this.viewSize())) return;
      this.userMoved();
      this.animateTo(this.centeredOn(cell));
    });
  }

  ngAfterViewInit(): void {
    const viewport = this.viewportRef.nativeElement;
    this.palette = readPalette(getComputedStyle(viewport));
    this.measure();

    // A press that turned into a drag doesn't also click the cell it ended on (capture runs before the cell's handler).
    const onClick = (e: MouseEvent) => {
      if (!this.suppressClick) return;
      this.suppressClick = false;
      e.stopPropagation();
      e.preventDefault();
    };
    viewport.addEventListener('click', onClick, true);

    const observer = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(() => this.zone.run(() => this.measure()));
    observer?.observe(viewport);
    this.destroyRef.onDestroy(() => {
      viewport.removeEventListener('click', onClick, true);
      observer?.disconnect();
      if (this.animation !== null) cancelAnimationFrame(this.animation);
    });
  }

  // ----- Controls -----

  /** Zooms by a factor around the viewport's centre (the + / − buttons and keys). */
  zoomBy(factor: number): void {
    const view = this.viewSize();
    this.userMoved();
    this.userCamera(zoomAround(this.camera(), this.camera().zoom * factor, view.width / 2, view.height / 2));
  }

  /** The whole map in view. */
  fit(): void {
    this.userMoved();
    this.userCamera(fitCamera(this.board(), this.viewSize()));
  }

  /** Centres on the character being planned for (button and the C key). */
  centerOnSelected(): void {
    const cell = this.selectedCell();
    if (!cell) return;
    this.userMoved();
    const target = this.centeredOn(cell);
    this.link?.publish(this.linkId, target);
    this.animateTo(target);
  }

  /** Pans by a share of the viewport: (1, 0) shows more of the left side (the edge buttons). */
  panBy(dx: number, dy: number): void {
    const view = this.viewSize();
    this.panPixels(dx * view.width * 0.4, dy * view.height * 0.4);
  }

  toggleFollow(): void {
    const next = !this.follow();
    this.follow.set(next);
    if (next) this.followPaused = false;
    try { localStorage.setItem(FOLLOW_STORAGE_KEY, next ? '1' : '0'); } catch { /* storage unavailable */ }
  }

  // ----- Pointer, wheel and keys -----

  onPointerDown(e: PointerEvent): void {
    if (e.button !== 0 && e.button !== 1) return;
    if ((e.target as HTMLElement | null)?.closest?.('.camera-ui')) return;
    this.suppressClick = false;
    this.press = { pointerId: e.pointerId, startX: e.clientX, startY: e.clientY, camera: this.camera() };
    if (e.button === 1) {
      // Middle-drag pans straight away (and doesn't start the browser's autoscroll).
      e.preventDefault();
      this.startDrag(e.pointerId);
    }
  }

  @HostListener('window:pointermove', ['$event'])
  onPointerMove(e: PointerEvent): void {
    const press = this.press;
    if (!press || e.pointerId !== press.pointerId) return;
    const dx = e.clientX - press.startX;
    const dy = e.clientY - press.startY;
    if (!this.dragging()) {
      if (Math.hypot(dx, dy) < DRAG_THRESHOLD_PX) return;
      this.startDrag(e.pointerId);
    }
    this.userCamera({ ...press.camera, x: press.camera.x + dx, y: press.camera.y + dy });
  }

  @HostListener('window:pointerup', ['$event'])
  @HostListener('window:pointercancel', ['$event'])
  onPointerUp(e: PointerEvent): void {
    if (!this.press || e.pointerId !== this.press.pointerId) return;
    this.press = null;
    if (!this.dragging()) return;
    this.dragging.set(false);
    // The click that follows this pointerup lands on the viewport, not a cell; swallow it, and forget it if none comes.
    this.suppressClick = true;
    setTimeout(() => this.suppressClick = false);
  }

  onWheel(e: WheelEvent): void {
    e.preventDefault();
    const rect = this.viewportRef.nativeElement.getBoundingClientRect();
    const factor = Math.exp(-e.deltaY * (e.deltaMode === 1 ? 0.05 : 0.0015));
    this.userMoved();
    this.userCamera(zoomAround(this.camera(), this.camera().zoom * factor, e.clientX - rect.left, e.clientY - rect.top));
  }

  @HostListener('document:keydown', ['$event'])
  onKeyDown(e: KeyboardEvent): void {
    if (e.ctrlKey || e.metaKey || e.altKey || isTyping(e.target)) return;
    switch (e.key) {
      case 'ArrowLeft': case 'a': case 'A': this.panPixels(KEY_PAN_PX, 0); break;
      case 'ArrowRight': case 'd': case 'D': this.panPixels(-KEY_PAN_PX, 0); break;
      case 'ArrowUp': case 'w': case 'W': this.panPixels(0, KEY_PAN_PX); break;
      case 'ArrowDown': case 's': case 'S': this.panPixels(0, -KEY_PAN_PX); break;
      case '+': case '=': this.zoomBy(ZOOM_STEP); break;
      case '-': case '_': this.zoomBy(1 / ZOOM_STEP); break;
      case 'c': case 'C': this.centerOnSelected(); break;
      default: return;
    }
    e.preventDefault();
  }

  // ----- Internals -----

  private startDrag(pointerId: number): void {
    this.dragging.set(true);
    this.userMoved();
    try { this.viewportRef.nativeElement.setPointerCapture(pointerId); } catch { /* not an active pointer (tests) */ }
  }

  private panPixels(dx: number, dy: number): void {
    const cam = this.camera();
    this.userMoved();
    this.userCamera({ ...cam, x: cam.x + dx, y: cam.y + dy });
  }

  /** The user moved the camera: no more start framing, and follow waits for the next round. */
  private userMoved(): void {
    this.autoFrame.set(false);
    if (this.playback.playing()) this.followPaused = true;
    this.stopAnimation();
  }

  private centeredOn(cell: Position): Camera {
    return clampPan(centerOnPoint(this.camera(), cellCenter(cell), this.viewSize()), this.board(), this.viewSize());
  }

  /** A camera move the user made: shared with linked viewports. */
  private userCamera(cam: Camera): void {
    this.setCamera(cam);
    this.link?.publish(this.linkId, this.camera());
  }

  private setCamera(cam: Camera): void {
    this.camera.set(clampPan(cam, this.board(), this.viewSize()));
  }

  /** Eases the camera to `target` over `durationMs` (EASE_MS by default). */
  private animateTo(target: Camera, durationMs = EASE_MS): void {
    this.stopAnimation();
    const from = this.camera();
    let start: number | null = null; // the first frame's timestamp: frames share one clock
    const step = (now: number) => {
      start ??= now;
      const t = durationMs > 0 ? (now - start) / durationMs : 1;
      this.camera.set(t >= 1 ? target : lerpCamera(from, target, t));
      this.animation = t >= 1 ? null : requestAnimationFrame(step);
    };
    this.animation = requestAnimationFrame(step);
  }

  private stopAnimation(): void {
    if (this.animation !== null) cancelAnimationFrame(this.animation);
    this.animation = null;
  }

  private measure(): void {
    const el = this.viewportRef.nativeElement;
    const width = el.clientWidth;
    const height = el.clientHeight;
    const current = this.viewSize();
    if (current.width !== width || current.height !== height) this.viewSize.set({ width, height });
  }

  private scheduleDraw(): void {
    if (this.drawScheduled) return;
    this.drawScheduled = true;
    requestAnimationFrame(() => {
      this.drawScheduled = false;
      this.draw();
    });
  }

  private draw(): void {
    const canvas = this.canvasRef?.nativeElement;
    const view = this.viewSize();
    if (!canvas || view.width <= 0 || view.height <= 0) return;
    const ratio = window.devicePixelRatio || 1;
    const width = Math.round(view.width * ratio);
    const height = Math.round(view.height * ratio);
    if (canvas.width !== width) canvas.width = width;
    if (canvas.height !== height) canvas.height = height;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;
    drawMap(ctx, {
      width: this.gridWidth(), height: this.gridHeight(), terrain: this.terrain(), ley: this.ley(), leyPoints: this.leyPoints(),
      heights: this.heights(), showHeights: this.showHeights(), lit: this.lit(), elevationStyle: this.variants.variant('elevation'),
    }, this.camera(), view, this.palette, ratio);
  }
}

function loadFollow(): boolean {
  try { return localStorage.getItem(FOLLOW_STORAGE_KEY) !== '0'; } catch { return true; }
}

/** Keys go to a text field or select being typed in, not the camera. */
function isTyping(target: EventTarget | null): boolean {
  const el = target as HTMLElement | null;
  if (!el || !el.tagName) return false;
  return el.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(el.tagName);
}
