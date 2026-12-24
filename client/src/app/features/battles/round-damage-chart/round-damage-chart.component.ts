import { Component, computed, input, signal } from '@angular/core';
import { RoundDamage, niceScale } from '../battle-format';

const PLOT = { left: 34, top: 10, height: 150, bar: 18, gap: 2, minBand: 48, maxBand: 88, width: 640 };

/**
 * Damage dealt by each side, round by round, with who fell (H2.2b, SPRINT_H2_2B V3): shows when the battle turned.
 * The colours are the combat log's (party blue, enemies red), checked for colour blindness.
 */
@Component({
  selector: 'app-round-damage-chart',
  standalone: true,
  imports: [],
  templateUrl: './round-damage-chart.component.html',
  styleUrl: './round-damage-chart.component.scss',
})
export class RoundDamageChartComponent {
  readonly rounds = input.required<RoundDamage[]>();
  readonly active = signal<number | null>(null);

  readonly plot = PLOT;
  readonly baseline = PLOT.top + PLOT.height;
  readonly height = this.baseline + 38;

  readonly band = computed(() => Math.min(PLOT.maxBand, Math.max(PLOT.minBand, PLOT.width / Math.max(1, this.rounds().length))));
  readonly width = computed(() => PLOT.left + this.band() * this.rounds().length);
  readonly scale = computed(() => niceScale(Math.max(1, ...this.rounds().flatMap(r => [r.party, r.enemy]))));
  readonly ticks = computed(() => {
    const { top, step } = this.scale();
    return Array.from({ length: top / step + 1 }, (_, i) => ({ value: i * step, y: this.y(i * step) }));
  });
  readonly groups = computed(() => this.rounds().map((r, i) => {
    const x = PLOT.left + i * this.band();
    const middle = x + this.band() / 2;
    const party = middle - PLOT.bar - PLOT.gap / 2, enemy = middle + PLOT.gap / 2;
    return {
      ...r, x, middle,
      partyBar: this.bar(party, r.party), enemyBar: this.bar(enemy, r.enemy),
      partyMark: this.fallMark(party + PLOT.bar / 2), enemyMark: this.fallMark(enemy + PLOT.bar / 2),
      summary: this.describe(r),
    };
  }));
  readonly anyoneFell = computed(() => this.rounds().some(r => r.partyFell.length + r.enemyFell.length > 0));
  readonly readout = computed(() => this.rounds().find(r => r.round === this.active()) ?? null);

  /** "Round 3: party 15 damage, enemies 16 damage. Fell: Bram, Goblin Archer." */
  private describe(r: RoundDamage): string {
    const fell = [...r.partyFell, ...r.enemyFell];
    return `Round ${r.round}: party ${r.party} damage, enemies ${r.enemy} damage.${fell.length ? ` Fell: ${fell.join(', ')}.` : ''}`;
  }

  fellIn(r: RoundDamage): string {
    return [...r.partyFell, ...r.enemyFell].join(', ');
  }

  private y(damage: number): number {
    return this.baseline - damage / this.scale().top * PLOT.height;
  }

  /** A column with a rounded top, square on the baseline; '' for no damage. */
  private bar(x: number, damage: number): string {
    if (damage === 0) return '';
    const y = this.y(damage), r = Math.min(4, this.baseline - y), right = x + PLOT.bar;
    return `M${x},${this.baseline} V${y + r} Q${x},${y} ${x + r},${y} H${right - r} Q${right},${y} ${right},${y + r} V${this.baseline} Z`;
  }

  /** A small ▼ under the baseline, below the side that lost someone. */
  private fallMark(x: number): string {
    const y = this.baseline + 5;
    return `M${x - 5},${y} h10 l-5,8 Z`;
  }
}
