import { CommonModule } from '@angular/common';
import { Component, Input } from '@angular/core';
import { Store } from '@ngxs/store';
import { Observable } from 'rxjs';
import { EncounterOutcome } from '../../../state/encounter/encounter.model';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { QuickBattleService } from '../../../core/services/quick-battle.service';
import { SessionState } from '../../../state/session/session.state';

/** Overlay shown over the battlefield once the server broadcasts EncounterEnded. */
@Component({
  selector: 'app-encounter-result',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './encounter-result.component.html',
  styleUrl: './encounter-result.component.scss',
})
export class EncounterResultComponent {
  @Input() isGm = false;

  outcome$: Observable<EncounterOutcome | null>;
  quickBattlePresetId$: Observable<string | null>;

  constructor(private store: Store, private quickBattle: QuickBattleService) {
    this.outcome$ = store.select(EncounterState.outcome);
    this.quickBattlePresetId$ = store.select(SessionState.quickBattlePresetId);
  }

  /** GM sees the result from above; players see it from the party's side. */
  headline(outcome: EncounterOutcome): string {
    if (outcome.winningSide === 'abandoned') return 'Battle abandoned'; // the GM ended it (SPRINT_H2_1 P5)
    if (outcome.winningSide === 'draw') return 'Draw';
    if (this.isGm) return outcome.winningSide === 'party' ? 'Party wins' : 'Enemies win';
    return outcome.winningSide === 'party' ? 'Victory' : 'Defeat';
  }

  tone(outcome: EncounterOutcome): 'win' | 'loss' | 'draw' {
    if (outcome.winningSide === 'draw' || outcome.winningSide === 'abandoned' || this.isGm) return 'draw';
    return outcome.winningSide === 'party' ? 'win' : 'loss';
  }

  /** What the line under the headline says. */
  detail(outcome: EncounterOutcome): string {
    return outcome.winningSide === 'abandoned'
      ? `The GM ended it in round ${outcome.finalRoundNumber}. It doesn't count: nothing carries over.`
      : `Encounter over after round ${outcome.finalRoundNumber}`;
  }

  returnToLobby(): void {
    this.quickBattle.leave();
  }

  playAgain(presetId: string): void {
    this.quickBattle.start(presetId);
  }
}
