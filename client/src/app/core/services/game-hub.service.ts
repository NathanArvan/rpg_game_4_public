import { Inject, Injectable, InjectionToken, NgZone, inject } from '@angular/core';
import { HubConnection, HubConnectionBuilder, HubConnectionState } from '@microsoft/signalr';
import { Store } from '@ngxs/store';
import { PlayerPresenceChanged } from '../../state/session/session.actions';
import {
  AllLockedIn,
  ClearMyPlannedAction,
  CombatantDefeated,
  EncounterEnded,
  EncounterStarted,
  MonsterAdded,
  PlayerLockedIn,
  PlanningPhaseStarted,
  RestoreEncounter,
} from '../../state/encounter/encounter.actions';
import { clearSession, loadSession } from '../../state/session/saved-session';
import { MapInitialized } from '../../state/map/map.actions';
import { AddFeedBatch } from '../../state/feed/feed.actions';
import { BATTLE_START_LINE } from '../../features/encounter/feed/feed-format';
import { AuthService } from './auth.service';
import { ResolutionPlaybackService } from './resolution-playback.service';
import {
  ActionRejectedPayload,
  AllLockedInPayload,
  CombatantDefeatedPayload,
  EncounterEndedPayload,
  EncounterStartedPayload,
  HubEvents,
  MonsterAddedPayload,
  PlannedActionArray,
  PlayerLockedInPayload,
  PlayerPresenceChangedPayload,
  PlanningPhaseStartedPayload,
  QuickBattlePresetDto,
  QuickBattleStartedResult,
  RejoinSessionResult,
  ResolutionPayload,
} from '../../contracts/hub-contracts.generated';

/** How allies share sight in a fogged encounter (3C PR 3, SPRINT_3C S1). */
export type IntelSharing = 'shared' | 'callout';

/** A server → client event name (`HubEvents.Events`). */
export type HubEventName = keyof typeof HubEvents.Events;

/**
 * When each broadcast takes effect relative to a resolution playing back:
 *  - `now`: applied as it arrives, even mid-playback (presence, a new encounter, a rejected plan);
 *  - `after_playback`: held until the current playback (and anything queued before it) ends, so the
 *    screen doesn't jump to the next round, a defeat or the result mid-animation;
 *  - `starts_playback`: handed to ResolutionPlaybackService, which queues it behind a running playback.
 * Every broadcast must be listed (the type requires it): a new one needs a decision here, and the
 * spec pins the whole table.
 */
export const BROADCAST_TIMING: Readonly<Record<HubEventName, 'now' | 'after_playback' | 'starts_playback'>> = {
  PlayerPresenceChanged: 'now',
  EncounterStarted: 'now',
  ActionRejected: 'now',
  ResolutionCompleted: 'starts_playback',
  PlanningPhaseStarted: 'after_playback',
  PlayerLockedIn: 'after_playback',
  AllLockedIn: 'after_playback',
  CombatantDefeated: 'after_playback',
  EncounterEnded: 'after_playback',
  MonsterAdded: 'after_playback',
};

/** Builds the SignalR connection. A token so specs can hand the service a fake connection. */
export const HUB_CONNECTION_FACTORY = new InjectionToken<() => HubConnection>('HUB_CONNECTION_FACTORY', {
  providedIn: 'root',
  factory: () => {
    const auth = inject(AuthService);
    return () => new HubConnectionBuilder()
      .withUrl('/hubs/game', { accessTokenFactory: () => auth.getToken() })
      .withAutomaticReconnect()
      .build();
  },
});

@Injectable({ providedIn: 'root' })
export class GameHubService {
  private connection: HubConnection;

