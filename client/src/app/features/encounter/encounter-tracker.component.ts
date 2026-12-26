import { barPercent, staminaTitle } from '../../rules/stamina';
import { CommonModule } from '@angular/common';
import { Component } from '@angular/core';
import { Store } from '@ngxs/store';
import { Observable } from 'rxjs';
import { EncounterState } from '../../state/encounter/encounter.state';
import { Combatant, isControlledBy } from '../../state/encounter/encounter.model';
import { SelectMyCombatant } from '../../state/encounter/encounter.actions';
import { MapState } from '../../state/map/map.state';
import { MapCameraService } from '../../core/services/map-camera.service';
import { AuthService } from '../../core/services/auth.service';
import { ResolutionPlaybackService } from '../../core/services/resolution-playback.service';
import { ActiveConditionDto } from '../../contracts/hub-contracts.generated';
import { ConditionChipsComponent } from './condition-chips/condition-chips.component';
import { traitsTooltip } from './condition-chips/condition-format';

/** One of a combatant's bars in the tracker: current / max as numbers, and how full the bar is. */
interface Vital {
  id: 'hp' | 'stamina';
  label: string;
  current: number;
  max: number;
  percent: number;
  title: string;
}

@Component({
  selector: 'app-encounter-tracker',
  standalone: true,
  imports: [CommonModule, ConditionChipsComponent],
  templateUrl: './encounter-tracker.component.html',
  styleUrl: './encounter-tracker.component.css',
})
export class EncounterTrackerComponent {
  /** Abilities on cooldown (3B.3), by name, for the chips under the combatant's name. */
  cooldownsOf(c: Combatant): { name: string; left: number }[] {
    return Object.entries(c.cooldowns ?? {})
      .filter(([, left]) => left > 0)
      .map(([id, left]) => ({ name: c.abilities.find(a => a.id === id)?.name ?? id, left }));
  }

  combatants$: Observable<Combatant[]>;
  isPlanning$: Observable<boolean>;
  isResolving$: Observable<boolean>;
  roundNumber$: Observable<number>;
  lockedIn$: Observable<string[]>;

  private _lockedInNames: string[] = [];
  private _selectedId: string | null = null;

  constructor(
    private store: Store, private auth: AuthService, private playback: ResolutionPlaybackService, private camera: MapCameraService,
  ) {
    this.combatants$ = store.select(EncounterState.combatants);
    this.isPlanning$ = store.select(EncounterState.isPlanning);
    this.isResolving$ = store.select(EncounterState.isResolving);
    this.roundNumber$ = store.select(EncounterState.roundNumber);
    this.lockedIn$ = store.select(EncounterState.lockedInCombatantNames);
    this.lockedIn$.subscribe(names => this._lockedInNames = names);
    store.select(EncounterState.selectedCombatantId).subscribe(id => this._selectedId = id);
  }

  /** HP as far as the round's playback has revealed it (the store already holds the final HP). */
  hpOf(combatant: Combatant): number {
    return this.playback.hpOf(combatant);
  }

  /** Stamina as far as playback has shown it (stamina rules); null without them. */
  staminaOf(c: Combatant): number | null {
    return this.playback.staminaOf(c);
  }

  /** The bars of a row: HP until it's dead, and stamina while it stands (stamina rules). Mana would be one more entry. */
  vitalsOf(c: Combatant): Vital[] {
    const vital = (id: Vital['id'], label: string, current: number, max: number, title: string): Vital =>
      ({ id, label, current, max, percent: barPercent(current, max), title });
    const vitals: Vital[] = [];
    const hp = this.hpOf(c);
    if (this.statusOf(c).status !== 'dead') vitals.push(vital('hp', 'HP', hp, c.maxHp, `HP ${hp}/${c.maxHp}`));
    const stamina = this.staminaOf(c);
    if (stamina !== null && !this.isShownDefeated(c))
      vitals.push(vital('stamina', 'ST', stamina, c.stamina!.max, staminaTitle(c.stamina!, stamina)));
    return vitals;
  }

  /** Keeps a bar's element between checks, so its width can animate. */
  trackVital(_: number, v: Vital): string {
    return v.id;
  }

  /** Conditions as far as the round's playback has revealed them (3B.4). */
  conditionsOf(combatant: Combatant): ActiveConditionDto[] {
    return this.playback.conditionsOf(combatant);
  }

  isShownDefeated(combatant: Combatant): boolean {
    return this.playback.isDefeated(combatant);
  }

  /** Standing, downed (with rounds left), stable or dead, as revealed by playback (3B.5). */
  statusOf(combatant: Combatant) {
    return this.playback.statusOf(combatant);
  }

  /** The profile name's tooltip: the round's budgets, then its class traits (H2.1, SPRINT_H2_1 T4), one per line. */
  profileTitle(c: Combatant): string {
    const traits = traitsTooltip(c.traits);
    return `Moves ${c.movementRange} · ${c.maxAp} AP${traits ? `\n${traits}` : ''}`;
  }

  isMine(combatant: Combatant): boolean {
    return isControlledBy(combatant, this.auth.getUserId());
  }

  isSelected(combatant: Combatant): boolean {
    return this._selectedId === combatant.id;
  }

  /**
   * In a Quick Battle, clicking one of your characters' rows picks who you're planning for. Any row also centres the
   * map on that combatant if its token is off screen (SPRINT_3M M3).
   */
  select(combatant: Combatant): void {
    if (this.isMine(combatant) && !combatant.isDefeated)
      this.store.dispatch(new SelectMyCombatant(combatant.id));
    const cell = this.store.selectSnapshot(MapState.positions)?.[combatant.id];
    if (cell) this.camera.centerOn(cell, true);
  }

  isLockedIn(combatant: Combatant): boolean {
    return this._lockedInNames.includes(combatant.characterName);
  }
}
