import { CommonModule } from '@angular/common';
import { Component, Input } from '@angular/core';
import { Store } from '@ngxs/store';
import { Observable } from 'rxjs';
import { EncounterOutcome } from '../../../state/encounter/encounter.model';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { QuickBattleService } from '../../../core/services/quick-battle.service';
import { SessionState } from '../../../state/session/session.state';
import { ForgetSession } from '../../../state/session/session.actions';
import { BattleSummaryComponent } from '../../battles/battle-summary/battle-summary.component';
import { CharacterResultDto } from '../../../contracts/hub-contracts.generated';

/** Overlay shown over the battlefield once the server broadcasts EncounterEnded. */
@Component({
  selector: 'app-encounter-result',
  standalone: true,
  imports: [CommonModule, BattleSummaryComponent],
  templateUrl: './encounter-result.component.html',
  styleUrl: './encounter-result.component.scss',
})
export class EncounterResultComponent {
  @Input() isGm = false;

  encounterId$: Observable<string | null>;
  outcome$: Observable<EncounterOutcome | null>;
  quickBattlePresetId$: Observable<string | null>;

  constructor(private store: Store, private quickBattle: QuickBattleService) {
    this.encounterId$ = store.select(EncounterState.encounterId);
    this.outcome$ = store.select(EncounterState.outcome);
    this.quickBattlePresetId$ = store.select(SessionState.quickBattlePresetId);
  }

  /** GM sees the result from above; players see it from the party's side. */
  headline(outcome: EncounterOutcome): string {
    if (outcome.winningSide === 'abandoned') return 'Battle abandoned'; // the GM ended it (SPRINT_H2_1 P5)
    if (outcome.winningSide === 'draw') return 'Draw';
    if (outcome.winningSide === 'retreat') return 'Retreat'; // SPRINT_H2_2 E7
    if (this.isGm) return outcome.winningSide === 'party' ? 'Party wins' : 'Enemies win';
    return outcome.winningSide === 'party' ? 'Victory' : 'Defeat';
  }

  tone(outcome: EncounterOutcome): 'win' | 'loss' | 'draw' {
    if (['draw', 'abandoned', 'retreat'].includes(outcome.winningSide) || this.isGm) return 'draw';
    return outcome.winningSide === 'party' ? 'win' : 'loss';
  }

  /** What the line under the headline says. */
  detail(outcome: EncounterOutcome): string {
    if (outcome.winningSide === 'retreat') return `The party got away in round ${outcome.finalRoundNumber}`;
    return outcome.winningSide === 'abandoned'
      ? `The GM ended it in round ${outcome.finalRoundNumber}. It doesn't count: nothing carries over.`
      : `Encounter over after round ${outcome.finalRoundNumber}`;
  }

  /**
   * "Mira 12 / 14 HP", "Bram 1 / 21 HP — injured (−2 max HP)" (SPRINT_H2_1 R3), "Bram 1 / 19 HP — left behind (−4 max HP)"
   * (SPRINT_H2_2 E7).
   */
  resultLine(r: CharacterResultDto): string {
    const hp = `${r.name} ${r.hpAfter} / ${r.maxHp} HP`;
    if (r.injuriesGained === 0) return r.leftBehind ? `${hp} — left behind` : hp;
    return `${hp} — ${r.leftBehind ? 'left behind' : 'injured'} (−${r.maxHpLost} max HP)`;
  }

  returnToLobby(): void {
    this.store.dispatch(new ForgetSession());
    this.quickBattle.leave();
  }

  playAgain(presetId: string): void {
    this.quickBattle.start(presetId);
  }
}