  constructor(
    private store: Store,
    private ngZone: NgZone,
    private playback: ResolutionPlaybackService,
    @Inject(HUB_CONNECTION_FACTORY) createConnection: () => HubConnection,
  ) {
    this.connection = createConnection();

    this.on('PlayerPresenceChanged', (payload: PlayerPresenceChangedPayload) =>
      this.store.dispatch(new PlayerPresenceChanged(payload)));

    this.on('EncounterStarted', (payload: EncounterStartedPayload) => {
      this.store.dispatch(new EncounterStarted(payload.encounterId, payload.combatants));
      this.store.dispatch(new AddFeedBatch([BATTLE_START_LINE]));
      if (payload.map) {
        this.store.dispatch(new MapInitialized(
          payload.encounterId,
          payload.map.gridWidth,
          payload.map.gridHeight,
          payload.map.positions,
          {
            mapId: payload.map.mapId, mapName: payload.map.mapName, terrain: payload.map.terrain,
            terrainTypes: payload.map.terrainTypes, leyPoints: payload.map.leyPoints, heights: payload.map.heights,
            aspects: payload.map.aspects, fogOfWar: payload.fogOfWar ?? false,
          },
        ));
      }
    });

    this.on('PlanningPhaseStarted', (payload: PlanningPhaseStartedPayload) =>
      this.store.dispatch(new PlanningPhaseStarted(
        payload.roundNumber,
        payload.planningTimerDurationSeconds,
        payload.combatants,
        payload.apCosts,
        payload.intel ?? [],
        payload.staminaRules ?? null,
      )));

    this.on('PlayerLockedIn', (payload: PlayerLockedInPayload) =>
      this.store.dispatch(new PlayerLockedIn(payload.characterName)));

    this.on('AllLockedIn', (_payload: AllLockedInPayload) => this.store.dispatch(new AllLockedIn()));

    // Updates the store (HP, positions) and plays the round back tick by tick, feed included.
    this.on('ResolutionCompleted', (payload: ResolutionPayload) => this.playback.receiveResolution(payload));

    // Surface it in the feed so a rejected plan (e.g. over the AP budget) isn't silent.
    this.on('ActionRejected', (payload: ActionRejectedPayload) =>
      this.store.dispatch(new AddFeedBatch([`⚠ ${payload.reason}`])));

    this.on('CombatantDefeated', (payload: CombatantDefeatedPayload) =>
      this.store.dispatch(new CombatantDefeated(payload.combatantId)));

    this.on('EncounterEnded', (payload: EncounterEndedPayload) => {
      this.store.dispatch(new EncounterEnded(payload.winningSide, payload.finalRoundNumber, payload.results ?? []));
      this.store.dispatch(new AddFeedBatch([payload.winningSide === 'abandoned' // the GM ended it (SPRINT_H2_1 P5)
        ? `— Battle abandoned in round ${payload.finalRoundNumber} —`
        : `— Encounter over after round ${payload.finalRoundNumber}: ${
          payload.winningSide === 'party' ? 'the party wins' : payload.winningSide === 'enemy' ? 'the enemies win'
            : payload.winningSide === 'retreat' ? 'the party got away' : 'draw'
        } —`]));
    });

    this.on('MonsterAdded', (payload: MonsterAddedPayload) => this.store.dispatch(new MonsterAdded(payload)));

    this.connection.onclose((err) => console.error('[hub] connection closed:', err));
    this.connection.onreconnecting((err) => console.warn('[hub] reconnecting:', err));
    // A reconnect is a new connection, in none of the session's SignalR groups: without rejoining, it would silently stop
    // receiving broadcasts (SPRINT_H2_1 R7).
    this.connection.onreconnected((id) => {
      console.log('[hub] reconnected, connectionId:', id);
      this.ngZone.run(() => void this.restoreSession());
    });
  }

  /**
   * Back into the session this tab was in (H2.1, SPRINT_H2_1 R5–R7), after a page reload (with a token) or a reconnect:
   * connects, calls RejoinSession and restores the screen from its snapshot in one {@link RestoreEncounter}. A Quick Battle
   * with no battle left, or a session the server refuses, is forgotten. Resolves to whether there was a session to restore.
   */
  async restoreSession(): Promise<boolean> {
    const saved = loadSession();
    if (!saved) return false;
    let result: RejoinSessionResult;
    try {
      await this.connect();
      result = await this.connection.invoke<RejoinSessionResult>(HubEvents.Methods.RejoinSession, saved.joinCode);
    } catch (e) {
      console.warn('[hub] rejoin failed:', hubErrorMessage(e));
      if (`${(e as { message?: string } | null)?.message ?? ''}`.includes('HubException')) clearSession(); // refused: forget it
      return false;
    }
    if (!result.encounter && saved.quickBattlePresetId) {
      clearSession(); // the Quick Battle is over: nothing to go back to
      return false;
    }
    this.store.dispatch(new RestoreEncounter(result));
    return true;
  }

