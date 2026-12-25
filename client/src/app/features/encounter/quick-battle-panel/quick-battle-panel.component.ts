import { CommonModule } from '@angular/common';
import { Component, Input, inject, isDevMode, signal } from '@angular/core';
import { Store } from '@ngxs/store';
import { Observable } from 'rxjs';
import { GameHubService } from '../../../core/services/game-hub.service';
import { QuickBattleService } from '../../../core/services/quick-battle.service';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { SessionState } from '../../../state/session/session.state';
import { MapState } from '../../../state/map/map.state';
import { RoundCaptureService } from '../../../core/ux/round-capture.service';
import { copyOrDownload } from '../../../core/ux/clipboard';

/** Debug controls shown during a Quick Battle (the user is the GM behind the scenes). */
@Component({
  selector: 'app-quick-battle-panel',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './quick-battle-panel.component.html',
  styleUrl: './quick-battle-panel.component.scss'
})
export class QuickBattlePanelComponent {
  @Input() joinCode = '';

  presetId$: Observable<string | null>;
  isPlanning$: Observable<boolean>;
  /** The battle is fogged (3C). */
  fogOfWar$: Observable<boolean>;
  /** The battle uses the stamina rules (SPRINT_STAMINA_PROTOTYPE). */
  staminaRules$: Observable<unknown>;

  /** 📋 Copy round (dev builds only): the last round as a Scene Lab scene (docs/design/SCENE_LAB.md). */
  readonly devMode = isDevMode();
  readonly capture = inject(RoundCaptureService);
  readonly copyStatus = signal<string | null>(null);

  constructor(private store: Store, private hub: GameHubService, private quickBattle: QuickBattleService) {
    this.presetId$ = store.select(SessionState.quickBattlePresetId);
    this.isPlanning$ = store.select(EncounterState.isPlanning);
    this.fogOfWar$ = store.select(MapState.fogOfWar);
    this.staminaRules$ = store.select(EncounterState.staminaRules);
  }

  forceResolve(): void {
    this.hub.forceResolve(this.joinCode);
  }

  async restart(): Promise<void> {
    const presetId = this.store.selectSnapshot(SessionState.quickBattlePresetId);
    if (presetId) await this.quickBattle.start(presetId);
  }

  async copyRound(): Promise<void> {
    const scene = this.capture.lastRound();
    if (!scene) return;
    const how = await copyOrDownload(JSON.stringify(scene, null, 2), `${scene.id}.json`);
    this.copyStatus.set(how === 'copied'
      ? `Copied round ${scene.roundNumber}: paste it into the Scene Lab (/lab, ＋ Captured round).`
      : `Saved round ${scene.roundNumber} as ${scene.id}.json: paste its contents into the Scene Lab (/lab).`);
  }

  leave(): void {
    this.quickBattle.leave();
  }
}
