import { CommonModule } from '@angular/common';
import { ChangeDetectionStrategy, Component, HostListener, Input, OnInit, computed, inject, signal } from '@angular/core';
import { GmEnemyPlannerComponent } from '../gm-enemy-planner/gm-enemy-planner.component';
import { AbilityBarComponent } from '../ability-bar/ability-bar.component';
import { Store } from '@ngxs/store';
import { Observable, map } from 'rxjs';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { MapState } from '../../../state/map/map.state';
import {
  ArmAbility, DisarmAbility, GmSelectEnemy, GmSetEnemyPlan, SelectMyCombatant, SetMyPlannedAction,
} from '../../../state/encounter/encounter.actions';
import {
  DEFAULT_AP_COSTS, MELEE_REACH, abilityTakesCell, abilityTakesTargets, apCost, apSpent, canAfford,
  blockOf, canAffordEntry, canTargetWithAbility, chebyshev, describeQueue, entry, entryMoves,
  isMoveType, maxTargets, skipsRoundReason, walkQueue, queuedPrepared, queuedEscape, queueEnded, isPrepared, callOutAllowed, costsFor } from '../../../state/encounter/plan-queue';

import { UNLIMITED_RANGE, armedEntry, basicAttacks, isBasicAction, isBasicAttack, stabilizeAction } from '../../../state/encounter/basic-actions';
import { GameHubService } from '../../../core/services/game-hub.service';
import { Combatant, isControlledBy } from '../../../state/encounter/encounter.model';
import { Position } from '../../../state/map/map.state.model';
import { AbilityDto, ActiveConditionDto, IntelDto, PlannedActionEntry, StaminaRulesDto } from '../../../contracts/hub-contracts.generated';
import { ActiveAura, ResolutionPlaybackService } from '../../../core/services/resolution-playback.service';
import { MOVE_EASING_CSS } from '../../../core/services/playback-timeline';
import { ReviewFocusService } from '../../../core/ux/review-focus.service';
import { StaminaForecast, forecastLine, forecastStamina, forecastWarning, barPercent, staminaTitle } from '../../../rules/stamina';
import { GridHighlights, cellKey, computeHighlights, gridOf, reachWarning, sightWarning } from './grid-highlights';
import { isEdge, blocksMovement, describeTerrain, hasHeights, heightAt, isWall, terrainAt } from '../../../rules/pathfinder';
import { inMeleeReach } from '../../../rules/elevation';
import { visibleCells, visionRangeOf } from '../../../rules/vision';
import { HIDDEN_ID, isHideAbility, watchersOf } from '../../../rules/hiding';
import { MapViewportComponent } from '../map-viewport/map-viewport.component';
import { CELL_PX } from '../map-viewport/camera';

interface Cell {
  x: number;
  y: number;
}

/** The tooltip line on a fogged cell (3C PR 1). */
export const OUT_OF_SIGHT = 'Out of sight';

/** A cell of the board's (transparent) cell layer, with its lookup key into the precomputed highlights. */
interface CellView extends Cell {
  key: string;
  /** A wall (3M.2): drawn by the canvas, takes no clicks or highlights. */
  wall: boolean;
}

/** A token on the board, at the position currently shown (animated during playback). */
interface TokenView {
  combatant: Combatant;
  x: number;
  y: number;
  /** How many tokens before this one share its cell (an ally passing through mid-playback, SPRINT_3M B5). */
  overlap?: number;
  /** Fogged playback (3C PR 2): an enemy that went out of sight, drawn faded where it was last seen. */
  ghost?: boolean;
  /** Fogged playback (3C PR 2): tokens fade in as they come into sight. */
  fog?: boolean;
}

/** Floating damage / MISS text above a combatant; `stack` lifts it above earlier texts on the same token. */
interface FloatView {
  key: number;
  /** Who it floats over: it eases along with their token. */
  combatantId: string;
  text: string;
  kind: string;
  x: number;
  y: number;
  stack: number;
}

/** Board pixels per cell at zoom 1 (SPRINT_3M M2: a fixed size; the viewport's camera decides how much shows). */
const CELL_PITCH_PX = CELL_PX;
/** Inset that centres a 24px token in a 32px cell. */
const TOKEN_INSET_PX = 4;
/** How far a token that shares a cell is nudged (right and up, per token already there) so both stay visible. */
const OVERLAP_OFFSET_PX = 8;
/** Fade time for a token being defeated (matches the defeat beat). */
const FADE_MS = 500;