  /**
   * Registers the handler for one broadcast, applied inside Angular's zone at the time its entry in
   * {@link BROADCAST_TIMING} says: at once, or once the current playback has finished.
   */
  private on<T>(event: HubEventName, apply: (payload: T) => void): void {
    this.connection.on(HubEvents.Events[event], (payload: T) => {
      console.log(`[hub] ${event} received:`, payload);
      this.ngZone.run(() => {
        if (BROADCAST_TIMING[event] === 'after_playback') this.playback.afterPlayback(() => apply(payload));
        else apply(payload);
      });
    });
  }

  isConnected(): boolean {
    return this.connection.state === HubConnectionState.Connected;
  }

  async connect(): Promise<void> {
    console.log('[hub] connect() called, state:', this.connection.state);
    if (this.connection.state === HubConnectionState.Disconnected) {
      await this.connection.start();
      console.log('[hub] connection started, state:', this.connection.state);
    }
  }

  async joinSession(joinCode: string, displayName: string, characterId: string | null): Promise<void> {
    await this.connection.invoke(HubEvents.Methods.JoinSession, joinCode, displayName, characterId);
  }

  /**
   * `mapId`: a map file's id (3M.2), or null for a blank 20×20 map. `fogOfWar` (3C): each player sees only what their
   * character sees. `intelSharing` (3C PR 3, with fog): `'shared'` (allies see what any of them sees) or `'callout'` (each
   * sees through their own characters, plus what allies Call Out).
   */
  async startEncounter(
    joinCode: string,
    mapId: string | null = null,
    fogOfWar = false,
    intelSharing: IntelSharing = 'shared',
  ): Promise<void> {
    await this.connection.invoke(HubEvents.Methods.StartEncounter, joinCode, mapId, fogOfWar, intelSharing);
  }

  /** @param combatantId which of your characters this is for (null if you control only one) */
  async planAction(joinCode: string, action: PlannedActionArray, combatantId: string | null): Promise<void> {
    await this.connection.invoke(HubEvents.Methods.PlanAction, joinCode, action, combatantId);
  }

  async getQuickBattlePresets(): Promise<QuickBattlePresetDto[]> {
    return await this.connection.invoke<QuickBattlePresetDto[]>(HubEvents.Methods.GetQuickBattlePresets);
  }

  async startQuickBattle(presetId: string, staminaRules: boolean): Promise<QuickBattleStartedResult> {
    return await this.connection.invoke<QuickBattleStartedResult>(HubEvents.Methods.StartQuickBattle, presetId, staminaRules);
  }

  async lockIn(joinCode: string): Promise<void> {
    await this.connection.invoke(HubEvents.Methods.LockIn, joinCode);
  }

  async forceResolve(joinCode: string): Promise<void> {
    await this.connection.invoke(HubEvents.Methods.ForceResolve, joinCode);
  }

  /** @param profileId combat profile preset; null means the server's default enemy profile. */
  /** @param hidden stage it Hidden from the party (3C PR 4; fogged encounters only). */
  async addMonster(joinCode: string, name: string, isAiControlled: boolean, profileId: string | null = null, hidden = false): Promise<void> {
    await this.connection.invoke(HubEvents.Methods.AddMonster, joinCode, name, isAiControlled, profileId, hidden);
  }

  async planEnemyAction(joinCode: string, combatantId: string, action: PlannedActionArray): Promise<void> {
    await this.connection.invoke(HubEvents.Methods.PlanEnemyAction, joinCode, combatantId, action);
  }

  async lockInEnemies(joinCode: string): Promise<void> {
    await this.connection.invoke(HubEvents.Methods.LockInEnemies, joinCode);
  }

  /** ⏹ End encounter (GM only, H2.1 SPRINT_H2_1 P5): the battle is abandoned and nothing is written back. */
  async abandonEncounter(joinCode: string): Promise<void> {
    await this.connection.invoke(HubEvents.Methods.AbandonEncounter, joinCode);
  }
}

/**
 * The server's own words from a failed hub call. SignalR wraps a HubException's message as "An unexpected error occurred
 * invoking 'X' on the server. HubException: <message>"; this keeps just the message.
 */
export function hubErrorMessage(e: unknown): string {
  const raw = (e as { message?: string } | null)?.message ?? 'Unknown error';
  const marker = 'HubException: ';
  const at = raw.indexOf(marker);
  return at >= 0 ? raw.slice(at + marker.length) : raw;
}
