import { Component, computed, input, signal } from '@angular/core';
import { niceScale } from '../battle-format';

const PLOT = { left: 24, top: 6, height: 64, band: 16, bar: 12 };

/** How often each number came up on someone's attack d20s (H2.2b, SPRINT_H2_2B V3). */
@Component({
  selector: 'app-dice-histogram',
  standalone: true,
  imports: [],
  templateUrl: './dice-histogram.component.html',
  styleUrl: './dice-histogram.component.scss',
})
export class DiceHistogramComponent {
  /** 20 counts, from 1 to 20. */
  readonly counts = input.required<number[]>();
  readonly hovered = signal<number | null>(null);

  readonly plot = PLOT;
  readonly width = PLOT.left + 20 * PLOT.band;
  readonly baseline = PLOT.top + PLOT.height;
  readonly height = this.baseline + 18;
  readonly labelled = [1, 5, 10, 15, 20];

  readonly scale = computed(() => niceScale(Math.max(1, ...this.counts())));
  readonly ticks = computed(() => {
    const { top, step } = this.scale();
    return Array.from({ length: top / step + 1 }, (_, i) => ({ value: i * step, y: this.y(i * step) }));
  });
  readonly bars = computed(() => this.counts().map((count, i) => ({ face: i + 1, count, x: this.x(i + 1), y: this.y(count) })));
  readonly rolled = computed(() => this.bars().filter(b => b.count > 0));
  readonly label = computed(() => `d20 rolls: ${this.rolled().map(b => `${b.face} came up ${b.count}×`).join(', ')}`);
  readonly readout = computed(() => {
    const face = this.hovered();
    return face === null ? '' : `${face} came up ${this.counts()[face - 1]}×`;
  });

  /** The left edge of a face's band. */
  x(face: number): number {
    return PLOT.left + (face - 1) * PLOT.band;
  }

  private y(count: number): number {
    return this.baseline - count / this.scale().top * PLOT.height;
  }
}
