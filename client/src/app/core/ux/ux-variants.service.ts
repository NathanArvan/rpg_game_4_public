import { Injectable, signal } from '@angular/core';
import { UX_AREAS, defaultVariants, uxArea } from './ux-areas';

/**
 * Which variant of each UX area to draw (`ux-areas.ts`). App-wide it's always the defaults; the Scene Lab sets other
 * variants, and its compare panes each provide their own instance (`providers: [UxVariantsService]`), so components
 * inside a pane draw that pane's variant.
 */
@Injectable({ providedIn: 'root' })
export class UxVariantsService {
  private readonly chosen = signal<Record<string, string>>(defaultVariants());

  /** The variant to draw for an area (reactive: read it inside a computed or effect). */
  variant(areaId: string): string {
    return this.chosen()[areaId] ?? uxArea(areaId)?.defaultVariant ?? '';
  }

  /** Every area's variant. */
  all(): Record<string, string> {
    return this.chosen();
  }

  /** Picks a variant for an area; unknown areas or variants are ignored. */
  set(areaId: string, variantId: string): void {
    const area = uxArea(areaId);
    if (!area?.variants.some(v => v.id === variantId)) return;
    this.chosen.update(c => ({ ...c, [areaId]: variantId }));
  }

  /** The defaults, with `chosen` on top. */
  setAll(chosen: Record<string, string>): void {
    this.chosen.set(defaultVariants());
    for (const [area, variant] of Object.entries(chosen)) this.set(area, variant);
  }

  reset(): void {
    this.chosen.set(defaultVariants());
  }

  /** True when every area is drawn in its default. */
  isDefault(): boolean {
    const chosen = this.chosen();
    return UX_AREAS.every(a => chosen[a.id] === a.defaultVariant);
  }
}
