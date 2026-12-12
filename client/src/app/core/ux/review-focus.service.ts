import { Injectable, computed, inject, signal } from '@angular/core';
import { Store } from '@ngxs/store';
import { ResolutionPlaybackService } from '../services/resolution-playback.service';
import { EncounterState } from '../../state/encounter/encounter.state';

/**
 * Focus on one actor (Scene Lab, `?focus=<combatantId>`): everyone else's token and every log line that doesn't name the
 * focused combatant are dimmed, so you can follow one combatant through a busy round. While a beat involves the focused
 * combatant, the others in that beat (its target, its attacker, …) stay lit too. Off (null) everywhere but the lab.
 */
@Injectable({ providedIn: 'root' })
export class ReviewFocusService {
  private readonly playback = inject(ResolutionPlaybackService);
  private readonly combatants = inject(Store).selectSignal(EncounterState.combatants);

  readonly focusId = signal<string | null>(null);

  readonly focusName = computed(() => {
    const id = this.focusId();
    return id ? this.combatants().find(c => c.id === id)?.characterName ?? null : null;
  });

  /** Who stays lit, or null when nobody is focused. */
  readonly lit = computed<ReadonlySet<string> | null>(() => {
    const id = this.focusId();
    if (!id) return null;
    const lit = new Set([id]);
    if (this.playback.playing()) {
      const beat = this.playback.beats()[this.playback.beatIndex()];
      if (beat?.focus?.includes(id)) for (const other of beat.focus) lit.add(other);
    }
    return lit;
  });

  /** A token to dim. */
  isDimmed(combatantId: string): boolean {
    const lit = this.lit();
    return lit !== null && !lit.has(combatantId);
  }

  /** A log line to dim: an event line that doesn't name the focused combatant (headings always stay). */
  dimsLine(text: string, kind: string): boolean {
    const name = this.focusName();
    return name !== null && kind === 'event' && !text.includes(name);
  }
}
