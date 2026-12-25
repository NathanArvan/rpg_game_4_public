import { CommonModule } from '@angular/common';
import { Component, Input } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Store } from '@ngxs/store';
import { Observable } from 'rxjs';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { ArmAbility, DisarmAbility, GmClearEnemyPlan, GmSelectEnemy, GmSetEnemyPlan } from '../../../state/encounter/encounter.actions';
import { Combatant } from '../../../state/encounter/encounter.model';
import { GameHubService } from '../../../core/services/game-hub.service';
import { PlannedActionEntry } from '../../../contracts/hub-contracts.generated';
import {
  DEFAULT_AP_COSTS, apSpent, canAfford, canAffordEntry, entry, isPrepared, queueEnded, skipsRoundReason, walkQueue,
  costsFor,
} from '../../../state/encounter/plan-queue';
import { MapState } from '../../../state/map/map.state';
import { isEdge } from '../../../rules/pathfinder';
import { AbilityBarComponent } from '../ability-bar/ability-bar.component';

@Component({
  selector: 'app-gm-enemy-planner',
  standalone: true,
  imports: [CommonModule, FormsModule, AbilityBarComponent],
  templateUrl: './gm-enemy-planner.component.html',
  styleUrl: './gm-enemy-planner.component.css',
})
export class GmEnemyPlannerComponent {
  @Input() joinCode = '';

  monsters$: Observable<Combatant[]>;
  isPlanning$: Observable<boolean>;
  gmSelectedEnemyId$: Observable<string | null>;

  private enemyPlannedActions: Record<string, PlannedActionEntry[]> = {};
  apCosts: Record<string, number> = { ...DEFAULT_AP_COSTS };
  /** The ability the GM's next grid click uses for the selected monster (3B.3). */
  armedAbilityId: string | null = null;

  lockedIn = false;

  constructor(private store: Store, private hub: GameHubService) {
    this.monsters$ = store.select(EncounterState.monsterCombatants);
    this.isPlanning$ = store.select(EncounterState.isPlanning);
    this.gmSelectedEnemyId$ = store.select(EncounterState.gmSelectedEnemyId);

    store.select(EncounterState.enemyPlannedActions).subscribe(plans => {
      this.enemyPlannedActions = plans;
    });
    store.select(EncounterState.apCosts).subscribe(costs => this.apCosts = costs);
    store.select(EncounterState.armedAbilityId).subscribe(id => this.armedAbilityId = id);
    // Reset lock-in when a new planning phase starts
    store.select(EncounterState.isPlanning).subscribe(planning => {
      if (planning) this.lockedIn = false;
    });
  }

  /** The monster's planned queue, or null if the GM hasn't planned it. */
  getPlan(combatantId: string): PlannedActionEntry[] | null {
    const queue = this.enemyPlannedActions[combatantId];
    return queue && queue.length > 0 ? queue : null;
  }

  /** The battle uses the stamina rules: no Defend, and an unplanned monster rests. */
  get staminaRules() { return this.store.selectSnapshot(EncounterState.staminaRules); }

  queueSummary(queue: PlannedActionEntry[]): string {
    return queue.map(a => this.planSummary(a)).join(' · ');
  }

  /** Why the monster skips this round (Stunned, 3B.4 PR 3): the server has locked it in with nothing. */
  skips(enemy: Combatant): string | null {
    return skipsRoundReason(enemy);
  }

  apLabel(enemy: Combatant): string {
    return `${apSpent(this.getPlan(enemy.id) ?? [], costsFor(enemy, this.apCosts), enemy.abilities)}/${enemy.maxAp} AP`;
  }

  planSummary(action: PlannedActionEntry): string {
    if (action.type === 'move' && action.targetCell)
      return `→ Move (${action.targetCell.x},${action.targetCell.y})`;
    if (action.type === 'melee_attack') return '⚔ Melee Attack';
    if (action.type === 'ranged_attack') return '🏹 Ranged Attack';
    if (action.type === 'defend') return '🛡 Defend';
    if (action.type === 'escape') return '🏃 Escape';
    if (action.type === 'ability') return `${this.isPreparedId(action.abilityId) ? '👁' : '✦'} ${this.abilityName(action.abilityId)}`;
    return action.type;
  }

  private abilityName(id: string | null): string {
    for (const m of this.store.selectSnapshot(EncounterState.combatants))
      for (const a of m.abilities) if (a.id === id) return a.name;
    return id ?? 'Ability';
  }

