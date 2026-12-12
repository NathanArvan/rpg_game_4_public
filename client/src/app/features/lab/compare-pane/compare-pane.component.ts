import { Component, computed, effect, inject, input } from '@angular/core';
import { UxVariantsService } from '../../../core/ux/ux-variants.service';
import { UxArea } from '../../../core/ux/ux-areas';
import { GridComponent } from '../../encounter/grid/grid.component';
import { FeedComponent } from '../../encounter/feed/feed.component';

/**
 * One pane of the Scene Lab's compare mode: the area's surface (the map, or the log) drawn in one variant. It provides
 * its own `UxVariantsService`, so the components inside it draw this pane's variant while sharing the store (and the
 * playback) with every other pane.
 */
@Component({
  selector: 'app-compare-pane',
  standalone: true,
  imports: [GridComponent, FeedComponent],
  providers: [UxVariantsService],
  templateUrl: './compare-pane.component.html',
  styleUrl: './compare-pane.component.scss',
})
export class ComparePaneComponent {
  private readonly variants = inject(UxVariantsService, { self: true });

  readonly area = input.required<UxArea>();
  readonly variantId = input.required<string>();
  /** "A", "B", …: what you answer with when you pick one. */
  readonly letter = input.required<string>();
  /** The lab's other variant choices, kept in this pane. */
  readonly base = input<Record<string, string>>({});
  readonly isGm = input(false);
  readonly myUserId = input('');

  readonly variant = computed(() => this.area().variants.find(v => v.id === this.variantId()));
  readonly isDefault = computed(() => this.area().defaultVariant === this.variantId());

  constructor() {
    effect(() => this.variants.setAll({ ...this.base(), [this.area().id]: this.variantId() }));
  }
}