import { ConditionChipsComponent } from '../condition-chips/condition-chips.component';
import { budgetNote, describeDuration, traitsNote } from '../condition-chips/condition-format';
import { LeyCell, leyAt } from '../../../rules/ley-field';
import {
  CHANNELING_ID, channelingBudgetNote, channelingLine, describeAffinityBonus, leyCellDescription, withBonus,
} from '../../../rules/channeling-preview';
@Component({
  selector: 'app-grid',
  standalone: true,
  imports: [CommonModule, GmEnemyPlannerComponent, AbilityBarComponent, ConditionChipsComponent, MapViewportComponent],
  templateUrl: './grid.component.html',
  styleUrl: './grid.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GridComponent implements OnInit {
  @Input() joinCode = '';
  // Signal-backed, so the computed highlights and camera framing follow them.
  @Input() set myUserId(id: string) { this.myUserIdS.set(id); }
  get myUserId(): string { return this.myUserIdS(); }
  @Input() set isGm(value: boolean) { this.isGmS.set(value); }
  get isGm(): boolean { return this.isGmS(); }
  private readonly myUserIdS = signal('');
  private readonly isGmS = signal(false);

  isPlanning$!: Observable<boolean>;
  timerSeconds$!: Observable<number | null>;

  private readonly store = inject(Store);
  private readonly hub = inject(GameHubService);
  private readonly playback = inject(ResolutionPlaybackService);
  /** Scene Lab: focus on one actor (dims the rest; off in the app). */
  readonly reviewFocus = inject(ReviewFocusService);

  // Everything the template and the highlights read is a signal, so the component can be OnPush and the cell
  // highlights are worked out once per change of what they depend on (SPRINT_3M M2).
  private readonly combatantsS = this.store.selectSignal(EncounterState.combatants);
  private readonly positionsS = this.store.selectSignal(MapState.positions);
  readonly gridWidth = this.store.selectSignal(MapState.gridWidth);
  readonly gridHeight = this.store.selectSignal(MapState.gridHeight);
  /** Terrain rows (3M.2); empty for a blank map. */
  readonly terrain = this.store.selectSignal(MapState.terrain);
  /** The server's terrain table (3M PR 5). */
  readonly terrainTypes = this.store.selectSignal(MapState.terrainTypes);
  /** Height of each cell by row (3M PR 6); null for a flat map. */
  readonly heights = this.store.selectSignal(MapState.heights);
  /** The map as the pathfinder sees it. */
  private readonly grid = computed(() =>
    gridOf(this.gridWidth(), this.gridHeight(), this.terrain(), this.terrainTypes(), this.heights()));
  /** The map's ley points compiled per cell (3M.5). */
  readonly leyField = this.store.selectSignal(MapState.leyField);
  readonly leyPoints = this.store.selectSignal(MapState.leyPoints);
  /** Fog of war is on (3C). */
  readonly fogOfWar = this.store.selectSignal(MapState.fogOfWar);
  /** The GM is looking through the party's eyes (the viewport's 👁 Party vision toggle, 3C V14). */
  readonly partyVision = signal(false);
  /** Offer the GM the Party vision toggle: only in a fogged encounter. */
  readonly partyVisionAvailable = computed(() => this.isGmS() && this.fogOfWar());
  /**
   * The cells this viewer sees (3C PR 1, SPRINT_3C V4): every cell one of their own characters sees (the GM with Party
   * vision on: the whole party's), worked out with the server's vision rule (rules/vision.ts). Null when nothing is
   * fogged: fog of war off, or the GM's full view. The server sends only the enemies on lit cells.
   */
  readonly litCells = computed<ReadonlySet<string> | null>(() => {
    if (!this.fogOfWar()) return null;
    const gm = this.isGmS();
    if (gm && !this.partyVision()) return null;
    const userId = this.myUserIdS();
    const positions = this.positionsS();
    const eyes = this.combatantsS()
      .filter(c => gm ? c.combatantType === 'player' : isControlledBy(c, userId))
      .filter(c => !!positions[c.id])
      .map(c => ({ cell: positions[c.id], range: visionRangeOf(c) }));
    return visibleCells(this.grid(), eyes);
  });
  private readonly myPlansS = this.store.selectSignal(EncounterState.myPlannedActions);
  private readonly selectedIdS = this.store.selectSignal(EncounterState.selectedCombatantId);
  private readonly gmSelectedEnemyIdS = this.store.selectSignal(EncounterState.gmSelectedEnemyId);
  private readonly enemyPlansS = this.store.selectSignal(EncounterState.enemyPlannedActions);
  private readonly staminaRulesS = this.store.selectSignal(EncounterState.staminaRules);
  private readonly apCostsS = this.store.selectSignal(EncounterState.apCosts);
  private readonly armedAbilityIdS = this.store.selectSignal(EncounterState.armedAbilityId);
  private readonly intelS = this.store.selectSignal(EncounterState.intel);
  private readonly lockedInS = signal(false);
  private readonly pickedS = signal<string[]>([]);
  private readonly hoveredS = signal<string | null>(null);
  private readonly hoveredCellS = signal<Position | null>(null);
  private readonly disengageS = signal(false);

  private get combatants(): Combatant[] { return this.combatantsS(); }
  private get positions(): Record<string, Position> { return this.positionsS(); }

  /** This user's plans this round, per character they control. */
  get myPlans(): Record<string, PlannedActionEntry[]> { return this.myPlansS(); }
  private get selectedCombatantId(): string | null { return this.selectedIdS(); }
  get gmSelectedEnemyId(): string | null { return this.gmSelectedEnemyIdS(); }
  get enemyPlannedActions(): Record<string, PlannedActionEntry[]> { return this.enemyPlansS(); }
  get apCosts(): Record<string, number> { return this.apCostsS() ?? DEFAULT_AP_COSTS; }
  /** The stamina rules, when this battle uses them (SPRINT_STAMINA_PROTOTYPE). */
  get staminaRules(): StaminaRulesDto | null { return this.staminaRulesS() ?? null; }
  /** The selected character's AP costs: its own (a trait hook) over the phase's (SPRINT_H2_1 T6). */
  get selectedApCosts(): Readonly<Record<string, number>> { return costsFor(this.selected, this.apCosts); }
  /** What a Disengage costs the selected character: 2, or 1 with Relentless / Slippery. */
  get disengageCost(): number { return apCost('disengage', this.selectedApCosts); }
  /** What a Stabilize costs the selected character: 2, or 1 with Field Medic. */
  get stabilizeCost(): number { return apCost('stabilize', this.selectedApCosts); }
  /** The ability the next click on a token uses (3B.3), or null. */
  get armedAbilityId(): string | null { return this.armedAbilityIdS(); }

  get lockedIn(): boolean { return this.lockedInS(); }
  set lockedIn(value: boolean) { this.lockedInS.set(value); }
  /** Targets picked so far for an armed "combatants" ability, in pick order (their roll order). */
  get pickedTargetIds(): string[] { return this.pickedS(); }
  set pickedTargetIds(ids: string[]) { this.pickedS.set(ids); }
  /** The token under the pointer, for the Charge path preview. */
  get hoveredCombatantId(): string | null { return this.hoveredS(); }
  set hoveredCombatantId(id: string | null) { this.hoveredS.set(id); }
  /** The next move click queues a Disengage (3B.6): no opportunity attacks, 2 AP. Turns off once used. */
  get disengageArmed(): boolean { return this.disengageS(); }
  set disengageArmed(value: boolean) { this.disengageS.set(value); }

  /** The board's cells, row by row: a transparent layer over the map canvas that takes the clicks. */
  readonly cells = computed<CellView[]>(() => {
    const cells: CellView[] = [];
    const grid = this.grid();
    for (let y = 0; y < this.gridHeight(); y++)
      for (let x = 0; x < this.gridWidth(); x++)
        cells.push({ x, y, key: cellKey(x, y), wall: isWall(grid, { x, y }) });
    return cells;
  });

  readonly boardWidthPx = computed(() => this.gridWidth() * CELL_PITCH_PX);
  readonly boardHeightPx = computed(() => this.gridHeight() * CELL_PITCH_PX);
  readonly gridColumns = computed(() => `repeat(${this.gridWidth()}, ${CELL_PITCH_PX}px)`);

  /** Every cell highlight (move range, ability reach, Charge path, threats, ghosts), worked out in one go. */
  readonly highlights = computed<GridHighlights>(() => {
    const armed = this.armedAbility;
    const user = this.abilityUser;
    return computeHighlights({
      width: this.gridWidth(),
      height: this.gridHeight(),
      terrain: this.terrain(),
      terrainTypes: this.terrainTypes(),
      heights: this.heights(),
      combatants: this.combatants,
      positions: this.positions,
      shownPositions: this.shownPositions,
      apCosts: this.apCosts,
      mover: this.moveRangeOwner,
      showThreats: !this.disengageArmed,
      armed: armed && user ? { ability: armed, user, queue: this.queueOf(user) } : null,
      hoveredId: this.hoveredCombatantId,
      hoveredCell: this.hoveredCellS(),
      myPlans: this.myPlans,
      enemyPlans: this.enemyPlannedActions,
      selectedPlan: this.selectedPlan,
    });
  });

  /**
   * The previewed move path (3M.2) as SVG polyline points through cell centres, or null: the path the server will walk
   * to the hovered cell (a forecast if the move resolves after the queue's first tick).
   */
  readonly movePathPoints = computed<string | null>(() => {
    const path = this.highlights().movePath;
    if (path.length < 2) return null;
    const half = CELL_PITCH_PX / 2;
    return path.map(p => `${p.x * CELL_PITCH_PX + half},${p.y * CELL_PITCH_PX + half}`).join(' ');
  });
  readonly movePathForecast = computed(() => this.highlights().movePathForecast);

  /**
   * The paths the tick's movers are about to walk, drawn during playback from the path preview to the end of the
   * movement (blue for the party, red for enemies), as SVG polyline points through cell centres.
   */
  readonly playbackPaths = computed(() => {
    const half = CELL_PITCH_PX / 2;
    const monsters = new Set(this.combatants.filter(c => c.combatantType === 'monster').map(c => c.id));
    return Object.entries(this.playback.paths())
      .filter(([, path]) => path.length > 1)
      .map(([id, path]) => ({
        id,
        enemy: monsters.has(id),
        points: path.map(p => `${p.x * CELL_PITCH_PX + half},${p.y * CELL_PITCH_PX + half}`).join(' '),
      }));
  });
  /** The paths dim once the walking starts, so the tokens are what the eye follows. */
  readonly pathsWalking = computed(() => this.playback.phase() === 'movement' || this.playback.phase() === 'reaction');

  /** Where the user's combatants stand: the camera frames them when the whole map doesn't fit (SPRINT_3M M3). */
  readonly partyCells = computed<Position[]>(() => {
    const mine = this.isGm
      ? this.combatants.filter(c => c.combatantType === 'monster')
      : this.combatants.filter(c => isControlledBy(c, this.myUserId));
    return mine.map(c => this.positions[c.id]).filter((p): p is Position => !!p);
  });

  /** Where the character being planned for (or the GM's monster) stands: Center on selected goes there. */
  readonly selectedCell = computed<Position | null>(() => {
    const who = this.isGm ? this.combatants.find(c => c.id === this.gmSelectedEnemyId) : this.selected;
    return (who && this.positions[who.id]) ?? null;
  });

  ngOnInit(): void {
    this.isPlanning$ = this.store.select(EncounterState.isPlanning);

    this.timerSeconds$ = this.store.select(EncounterState.planningTimerExpiresAt).pipe(
      map(expiresAt => {
        if (!expiresAt) return null;
        const diff = Math.max(0, Math.floor((new Date(expiresAt).getTime() - Date.now()) / 1000));
        return diff;
      })
    );

    // A new round means nobody is locked in yet.
    this.store.select(EncounterState.roundNumber).subscribe(() => {
      this.lockedIn = false;
      this.disengageArmed = false;
    });
    // A new (or no) ability starts a fresh pick.
    this.store.select(EncounterState.armedAbilityId).subscribe(() => this.pickedTargetIds = []);
  }

  // ----- Who am I planning for -----

  /** Living characters this user controls (one normally, several in Quick Battle). */
  get myCombatants(): Combatant[] {
    return this.combatants.filter(c => isControlledBy(c, this.myUserId) && !c.isDefeated);
  }

  /** The character being planned for: the one picked, or else the first living one that can act this round. */
  get selected(): Combatant | null {
    const mine = this.myCombatants;
    return mine.find(c => c.id === this.selectedCombatantId) ?? mine.find(c => !skipsRoundReason(c)) ?? mine[0] ?? null;
  }

  /** Why the selected character skips this round (Stunned, 3B.4 PR 3), or null. The server has locked it in. */
  get selectedSkips(): string | null {
    const selected = this.selected;
    return selected ? skipsRoundReason(selected) : null;
  }

  /**
   * "-1 Weakened" when conditions change the selected character's AP this round (3B.4 PR 3), and "+1 Channeling" when the
   * ley cell it starts the round on does (3M.5).
   */
  get apNote(): string {
    return this.budgetNoteOf('ap');
  }

  /** "-2 Slowed", "+2 Channeling" when conditions or a ley cell change the selected character's movement this round. */
  get moveNote(): string {
    return this.budgetNoteOf('movement');
  }

  private budgetNoteOf(field: 'ap' | 'movement'): string {
    const selected = this.selected;
    if (!selected) return '';
    const changed = field === 'ap' ? selected.maxAp !== selected.baseMaxAp : selected.movementRange !== selected.baseMovementRange;
    if (!changed) return '';
    const start = leyAt(this.leyField(), this.positions[selected.id]);
    return [budgetNote(selected.conditions, field), channelingBudgetNote(start, selected.leyAffinities, field, selected.channelingPowerBonus)].filter(n => n).join(', ');
  }

  /** The ley cell the selected character's queue leaves it on (3M.5), or null: the ability bar previews Channeling there. */
  get queueEndLeyCell(): LeyCell | null {
    const me = this.selected;
    if (!me || this.leyField().size === 0) return null;
    return leyAt(this.leyField(), this.walk(me, this.selectedPlan).position) ?? null;
  }

  /**
   * The enemies the planner knows of that would see where the selected character's queue leaves it (3C PR 4): its Hide
   * button warns. Only for a character with a Hide ability.
   */
  get hideWatchers(): string[] {
    const me = this.selected;
    if (!me || !me.abilities.some(isHideAbility)) return [];
    const positions = this.positionsS();
    const enemies = this.combatantsS()
      .filter(c => c.combatantType !== me.combatantType && c.status === 'standing' && !!positions[c.id])
      .map(c => ({ name: c.characterName, cell: positions[c.id], range: visionRangeOf(c) }));
    const at = this.walk(me, this.selectedPlan).position;
    return at ? watchersOf(this.grid(), at, enemies) : [];
  }

  /** "⚡ Channeling Heart (Ravager): +3 melee damage" for where the selected character's queue leaves it (3M.5), or null. */
  get channelingNote(): string | null {
    const me = this.selected;
    return me && !this.lockedIn ? channelingLine(this.queueEndLeyCell ?? undefined, me.leyAffinities, me.channelingPowerBonus) : null;
  }

  /**
   * Ley cells' tooltips (3M.5): "Heart — raw ley energy, power 3", and while planning what the selected character would
   * get there ("Bruiser here: +3 melee damage").
   */
  private readonly leyTitles = computed<Record<string, string>>(() => {
    const field = this.leyField();
    if (field.size === 0) return {};
    const me = this.selected;
    const titles: Record<string, string> = {};
    for (const [key, cell] of field) {
      const bonus = me && me.leyAffinities.length > 0 ? describeAffinityBonus(me.leyAffinities, withBonus(cell.power, me.channelingPowerBonus)) : [];
      titles[key] = leyCellDescription(cell) + (bonus.length > 0 ? `\n${me!.characterName} here: ${bonus.join(', ')}` : '');
    }
    return titles;
  });

  /**
   * What each non-floor terrain cell is and costs (3M PR 5): "Shallow water — costs 2"; on a map with heights (3M PR 6),
   * every cell's height too: "Height 2".
   */
  private readonly terrainTitles = computed<Record<string, string>>(() => {
    const grid = this.grid();
    const titles: Record<string, string> = {};
    const heights = hasHeights(grid);
    if (grid.terrain.length === 0 && !heights) return titles;
    for (let y = 0; y < grid.height; y++)
      for (let x = 0; x < grid.width; x++) {
        if (isWall(grid, { x, y })) continue;
        const parts = [describeTerrain(terrainAt(grid, { x, y })), heights ? `Height ${heightAt(grid, { x, y })}` : null]
          .filter((t): t is string => !!t);
        if (parts.length > 0) titles[cellKey(x, y)] = parts.join(' · ');
      }
    return titles;
  });

  /** "Out of sight" on every fogged cell (3C PR 1). */
  private readonly fogTitles = computed<Record<string, string>>(() => {
    const lit = this.litCells();
    const titles: Record<string, string> = {};
    if (!lit) return titles;
    for (let y = 0; y < this.gridHeight(); y++)
      for (let x = 0; x < this.gridWidth(); x++) {
        const key = cellKey(x, y);
        if (!lit.has(key)) titles[key] = OUT_OF_SIGHT;
      }
    return titles;
  });

  /** Every cell's tooltip: the highlight's (move range, threats, …), the terrain's, the ley cell's and the fog's. */
  readonly cellTitles = computed<Partial<Record<string, string>>>(() => {
    const highlightTitles = this.highlights().titles;
    const ley = this.leyTitles();
    const terrain = this.terrainTitles();
    const fog = this.fogTitles();
    if (Object.keys(ley).length === 0 && Object.keys(terrain).length === 0 && Object.keys(fog).length === 0) return highlightTitles;
    const merged: Partial<Record<string, string>> = {};
    const keys = new Set([...Object.keys(highlightTitles), ...Object.keys(terrain), ...Object.keys(ley), ...Object.keys(fog)]);
    for (const key of keys) {
      const parts = [highlightTitles[key], terrain[key], ley[key], fog[key]].filter((t): t is string => !!t);
      if (parts.length > 0) merged[key] = parts.join('\n');
    }
    return merged;
  });

  get selectedPlan(): PlannedActionEntry[] {
    const selected = this.selected;
    return selected ? this.myPlans[selected.id] ?? [] : [];
  }

  get controlsSeveral(): boolean {
    return this.myCombatants.length > 1;
  }

  /** Characters with a plan, counting those who skip this round (already locked in by the server) as done. */
  get plannedCount(): number {
    return this.myCombatants.filter(c => skipsRoundReason(c) || (this.myPlans[c.id]?.length ?? 0) > 0).length;
  }

  /** Characters who can act this round and have a plan: Lock In needs at least one. */
  get actingPlannedCount(): number {
    return this.myCombatants.filter(c => !skipsRoundReason(c) && (this.myPlans[c.id]?.length ?? 0) > 0).length;
  }

  /** Every character this user controls skips this round: nothing to plan or lock in. */
  get allSkip(): boolean {
    const mine = this.myCombatants;
    return mine.length > 0 && mine.every(c => skipsRoundReason(c));
  }

  get lockInLabel(): string {
    if (this.lockedIn || this.allSkip) return 'Locked in ✓';
    if (this.staminaRules && this.actingPlannedCount === 0) return 'Rest'; // an empty plan is a rest (T8)
    return this.controlsSeveral ? `Lock In All (${this.plannedCount}/${this.myCombatants.length} planned)` : 'Lock In';
  }

  /** Whether Lock In can be pressed: someone has a plan, or (stamina rules) nobody needs one. */
  get canLockIn(): boolean {
    return !this.lockedIn && (this.actingPlannedCount > 0 || (!!this.staminaRules && !this.allSkip));
  }

  /** What the selected character's queue does to their stamina; null without the stamina rules. */
  private get staminaForecast(): StaminaForecast | null {
    const [me, rules] = [this.selected, this.staminaRules];
    return me && rules && !this.lockedIn ? forecastStamina(me, this.selectedPlan, rules, this.apCosts) : null;
  }

  get staminaLine(): string | null {
    const f = this.staminaForecast;
    return f && forecastLine(f);
  }

  get staminaWarning(): string | null {
    const f = this.staminaForecast;
    return f && forecastWarning(f, this.staminaRules!);
  }

  /** The HP bar under a token: width in percent as playback has shown it, or null for one that's out of the fight. */
  hpBar(c: Combatant): number | null {
    return this.playback.isDefeated(c) ? null : barPercent(this.playback.hpOf(c), c.maxHp);
  }

  /** The stamina bar under the HP bar: width in percent as playback has shown it, or null for none. */
  staminaBar(c: Combatant): number | null {
    const now = this.playback.staminaOf(c);
    return now === null || this.playback.isDefeated(c) ? null : barPercent(now, c.stamina!.max);
  }

  isWinded(c: Combatant): boolean {
    return (this.playback.staminaOf(c) ?? 1) <= 0;
  }

  isMine(combatant: Combatant): boolean {
    return isControlledBy(combatant, this.myUserId);
  }

  isSelected(combatant: Combatant): boolean {
    return this.controlsSeveral && this.selected?.id === combatant.id;
  }

  hasPlan(combatant: Combatant): boolean {
    return (this.myPlans[combatant.id]?.length ?? 0) > 0;
  }

  // ----- Rendering helpers -----

  private get isPlayingBack(): boolean {
    return this.playback.playing();
  }

  /** Positions on screen: the playback's while a round plays back, otherwise the map's. */
  private get shownPositions(): Record<string, Position> {
    return this.isPlayingBack ? this.playback.positions() : this.positions;
  }

  tokenAt(cell: Cell): Combatant | null {
    const pos = this.shownPositions;
    for (const combatant of this.combatants) {
      const p = pos[combatant.id];
      if (p && p.x === cell.x && p.y === cell.y)
        return combatant;
    }
    return null;
  }

  /**
   * Every token on the board. Tokens live in their own layer above the cells, one element per
   * combatant, so they glide between cells and keep their auras instead of being rebuilt in
   * each new cell.
   */
  get tokens(): TokenView[] {
    const pos = this.shownPositions;
    const views: TokenView[] = [];
    const perCell = new Map<string, number>();
    // A fogged round's playback (3C PR 2) draws its own roster: enemies come into sight and go out of it.
    const roster = this.isPlayingBack ? this.playback.roster() : null;
    for (const combatant of roster ?? this.combatants) {
      const p = pos[combatant.id];
      if (!p) continue;
      const sighting = roster ? this.playback.sightingOf(combatant.id) : 'shown';
      if (sighting === 'hidden') continue;
      // Escaped (SPRINT_H2_2 E8): it fades out past the edge and leaves no "last seen" ghost there.
      if (sighting === 'ghost' && this.shownStatus(combatant).status === 'escaped') continue;
      // During playback a mover can pass through an ally's cell for a beat; offset it so both tokens show.
      const key = `${p.x},${p.y}`;
      const overlap = perCell.get(key) ?? 0;
      perCell.set(key, overlap + 1);
      const view: TokenView = overlap > 0 ? { combatant, x: p.x, y: p.y, overlap } : { combatant, x: p.x, y: p.y };
      if (roster) view.fog = true;
      if (sighting === 'ghost') view.ghost = true;
      views.push(view);
    }
    return views;
  }

  trackToken(_: number, token: TokenView): string {
    return token.combatant.id;
  }

  trackKey(_: number, item: { key: number }): number {
    return item.key;
  }

  tokenTransform(token: { x: number; y: number; overlap?: number }): string {
    const nudge = (token.overlap ?? 0) * OVERLAP_OFFSET_PX;
    return `translate(${token.x * CELL_PITCH_PX + TOKEN_INSET_PX + nudge}px, ${token.y * CELL_PITCH_PX + TOKEN_INSET_PX - nudge}px)`;
  }

  /** Durations for the token transitions: transform (movement), opacity and background (defeat fade). */
  get tokenTransitionDurations(): string {
    return `${this.playback.moveMs()}ms, ${FADE_MS}ms, ${FADE_MS}ms`;
  }

  /** How a token eases into its next cell during playback (speeds up, glides, slows down): transform, then the fades. */
  tokenTimingFunctions(combatantId: string): string {
    return `${this.moveEasingCss(combatantId)}, ease, ease`;
  }

  /** Dimmed during an exchange that doesn't involve them (playback plays one exchange at a time). */
  isSpotlightDimmed(combatantId: string): boolean {
    return this.playback.isDimmed(combatantId);
  }

  /**
   * Their part in the exchange being played: its actor (gold ring), one of its targets (red ring; green when it helps
   * them), or neither.
   */
  spotlightRole(combatantId: string): 'actor' | 'target' | 'helped' | null {
    const spot = this.playback.spotlight();
    if (spot?.actor === combatantId) return 'actor';
    if (spot?.targets?.includes(combatantId)) return spot.helps ? 'helped' : 'target';
    return null;
  }

  /** At 0 HP mid-tick but still acting: they fall with the tick's other fallen after its last exchange. */
  isStaggered(c: Combatant): boolean {
    return this.playback.isStaggered(c);
  }

  /** The CSS easing of a combatant's current glide (linear when it isn't listed). */
  moveEasingCss(combatantId: string): string {
    return MOVE_EASING_CSS[this.playback.easing()[combatantId] ?? 'linear'];
  }

  get floatTransitionDuration(): string {
    return `${this.playback.moveMs()}ms`;
  }

  /** Auras glowing on a combatant right now (miss, hit, hurt). */
  aurasFor(combatantId: string): ActiveAura[] {
    return this.playback.auras().filter(a => a.combatantId === combatantId);
  }

  get auraMs(): number {
    return this.playback.timing.auraMs;
  }

  get floatMs(): number {
    return this.playback.timing.floatMs;
  }

  /** Floating damage / MISS texts, positioned over their combatants. */
  get floats(): FloatView[] {
    const pos = this.shownPositions;
    const stacks: Record<string, number> = {};
    const views: FloatView[] = [];
    for (const f of this.playback.floats()) {
      const p = pos[f.combatantId];
      if (!p) continue;
      const stack = stacks[f.combatantId] ?? 0;
      stacks[f.combatantId] = stack + 1;
      views.push({ key: f.key, combatantId: f.combatantId, text: f.text, kind: f.kind, x: p.x, y: p.y, stack });
    }
    return views;
  }

  floatTransform(f: FloatView): string {
    return `translate(${f.x * CELL_PITCH_PX}px, ${f.y * CELL_PITCH_PX - 10 - f.stack * 17}px)`;
  }

  /** Defeated as far as the screen has shown (playback reveals defeats as they happen). */
  isShownDefeated(combatant: Combatant): boolean {
    return this.playback.isDefeated(combatant);
  }

  /** Status as shown, with bleedout rounds left (3B.5). */
  shownStatus(combatant: Combatant) {
    return this.playback.statusOf(combatant);
  }

  /** The prepared reaction the token is watching with during playback (3B.6), for its 👁 badge; null if none. */
  shownWatching(combatant: Combatant): string | null {
    return this.playback.watchingOf(combatant);
  }

  /** Hidden from its enemies (3C PR 4), as playback shows it: a translucent token. */
  shownHidden(combatant: Combatant): boolean {
    return this.playback.hiddenOf(combatant);
  }

  /** Conditions as shown (3B.4): playback reveals them as they land. */
  shownConditions(combatant: Combatant): ActiveConditionDto[] {
    return this.playback.conditionsOf(combatant);
  }

  tokenTitle(combatant: Combatant): string {
    const { status, bleedoutRoundsLeft } = this.playback.statusOf(combatant);
    const state = status === 'downed' ? ` — downed, bleeds out in ${bleedoutRoundsLeft} ${bleedoutRoundsLeft === 1 ? 'round' : 'rounds'}`
      : status === 'stable' ? ' — stable' : status === 'dead' ? ' — dead' : status === 'escaped' ? ' — escaped' : '';
    const conditions = this.playback.conditionsOf(combatant);
    const shown = conditions.length > 0
      ? ` — ${conditions.map(c => c.condition.id === CHANNELING_ID || c.condition.id === HIDDEN_ID ? c.condition.name : `${c.condition.name} (${describeDuration(c.roundsLeft)})`).join(', ')}`
      : '';
    const { outOfSight, highGround, acrossCliff } = this.highlights();
    const notes = [outOfSight.get(combatant.id), acrossCliff.get(combatant.id), highGround.get(combatant.id)]
      .filter((n): n is string => !!n);
    return `${combatant.characterName} (HP: ${this.playback.hpOf(combatant)}/${combatant.maxHp})${state}${shown}`
      + (combatant.stamina && !state ? ` — ${staminaTitle(combatant.stamina, this.playback.staminaOf(combatant)!)}` : '')
      + notes.map(n => ` — ${n}`).join('');
  }

  /** The planner would attack this target from higher ground (3M PR 6): its ▲ badge. */
  hasHighGround(combatant: Combatant): boolean {
    return this.highlights().highGround.has(combatant.id);
  }

  /** A melee target across a cliff while a melee ability is armed (3M PR 6), shown greyed: no melee reaches it. */
  isAcrossCliff(combatant: Combatant): boolean {
    const h = this.highlights();
    return h.acrossCliffGreyed && h.acrossCliff.has(combatant.id);
  }

  /**
   * A target the planner can't see from where its queued moves end (3M PR 3), shown greyed. Clicking it still queues the
   * attack: the target may move, and the server checks sight when the action resolves.
   */
  isOutOfSight(combatant: Combatant): boolean {
    return this.highlights().outOfSight.has(combatant.id);
  }

  /** "No line of sight from (x, y) right now" for the selected character's queue (3M PR 3), or null. */
  get sightWarning(): string | null {
    const me = this.selected;
    return me && !this.lockedIn ? sightWarning(this.grid(), me, this.selectedPlan, this.positions) : null;
  }

  /** "Goblin is out of melee reach from (x, y)" for the selected character's queued Melee Attack or Stabilize, or null. */
  get reachWarning(): string | null {
    const me = this.selected;
    return me && !this.lockedIn ? reachWarning(this.grid(), me, this.selectedPlan, this.combatants, this.positions) : null;
  }

  onTokenClick(token: TokenView): void {
    this.onCellClick({ x: token.x, y: token.y });
  }

  onTokenHover(token: TokenView | null): void {
    this.hoveredCombatantId = token?.combatant.id ?? null;
  }

  /** The cell under the pointer (3M.2): a reachable one shows the path a move there would walk. */
  onCellHover(cell: Cell | null): void {
    const current = this.hoveredCellS();
    if (cell?.x === current?.x && cell?.y === current?.y) return;
    this.hoveredCellS.set(cell ? { x: cell.x, y: cell.y } : null);
  }

  /**
   * Where the combatant's queued moves end and how many movement cells they use, counting ability
   * moves (Dash, Charge) the way the server's PlanValidator does.
   */
  private walk(combatant: Combatant, queue: PlannedActionEntry[]) {
    return walkQueue(this.positions[combatant.id], queue, combatant.abilities, combatant.movementRange, this.positions, this.grid());
  }

  /**
   * Whose move range the grid shows: the monster the GM is planning, or the character being planned for while not
   * locked in; with the kind of move the next click queues. Null for none.
   */
  private get moveRangeOwner(): { combatant: Combatant; queue: PlannedActionEntry[]; moveType: 'move' | 'disengage' } | null {
    if (this.isPlayingBack) return null; // a round playing back: the board shows what happens, not what could
    if (this.isGm && this.gmSelectedEnemyId) {
      const enemy = this.combatants.find(c => c.id === this.gmSelectedEnemyId);
      return enemy ? { combatant: enemy, queue: this.enemyQueue(enemy.id), moveType: 'move' } : null;
    }
    if (this.lockedIn) return null;
    const mine = this.selected;
    return mine ? { combatant: mine, queue: this.selectedPlan, moveType: !this.isGm && this.disengageArmed ? 'disengage' : 'move' } : null;
  }

  /**
   * A free cell the mover can still walk to this round: measured from where its queued moves end, within the
   * movement cells it has left, and only while it can afford another move (3B.2). See `grid-highlights.ts`.
   */
  isInRange(cell: Cell): boolean {
    return this.highlights().inRange.has(cellKey(cell.x, cell.y));
  }

  private enemyQueue(combatantId: string): PlannedActionEntry[] {
    return this.enemyPlannedActions[combatantId] ?? [];
  }

  // ----- Threat preview (3B.6) -----

  /**
   * A highlighted move cell that a plain move to would step out of an enemy's reach (SPRINT_3B6 X2): that enemy gets
   * an opportunity attack. From planning positions only; nothing while Disengage is armed (it provokes none).
   */
  isThreatened(cell: Cell): boolean {
    return this.highlights().threatened.has(cellKey(cell.x, cell.y));
  }

  /** "Provokes an opportunity attack from Goblin", for the threatened cell's tooltip. */
  threatTitle(cell: Cell): string | null {
    return this.highlights().threatened.get(cellKey(cell.x, cell.y)) ?? null;
  }

  /** Disengage is offered: the selected character can move and afford it (2 AP). */
  get canAffordDisengage(): boolean {
    const selected = this.selected;
    return !!selected && !skipsRoundReason(selected) && !blockOf(selected.blocks, 'move') && !this.selectedDone
      && canAfford(this.selectedPlan, 'disengage', selected.maxAp, costsFor(selected, this.apCosts), selected.abilities);
  }

  /**
   * The prepared reaction ending the selected character's queue (3B.6, SPRINT_3B6 X7), or undefined. While it's
   * there, nothing more can be queued: the grid ignores clicks and the action bar says so (undo removes it).
   */
  get selectedWatching(): AbilityDto | undefined {
    const selected = this.selected;
    return selected ? queuedPrepared(this.selectedPlan, selected.abilities) : undefined;
  }

  /** Nothing more can be queued for the selected character: its queue ends with a prepared reaction or an Escape. */
  get selectedDone(): boolean {
    return !!this.selected && queueEnded(this.selectedPlan, this.selected.abilities);
  }

  // ----- Escape (SPRINT_H2_2 E8) -----

  get hasEscapePlanned(): boolean {
    return queuedEscape(this.selectedPlan);
  }

  /** Why the selected character can't Escape after its queued moves, or null if it can. */
  get escapeBlocked(): string | null {
    const selected = this.selected;
    if (!selected || skipsRoundReason(selected)) return 'No one to plan for';
    if (this.selectedDone) return this.hasEscapePlanned ? 'Already escaping' : 'A prepared reaction ends the queue';
    const end = this.walk(selected, this.selectedPlan).position;
    if (!end || !isEdge(this.grid(), end)) return "Queue a move to the map's edge first (the dashed cells)";
    return canAfford(this.selectedPlan, 'escape', selected.maxAp, costsFor(selected, this.apCosts), selected.abilities)
      ? null : 'Not enough AP left';
  }

  get escapeTitle(): string {
    const cost = apCost('escape', this.selected ? costsFor(this.selected, this.apCosts) : this.apCosts);
    const what = `${cost} AP: leave the battle from the map's edge, after this tick's attacks. There's no coming back.`;
    return this.escapeBlocked && !this.hasEscapePlanned ? `${this.escapeBlocked}. ${what}` : what;
  }

  planEscape(): void {
    if (this.lockedIn || !this.selected || this.escapeBlocked) return;
    this.plan(this.selected, entry('escape'));
  }

  toggleDisengage(): void {
    if (this.lockedIn) return;
    this.disengageArmed = !this.disengageArmed && this.canAffordDisengage;
    if (this.disengageArmed && this.armedAbilityId) this.store.dispatch(new DisarmAbility());
  }

  isEnemyGhostTarget(cell: Cell): boolean {
    return this.highlights().enemyGhost.has(cellKey(cell.x, cell.y));
  }

  /** A cell one of your characters plans to move to (a move, or an ability that moves to a cell). */
  isGhostTarget(cell: Cell): boolean {
    return this.highlights().ghost.has(cellKey(cell.x, cell.y));
  }

  /** Queue step (1-based) of the selected character's move to this (free) cell, for the marker on the grid. */
  ghostStep(cell: Cell): number | null {
    return this.highlights().ghostSteps[cellKey(cell.x, cell.y)] ?? null;
  }

  /** The last queued action is a move to this cell (clicking it again undoes it). */
  private isLastMoveTarget(cell: Cell): boolean {
    const last = this.selectedPlan[this.selectedPlan.length - 1];
    return !!last && isMoveType(last.type) && last.targetCell?.x === cell.x && last.targetCell?.y === cell.y;
  }

  isTargeted(combatant: Combatant): boolean {
    return Object.values(this.myPlans).some(plan => plan.some(a =>
      (a.type === 'melee_attack' || a.type === 'ranged_attack' || a.type === 'ability')
      && (a.targetCombatantId === combatant.id || !!a.targetCombatantIds?.includes(combatant.id))));
  }

  /** 1-based pick number of a target chosen for the armed multi-target ability, or null. */
  pickNumber(combatant: Combatant): number | null {
    const i = this.pickedTargetIds.indexOf(combatant.id);
    return i === -1 ? null : i + 1;
  }

  // ----- Abilities (3B.3) -----

  /** Who an armed ability belongs to: the monster the GM is planning, or the character being planned for. */
  private get abilityUser(): Combatant | null {
    if (this.isGm) return this.combatants.find(c => c.id === this.gmSelectedEnemyId) ?? null;
    return this.selected;
  }

  private queueOf(combatant: Combatant): PlannedActionEntry[] {
    return this.isGm ? this.enemyQueue(combatant.id) : this.myPlans[combatant.id] ?? [];
  }

  /** The armed button's ability: one of the user's own, or a basic action. */
  get armedAbility(): AbilityDto | null {
    const user = this.abilityUser;
    if (!user || !this.armedAbilityId) return null;
    const costs = costsFor(user, this.apCosts);
    const options = isBasicAction(this.armedAbilityId) ? [...basicAttacks(costs), stabilizeAction(costs)] : user.abilities;
    return options.find(a => a.id === this.armedAbilityId) ?? null;
  }

  /** Cells within the armed ability's range of where the user's queued moves end (not for a move to a cell). */
  isInAbilityRange(cell: Cell): boolean {
    return this.highlights().abilityRange.has(cellKey(cell.x, cell.y));
  }

  /**
   * A free cell the armed move-to-cell ability (Dash) can go to: within its cells of where the
   * user's queued moves end (and the budget left, if it uses it). Shown in its own colour, since
   * Dash's cells come on top of the normal movement range.
   */
  isAbilityMoveTarget(cell: Cell): boolean {
    return this.highlights().abilityMove.has(cellKey(cell.x, cell.y));
  }

  /**
   * The expected path of the armed Charge to the hovered target: from where the user's queued
   * moves end toward it until in melee reach, capped like the server caps it. The real cell is
   * picked when the round resolves (the target may move, someone may block the way).
   */
  isChargePath(cell: Cell): boolean {
    return this.highlights().chargePath.has(cellKey(cell.x, cell.y));
  }

  /** A token the armed ability may be planned on (side and status; range is checked at resolution). */
  isAbilityTarget(combatant: Combatant): boolean {
    const ability = this.armedAbility;
    const user = this.abilityUser;
    return !!ability && !!user && canTargetWithAbility(user, combatant, ability);
  }

  /** "Power Strike: click an enemy (adjacent)", shown while an ability is armed. */
  get armedHint(): string {
    const ability = this.armedAbility;
    if (!ability) return '';
    const t = ability.targeting;
    const reach = t.range === UNLIMITED_RANGE ? 'in sight' : t.range === 1 ? 'adjacent' : `up to ${t.range} cells away`;
    const cancel = 'Esc or click the button again to cancel.';
    if (abilityTakesCell(ability) && ability.move) {
      const extra = ability.move.usesMovementBudget ? '' : ', on top of your normal movement';
      return `${ability.name}: click a highlighted cell up to ${ability.move.maxCells} away${extra}. ${cancel}`;
    }
    if (ability.move?.to === 'target') {
      const who = t.filter === 'enemy' ? 'an enemy' : t.filter === 'ally' ? 'an ally' : 'a target';
      return `${ability.name}: click ${who} up to ${t.range} cells away. You run next to them (path shown on hover) and act in the same tick; the run uses your movement. ${cancel}`;
    }
    if (t.kind === 'self') return `${ability.name}: click the grid or press Enter to queue it. ${cancel}`;
    if (!abilityTakesTargets(ability)) {
      const whom = t.filter === 'enemy' ? 'enemy' : t.filter === 'downed_ally' ? 'downed ally' : t.filter === 'ally' ? 'ally' : 'combatant';
      const hits = t.count ? `the nearest ${t.count} ${whom === 'ally' ? 'allies' : whom + 's'}` : `every ${whom}`;
      return `${ability.name} hits ${hits} ${reach} when it resolves (highlighted). Click the grid or press Enter to queue it. ${cancel}`;
    }
    const self = t.includeSelf ? ' or yourself' : '';
    if (ability.targeting.kind === 'combatants') {
      const many = t.filter === 'enemy' ? 'enemies' : t.filter === 'ally' ? 'allies' : 'targets';
      return `${ability.name}: click up to ${maxTargets(ability)} ${many}${self} (${reach} when it resolves), then Done or Enter. Click a picked one again to drop it. ${cancel}`;
    }
    const who = t.filter === 'enemy' ? 'an enemy' : t.filter === 'ally' ? 'an ally' : t.filter === 'downed_ally' ? 'a downed ally' : 'a target';
    return `${ability.name}: click ${who}${self} (${reach} when it resolves). ${cancel}`;
  }

  /**
   * The armed ability's confirm button: "Done (1/2)" while picking targets for a multi-target
   * ability, "Use Cleave" for one that finds its own targets; null when clicking a target is the
   * only way to queue it.
   */
  get armedConfirmLabel(): string | null {
    const ability = this.armedAbility;
    if (!ability || abilityTakesCell(ability)) return null;
    if (!abilityTakesTargets(ability)) return `Use ${ability.name}`;
    if (ability.targeting.kind === 'combatants') return `Done (${this.pickedTargetIds.length}/${maxTargets(ability)})`;
    return null;
  }

  get canConfirmArmed(): boolean {
    const ability = this.armedAbility;
    return !!ability && !abilityTakesCell(ability) && (!abilityTakesTargets(ability) || this.pickedTargetIds.length > 0);
  }

  /** Queues the armed ability as it stands: no targets (auto / self), or the targets picked so far. */
  confirmArmed(): void {
    const ability = this.armedAbility;
    const user = this.abilityUser;
    if (!ability || !user || !this.canConfirmArmed || this.isPlayingBack || (!this.isGm && this.lockedIn)) return;
    this.enqueueFor(user, abilityTakesTargets(ability)
      ? entry('ability', { abilityId: ability.id, targetCombatantIds: [...this.pickedTargetIds] })
      : entry('ability', { abilityId: ability.id }));
    this.store.dispatch(new DisarmAbility());
  }

  @HostListener('document:keydown.enter')
  onEnter(): void {
    if (this.armedAbilityId) this.confirmArmed();
  }

  /** Appends to the user's queue: the GM's monster or one of this player's characters. */
  private enqueueFor(user: Combatant, action: PlannedActionEntry): void {
    if (this.isGm) this.planEnemy(user, this.enemyQueue(user.id), action);
    else this.plan(user, action);
  }

  toggleAbility(abilityId: string): void {
    this.disengageArmed = false;
    // A prepared reaction (3B.6) takes no target: it's queued straight away, as the queue's last action.
    const user = this.selected;
    const ability = user?.abilities.find(a => a.id === abilityId);
    if (user && isPrepared(ability)) {
      if (this.armedAbilityId) this.store.dispatch(new DisarmAbility());
      this.plan(user, entry('ability', { abilityId }));
      return;
    }
    this.store.dispatch(this.armedAbilityId === abilityId ? new DisarmAbility() : new ArmAbility(abilityId));
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.disengageArmed = false;
    if (this.armedAbilityId) this.store.dispatch(new DisarmAbility());
  }

  /**
   * A click while an ability is armed (returns false when nothing is armed):
   *  - one that finds its own targets ("auto"): any click queues it;
   *  - a multi-target one ("combatants"): a legal target is picked (or dropped, if already picked),
   *    and the ability is queued once `count` are picked; a click on an empty cell cancels;
   *  - a single-target one: a legal target queues it; anywhere else cancels.
   * Ally targeting goes first, so clicking one of your own characters targets them rather than
   * switching who you plan for.
   */
  private useArmedAbility(user: Combatant, cell: Cell, enqueue: (action: PlannedActionEntry) => void): boolean {
    const ability = this.armedAbility;
    if (!ability) return false;
    if (abilityTakesCell(ability)) {
      if (this.isAbilityMoveTarget(cell)) enqueue(entry('ability', { abilityId: ability.id, targetCell: { x: cell.x, y: cell.y } }));
      this.store.dispatch(new DisarmAbility());
      return true;
    }
    if (!abilityTakesTargets(ability)) {
      enqueue(entry('ability', { abilityId: ability.id }));
      this.store.dispatch(new DisarmAbility());
      return true;
    }

    const target = this.tokenAt(cell);
    const legal = !!target && canTargetWithAbility(user, target, ability);
    if (ability.targeting.kind === 'combatants') {
      if (!target) {
        this.store.dispatch(new DisarmAbility());
      } else if (legal) {
        const picked = this.pickedTargetIds.includes(target.id)
          ? this.pickedTargetIds.filter(id => id !== target.id)
          : [...this.pickedTargetIds, target.id];
        if (picked.length >= maxTargets(ability)) {
          enqueue(entry('ability', { abilityId: ability.id, targetCombatantIds: picked }));
          this.store.dispatch(new DisarmAbility());
        } else {
          this.pickedTargetIds = picked;
        }
      }
      return true;
    }

    if (legal) enqueue(armedEntry(ability, target!.id));
    this.store.dispatch(new DisarmAbility());
    return true;
  }

  // ----- Information sharing (3C PR 3, SPRINT_3C S2, S4, S5) -----

  /** Last known enemy positions, drawn as dashed ghosts while planning (fogged playback draws its own). */
  get intelGhosts(): IntelDto[] {
    return this.isPlayingBack ? [] : this.intelS() ?? [];
  }

  /** "Goblin — last seen round 3" / "Goblin — reported by Kestrel, round 3", and whether it can be attacked. */
  intelTitle(ghost: IntelDto): string {
    const when = ghost.source === 'reported'
      ? `reported by ${ghost.reporterName ?? 'an ally'}, round ${ghost.round}`
      : `last seen round ${ghost.round}`;
    return `${ghost.name} — ${when}. ` + (ghost.targetable
      ? 'Click to attack where it was: it may have moved.'
      : 'Too old to target.');
  }

  /**
   * A click on a ghost the planner may target (S5): the armed basic attack, or else melee if the queued moves end next to
   * its cell and a ranged attack if not.
   */
  onIntelClick(ghost: IntelDto): void {
    const me = this.selected;
    if (this.isPlayingBack || this.lockedIn || this.isGm || !me || !ghost.targetable) return;
    const from = this.walk(me, this.selectedPlan).position;
    const melee = !!from && inMeleeReach(this.grid(), from, ghost.cell, MELEE_REACH);
    const armed = isBasicAttack(this.armedAbilityId) ? this.armedAbilityId : null;
    this.plan(me, entry(armed ?? (melee ? 'melee_attack' : 'ranged_attack'), { targetCombatantId: ghost.combatantId }));
    if (armed) this.store.dispatch(new DisarmAbility());
  }

  /** "Goblin was last seen at (12, 8): it may have moved" for a queued attack on a ghost. */
  get intelWarning(): string | null {
    if (this.lockedIn) return null;
    const ghosts = this.intelS() ?? [];
    const target = this.selectedPlan
      .map(a => ghosts.find(g => g.combatantId === a.targetCombatantId))
      .find(g => !!g);
    return target
      ? `${target.name} was ${target.source === 'reported' ? 'reported' : 'last seen'} at (${target.cell.x}, ${target.cell.y}): it may have moved`
      : null;
  }

  /** The encounter uses Call Outs (the server lists `call_out` in the AP costs only then). */
  get callOutAllowed(): boolean {
    return callOutAllowed(this.apCosts);
  }

  get canAffordCallOut(): boolean {
    const selected = this.selected;
    return !!selected && this.callOutAllowed && !skipsRoundReason(selected) && !this.selectedDone
      && canAfford(this.selectedPlan, 'call_out', selected.maxAp, costsFor(selected, this.apCosts), selected.abilities);
  }

  get hasCallOutPlanned(): boolean {
    return this.selectedPlan.some(a => a.type === 'call_out');
  }

  /** Queues a Call Out (1 AP): what this character sees after that tick's movement is reported to every ally. */
  planCallOut(): void {
    const selected = this.selected;
    if (this.lockedIn || !selected || !this.callOutAllowed) return;
    this.plan(selected, entry('call_out'));
  }

  get hasDefendPlanned(): boolean {
    return this.selectedPlan.some(a => a.type === 'defend');
  }

  get plannedActionSummary(): string {
    const abilities = this.selected?.abilities ?? [];
    return describeQueue(this.selectedPlan,
      id => this.combatants.find(c => c.id === id)?.characterName ?? this.intelS()?.find(g => g.combatantId === id)?.name,
      id => abilities.find(a => a.id === id)?.name);
  }

  /** AP the selected character's queue costs. */
  get apUsed(): number {
    return apSpent(this.selectedPlan, this.selectedApCosts, this.selected?.abilities ?? []);
  }

  get maxAp(): number {
    return this.selected?.maxAp ?? 0;
  }

  get canAffordDefend(): boolean {
    const selected = this.selected;
    return !!selected && !skipsRoundReason(selected) && !this.selectedDone
      && canAfford(this.selectedPlan, 'defend', selected.maxAp, costsFor(selected, this.apCosts), selected.abilities);
  }

  /** Movement points the selected character has left this round (3M PR 5: a step costs the terrain it enters). */
  get moveCellsLeft(): number {
    const selected = this.selected;
    if (!selected) return 0;
    return Math.max(0, selected.movementRange - this.walk(selected, this.selectedPlan).cells);
  }

  /** Whether the planner's queued moves end next to (or on top of) the target: Stabilize's reach. */
  private endsNextTo(planner: Combatant, queue: PlannedActionEntry[], target: Combatant): boolean {
    const from = this.walk(planner, queue).position;
    const targetPos = this.positions[target.id];
    return !!from && !!targetPos && inMeleeReach(this.grid(), from, targetPos, MELEE_REACH); // not across a cliff (3M PR 6)
  }

  /** Downed allies of the party (3B.5), for the stabilize hint in the action bar. */
  get downedAllies(): Combatant[] {
    return this.combatants.filter(c => c.combatantType === 'player' && c.status === 'downed');
  }

  /**
   * Melee if the target is within melee reach of where the planner's queued moves end (heights count: not across a
   * cliff, 3M PR 6), otherwise ranged.
   */
  private attackTypeAgainst(planner: Combatant, queue: PlannedActionEntry[], target: Combatant): string {
    const from = this.walk(planner, queue).position;
    const targetPos = this.positions[target.id];
    return from && targetPos && inMeleeReach(this.grid(), from, targetPos, MELEE_REACH) ? 'melee_attack' : 'ranged_attack';
  }

  // ----- Interaction -----

  onCellClick(cell: Cell): void {
    if (this.isPlayingBack) return;
    // A wall, deep water or a chasm takes no clicks (3M.2, PR 5): nothing stands there and nothing can go there.
    if (blocksMovement(this.grid(), cell)) return;

    // GM enemy planning mode: each click appends to the selected monster's queue.
    if (this.isGm && this.gmSelectedEnemyId) {
      const enemy = this.combatants.find(c => c.id === this.gmSelectedEnemyId);
      if (!enemy) return;
      const queue = this.enemyQueue(enemy.id);
      if (this.useArmedAbility(enemy, cell, action => this.planEnemy(enemy, queue, action))) return;
      const targetCombatant = this.tokenAt(cell);

      let action: PlannedActionEntry | null = null;
      // Anyone not dead can be attacked: a downed or stable target is finished off by a hit (3B.5).
      if (targetCombatant && targetCombatant.id !== enemy.id && targetCombatant.status !== 'dead') {
        action = entry(this.attackTypeAgainst(enemy, queue, targetCombatant), { targetCombatantId: targetCombatant.id });
      } else if (this.isInRange(cell)) {
        action = entry('move', { targetCell: { x: cell.x, y: cell.y } });
      }
      if (action) this.planEnemy(enemy, queue, action);
      return;
    }

    // Normal player mode
    if (this.lockedIn) return;

    const me = this.selected;
    if (me && this.useArmedAbility(me, cell, action => this.plan(me, action))) return;

    const targetCombatant = this.tokenAt(cell);

    // A downed ally: stabilize them, if the selected character's queued moves end next to them (3B.5).
    if (targetCombatant && targetCombatant.status === 'downed' && targetCombatant.combatantType === 'player') {
      if (me && me.id !== targetCombatant.id && this.endsNextTo(me, this.selectedPlan, targetCombatant))
        this.plan(me, entry('stabilize', { targetCombatantId: targetCombatant.id }));
      return;
    }

    // Clicking one of your own characters picks who you're planning for.
    if (targetCombatant && this.isMine(targetCombatant)) {
      if (!targetCombatant.isDefeated) this.store.dispatch(new SelectMyCombatant(targetCombatant.id));
      return;
    }

    const myCombatant = this.selected;
    if (!myCombatant) return;

    const queue = this.selectedPlan;
    if (targetCombatant && targetCombatant.status !== 'dead') {
      const type = this.attackTypeAgainst(myCombatant, queue, targetCombatant);
      this.plan(myCombatant, entry(type, { targetCombatantId: targetCombatant.id }));
    } else if (!targetCombatant && this.isLastMoveTarget(cell)) {
      this.undoLast();
    } else if (this.isInRange(cell)) {
      this.plan(myCombatant, entry(this.disengageArmed ? 'disengage' : 'move', { targetCell: { x: cell.x, y: cell.y } }));
      this.disengageArmed = false;
    }
  }

  /**
   * Whether the combatant's conditions allow the action this round (3B.4 PR 3, mirrors PlanValidator): nothing
   * while it skips the round (Stunned), no moves while Rooted.
   */
  private conditionsAllow(combatant: Combatant, action: PlannedActionEntry): boolean {
    if (skipsRoundReason(combatant)) return false;
    return !(blockOf(combatant.blocks, 'move') && entryMoves(action, combatant.abilities));
  }

  /** Appends an action to the character's queue if its AP allows, and sends the whole queue. */
  private plan(combatant: Combatant, action: PlannedActionEntry): void {
    const queue = this.myPlans[combatant.id] ?? [];
    if (!this.conditionsAllow(combatant, action) || queueEnded(queue, combatant.abilities)) return;
    if (!canAffordEntry(queue, action, combatant.maxAp, costsFor(combatant, this.apCosts), combatant.abilities)) return;
    this.setPlan(combatant, [...queue, action]);
  }

  /** Appends an action to a monster's queue (GM planning) if its AP allows, and sends it. */
  private planEnemy(enemy: Combatant, queue: PlannedActionEntry[], action: PlannedActionEntry): void {
    if (!this.conditionsAllow(enemy, action) || queueEnded(queue, enemy.abilities)) return;
    if (!canAffordEntry(queue, action, enemy.maxAp, costsFor(enemy, this.apCosts), enemy.abilities)) return;
    const next = [...queue, action];
    this.store.dispatch(new GmSetEnemyPlan(enemy.id, next));
    this.hub.planEnemyAction(this.joinCode, enemy.id, { actions: next });
    // Done with this monster once it can't afford even the cheapest action (basic or ability).
    const cheapest = Math.min(
      ...Object.keys(this.apCosts).map(t => apCost(t, costsFor(enemy, this.apCosts))),
      ...enemy.abilities.filter(a => !(enemy.cooldowns[a.id] > 0)).map(a => a.apCost));
    if (apSpent(next, costsFor(enemy, this.apCosts), enemy.abilities) + cheapest > enemy.maxAp || queueEnded(next, enemy.abilities))
      this.store.dispatch(new GmSelectEnemy(null));
  }

  /** Stores and sends a character's queue; an empty queue clears the plan on the server too. */
  private setPlan(combatant: Combatant, queue: PlannedActionEntry[]): void {
    this.store.dispatch(new SetMyPlannedAction(combatant.id, queue));
    this.hub.planAction(this.joinCode, { actions: queue }, combatant.id);
  }

  planDefend(): void {
    const selected = this.selected;
    if (this.lockedIn || !selected) return;
    this.plan(selected, entry('defend'));
  }

  /** Drops the last queued action of the selected character. */
  undoLast(): void {
    const selected = this.selected;
    if (this.lockedIn || !selected || this.selectedPlan.length === 0) return;
    this.setPlan(selected, this.selectedPlan.slice(0, -1));
  }

  /** Clears the selected character's whole queue. */
  clearPlan(): void {
    const selected = this.selected;
    if (this.lockedIn || !selected || this.selectedPlan.length === 0) return;
    this.setPlan(selected, []);
  }

  onLockIn(): void {
    if (!this.canLockIn) return;
    this.lockedIn = true;
    this.disengageArmed = false;
    if (this.armedAbilityId) this.store.dispatch(new DisarmAbility());
    this.hub.lockIn(this.joinCode);
  }

  onForceResolve(): void {
    this.hub.forceResolve(this.joinCode);
  }

  /** ⏹ End encounter (GM, SPRINT_H2_1 P5): abandons the battle after a confirm; nothing is written back. */
  onAbandon(): void {
    if (!window.confirm('End this encounter? It won\'t count: nobody keeps the HP or injuries from it.')) return;
    this.hub.abandonEncounter(this.joinCode);
  }
}
