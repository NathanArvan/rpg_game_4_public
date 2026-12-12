import { Injectable, signal } from '@angular/core';
import { Camera } from '../../features/encounter/map-viewport/camera';

/**
 * Links the cameras of several map viewports (the Scene Lab's compare panes): when you pan or zoom one, the others move
 * the same way. Not app-wide: the lab provides one, and a viewport without one ignores linking. Only moves the user makes
 * are shared (not start framing or playback follow, which every pane does the same anyway).
 */
@Injectable()
export class CameraLinkService {
  readonly enabled = signal(true);
  /** The last camera a viewport shared, and which one. */
  readonly latest = signal<{ source: number; camera: Camera } | null>(null);
  private nextId = 0;

  /** An id for a viewport, to tell its own moves from the others'. */
  register(): number {
    return this.nextId++;
  }

  publish(source: number, camera: Camera): void {
    if (this.enabled()) this.latest.set({ source, camera });
  }
}
