import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ResolutionPlaybackService } from '../../../core/services/resolution-playback.service';
import { UxVariantsService } from '../../../core/ux/ux-variants.service';

/**
 * The card over the map during playback that announces each exchange before it lands: who does what to whom, the
 * roll with every modifier, and the outcome in big letters (and, after a tick's exchanges, who fell). Its line goes into
 * the combat log after it. Words come from `announcement.ts`; where it sits is the `announcement` UX variant.
 */
@Component({
  selector: 'app-playback-announcement',
  standalone: true,
  templateUrl: './playback-announcement.component.html',
  styleUrl: './playback-announcement.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlaybackAnnouncementComponent {
  private readonly playback = inject(ResolutionPlaybackService);
  private readonly variants = inject(UxVariantsService);

  readonly card = this.playback.announcement;
  readonly placement = computed(() => this.variants.variant('announcement'));
}