  private isPreparedId(id: string | null): boolean {
    return this.store.selectSnapshot(EncounterState.combatants).some(m => m.abilities.some(a => a.id === id && isPrepared(a)));
  }

  /**
   * Arms (or disarms) one of the selected monster's abilities; the next grid click picks its target. A prepared
   * reaction (3B.6) takes no target: it's queued at once and ends the monster's queue.
   */
  toggleAbility(abilityId: string): void {
    const selectedId = this.store.selectSnapshot(EncounterState.gmSelectedEnemyId);
    const enemy = this.store.selectSnapshot(EncounterState.combatants).find(c => c.id === selectedId);
    const ability = enemy?.abilities.find(a => a.id === abilityId);
    if (enemy && isPrepared(ability)) {
      if (this.armedAbilityId) this.store.dispatch(new DisarmAbility());
      const queue = this.getPlan(enemy.id) ?? [];
      const action = entry('ability', { abilityId });
      if (skipsRoundReason(enemy) || queueEnded(queue, enemy.abilities)) return;
      if (!canAffordEntry(queue, action, enemy.maxAp, costsFor(enemy, this.apCosts), enemy.abilities)) return;
      const next = [...queue, action];
      this.store.dispatch(new GmSetEnemyPlan(enemy.id, next));
      this.hub.planEnemyAction(this.joinCode, enemy.id, { actions: next });
      this.store.dispatch(new GmSelectEnemy(null)); // nothing can follow it
      return;
    }
    this.store.dispatch(this.armedAbilityId === abilityId ? new DisarmAbility() : new ArmAbility(abilityId));
  }

  onSelectEnemy(combatantId: string): void {
    const current = this.store.selectSnapshot(EncounterState.gmSelectedEnemyId);
    // Clicking the already-selected enemy deselects it
    this.store.dispatch(new GmSelectEnemy(current === combatantId ? null : combatantId));
  }

  /** Appends a Defend to the monster's queue if its AP allows. */
  onDefend(enemy: Combatant): void {
    const queue = this.getPlan(enemy.id) ?? [];
    if (skipsRoundReason(enemy) || queueEnded(queue, enemy.abilities)) return;
    if (!canAfford(queue, 'defend', enemy.maxAp, costsFor(enemy, this.apCosts), enemy.abilities)) return;
    const next = [...queue, entry('defend')];
    this.store.dispatch(new GmSetEnemyPlan(enemy.id, next));
    this.hub.planEnemyAction(this.joinCode, enemy.id, { actions: next });
  }

  /** Whether the monster's queued moves end on the map's edge with AP left to Escape (SPRINT_H2_2 E3). */
  canEscape(enemy: Combatant): boolean {
    const queue = this.getPlan(enemy.id) ?? [];
    if (skipsRoundReason(enemy) || queueEnded(queue, enemy.abilities)) return false;
    const positions = this.store.selectSnapshot(MapState.positions);
    const grid = this.store.selectSnapshot(MapState.grid);
    const { position } = walkQueue(positions[enemy.id], queue, enemy.abilities, enemy.movementRange, positions, grid);
    return !!position && isEdge(grid, position)
      && canAfford(queue, 'escape', enemy.maxAp, costsFor(enemy, this.apCosts), enemy.abilities);
  }

  /** Appends an Escape, which ends the monster's queue. */
  onEscape(enemy: Combatant): void {
    if (!this.canEscape(enemy)) return;
    const next = [...this.getPlan(enemy.id) ?? [], entry('escape')];
    this.store.dispatch(new GmSetEnemyPlan(enemy.id, next));
    this.hub.planEnemyAction(this.joinCode, enemy.id, { actions: next });
    this.store.dispatch(new GmSelectEnemy(null));
  }

  /** Clears the monster's queue here and on the server (unplanned monsters defend on lock-in). */
  onClearPlan(combatantId: string): void {
    this.store.dispatch(new GmClearEnemyPlan(combatantId));
    this.hub.planEnemyAction(this.joinCode, combatantId, { actions: [] });
  }

  onLockInEnemies(): void {
    if (this.lockedIn) return;
    this.lockedIn = true;
    this.store.dispatch(new GmSelectEnemy(null));
    this.hub.lockInEnemies(this.joinCode);
  }
}
