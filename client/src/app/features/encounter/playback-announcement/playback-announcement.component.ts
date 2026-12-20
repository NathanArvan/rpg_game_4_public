import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ResolutionPlaybackService } from '../../../core/services/resolution-playback.service';

/**
 * The strip above the map that announces each exchange during playback before it lands: who does what to whom, the
 * roll with every modifier, and the outcome (and, after a tick's exchanges, who fell). Its line goes into the combat log
 * after it. It always takes the same room, so it never covers a token and the map never jumps when a round plays.
 * Words come from `announcement.ts`.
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
  readonly card = this.playback.announcement;
  readonly playing = this.playback.playing;
}
