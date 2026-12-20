import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { provideStore } from '@ngxs/store';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { MapState } from '../../../state/map/map.state';
import { FeedState } from '../../../state/feed/feed.state';
import { MapCameraService } from '../../../core/services/map-camera.service';
import { FOLLOW_STORAGE_KEY, MapViewportComponent } from './map-viewport.component';
import { MAX_ZOOM, MIN_ZOOM, boardSize, fitCamera, isCellInView } from './camera';
import { CameraLinkService } from '../../../core/ux/camera-link.service';
import { ResolutionPlaybackService } from '../../../core/services/resolution-playback.service';

describe('MapViewportComponent (SPRINT_3M M2–M4)', () => {
  let fixture: ComponentFixture<MapViewportComponent>;
  let viewport: MapViewportComponent;
  let el: HTMLElement;

  const create = (width: number, height: number, party = [{ x: 3, y: 3 }]) => {
    fixture = TestBed.createComponent(MapViewportComponent);
    viewport = fixture.componentInstance;
    const host = fixture.nativeElement as HTMLElement;
    host.style.width = '600px';
    host.style.height = '540px';   // room for the toolbar and the playback strip above the map
    fixture.componentRef.setInput('gridWidth', width);
    fixture.componentRef.setInput('gridHeight', height);
    fixture.componentRef.setInput('partyCells', party);
    fixture.detectChanges();
    fixture.detectChanges(); // the viewport's size is measured after the first view: frame with it
    el = host.querySelector('.viewport') as HTMLElement;
  };

  const pointer = (type: string, target: EventTarget, x: number, y: number, button = 0) =>
    target.dispatchEvent(new PointerEvent(type, { clientX: x, clientY: y, button, pointerId: 1, bubbles: true }));

  beforeEach(() => {
    localStorage.removeItem(FOLLOW_STORAGE_KEY);
    TestBed.configureTestingModule({
      imports: [MapViewportComponent],
      providers: [provideStore([EncounterState, MapState, FeedState])],
    });
  });

  it('fits a 20×20 map at the start, and centres on the party at zoom 1 when a big map would not fit', () => {
    create(20, 20);
    expect(viewport.viewSize().width).toBe(600);              // the map area: the host less the toolbar and the playback strip above it
    expect(viewport.viewSize().height).toBeGreaterThan(300);
    expect(viewport.camera()).toEqual(fitCamera(boardSize(20, 20), viewport.viewSize()));

    create(48, 32, [{ x: 3, y: 3 }]);
    expect(viewport.camera().zoom).toBe(1);
    expect(isCellInView(viewport.camera(), { x: 3, y: 3 }, viewport.viewSize())).toBeTrue();
    expect(isCellInView(viewport.camera(), { x: 45, y: 29 }, viewport.viewSize())).toBeFalse();
  });

  it('treats a press that moves less than 5 px as a click, and a longer one as a pan that clicks nothing', () => {
    create(48, 32);
    const board = el.querySelector('.board-transform')!;
    let clicks = 0;
    board.addEventListener('click', () => clicks++);
    const start = viewport.camera();

    pointer('pointerdown', board, 100, 100);
    pointer('pointermove', window, 103, 101);
    pointer('pointerup', window, 103, 101);
    board.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    expect(clicks).toBe(1);
    expect(viewport.camera()).toEqual(start);

    pointer('pointerdown', board, 100, 100);
    pointer('pointermove', window, 80, 70);
    pointer('pointerup', window, 80, 70);
    board.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    expect(clicks).toBe(1);                                    // swallowed: it was a drag
    expect(viewport.camera().x).toBe(start.x - 20);
    expect(viewport.camera().y).toBe(start.y - 30);
  });

  it('keeps the zoom between 0.4× and 2× from the buttons and the wheel', () => {
    create(20, 20);
    for (let i = 0; i < 10; i++) viewport.zoomBy(1.25);
    expect(viewport.camera().zoom).toBe(MAX_ZOOM);
    for (let i = 0; i < 20; i++) el.dispatchEvent(new WheelEvent('wheel', { deltaY: 500, clientX: 50, clientY: 50, cancelable: true }));
    expect(viewport.camera().zoom).toBe(MIN_ZOOM);
  });

  it('fits the whole map on Fit, within the zoom range', () => {
    create(20, 20);
    viewport.zoomBy(2);
    viewport.fit();
    const view = viewport.viewSize();
    expect(viewport.camera().zoom).toBeCloseTo(view.height / 640);
    expect(viewport.camera().x).toBeCloseTo((view.width - 640 * viewport.camera().zoom) / 2); // centred across
  });

  it('centres on the selected character with C', fakeAsync(() => {
    create(48, 32);
    fixture.componentRef.setInput('selectedCell', { x: 40, y: 25 });
    fixture.detectChanges();

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'c' }));
    tick(400);
    expect(isCellInView(viewport.camera(), { x: 40, y: 25 }, viewport.viewSize(), 0.2)).toBeTrue();
  }));

  it('pans with the arrow keys, but not while typing in a field', () => {
    create(48, 32);
    const start = viewport.camera();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight' }));
    expect(viewport.camera().x).toBe(start.x - 64);

    const input = document.createElement('input');
    document.body.appendChild(input);
    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
    expect(viewport.camera().x).toBe(start.x - 64);
    input.remove();
  });

  it('centres on a combatant the tracker asks for only when it is off screen', fakeAsync(() => {
    create(48, 32);
    const camera = TestBed.inject(MapCameraService);
    const start = viewport.camera();

    camera.centerOn({ x: 4, y: 4 }, true);                     // already in view
    tick(400);
    expect(viewport.camera()).toEqual(start);

    camera.centerOn({ x: 44, y: 28 }, true);
    tick(400);
    expect(isCellInView(viewport.camera(), { x: 44, y: 28 }, viewport.viewSize(), 0.2)).toBeTrue();
  }));

  it('remembers the follow toggle', () => {
    create(20, 20);
    expect(viewport.follow()).toBeTrue();
    viewport.toggleFollow();
    expect(viewport.follow()).toBeFalse();
    expect(localStorage.getItem(FOLLOW_STORAGE_KEY)).toBe('0');
    localStorage.removeItem(FOLLOW_STORAGE_KEY);
  });

  it('does not follow playback before the viewport is measured (a 0×0 view would frame the wrong cells)', fakeAsync(() => {
    fixture = TestBed.createComponent(MapViewportComponent);
    viewport = fixture.componentInstance;
    (fixture.nativeElement as HTMLElement).style.display = 'none'; // never measured
    fixture.componentRef.setInput('gridWidth', 48);
    fixture.componentRef.setInput('gridHeight', 32);
    const playback = TestBed.inject(ResolutionPlaybackService);
    playback.playing.set(true);
    playback.focusCells.set([{ x: 40, y: 30 }]);
    fixture.detectChanges();
    fixture.detectChanges();
    tick(1000);                                                  // the follow would ease over animation frames
    expect(viewport.camera()).toEqual({ x: 0, y: 0, zoom: 1 });
    playback.playing.set(false);
    playback.focusCells.set([]);
  }));

  describe('linked cameras (Scene Lab compare panes)', () => {
    beforeEach(() => TestBed.configureTestingModule({ providers: [CameraLinkService] }));

    it('moves every linked viewport when the user moves one, unless linking is off', () => {
      create(48, 32);
      const first = viewport;
      create(48, 32);
      const second = viewport;
      first.zoomBy(1.25);
      fixture.detectChanges();
      expect(second.camera()).toEqual(first.camera());

      TestBed.inject(CameraLinkService).enabled.set(false);
      first.zoomBy(1.25);
      fixture.detectChanges();
      expect(second.camera()).not.toEqual(first.camera());
    });
  });
});
