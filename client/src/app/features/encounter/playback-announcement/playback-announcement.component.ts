import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ResolutionPlaybackService } from '../../../core/services/resolution-playback.service';

/**
 * The strip above the map that announces each exchange during playback before it lands: who does what to whom, the
 * roll with every modifier, and the outcome (and, after a tick's exchanges, who fell). Its line goes into the combat log
 * after it. It never covers a token. It's there only while a round plays (planning keeps the whole height for the map,
 * which matters on short screens), and keeps its height between cards. Words come from `announcement.ts`.
 */
@Component({
  selector: 'app-playback-announcement',
  standalone: true,
  templateUrl: './playback-announcement.component.html',
  styleUrl: './playback-announcement.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class.shown]': 'playing()' },
})
export class PlaybackAnnouncementComponent {
  private readonly playback = inject(ResolutionPlaybackService);
  readonly card = this.playback.announcement;
  readonly playing = this.playback.playing;
}
