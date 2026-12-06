import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Store } from '@ngxs/store';
import { Observable, map } from 'rxjs';
import { GameHubService, IntelSharing } from '../../../core/services/game-hub.service';
import { CampaignService } from '../../../core/services/campaign.service';
import { CombatProfileService } from '../../../core/services/combat-profile.service';
import { MapCatalogService } from '../../../core/services/map-catalog.service';
import { CombatProfileDto, MapSummaryDto } from '../../../contracts/api-contracts.generated';
import { SetGmSession } from '../../../state/session/session.actions';
import { SessionState } from '../../../state/session/session.state';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { Combatant } from '../../../state/encounter/encounter.model';

@Component({
  selector: 'app-gm-flow',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './gm-flow.component.html',
  styleUrl: './gm-flow.component.scss'
})
export class GmFlowComponent {
  @Input() playerCount = 0;

  campaignName = '';
  gmCampaignId: string | null = null;
  gmJoinCode: string | null = null;
  gmGameSessionId: string | null = null;
  gmConnected = false;
  gmError = '';
  encounterError = '';
  newMonsterName = '';
  newMonsterAi = true;
  /** Stage the next monster Hidden from the party (3C PR 4); it only counts in a fogged encounter. */
  newMonsterHidden = false;
  /** Combat profile for the next monster; null until the profile list loads (server default). */
  newMonsterProfileId: string | null = null;
  monsters$: Observable<Combatant[]>;
  profiles$: Observable<CombatProfileDto[]>;
  /** Map files the encounter can be fought on (3M.2); null (the default) is a blank 20×20 map. */
  maps$: Observable<MapSummaryDto[]>;
  mapId: string | null = null;
  /**
   * Fog of war (3C, SPRINT_3C V5): each player sees only what their character sees, in planning and in playback.
   * On by default since resolution playback is filtered too (3C PR 2).
   */
  fogOfWar = true;
  /**
   * With fog (3C PR 3, SPRINT_3C S1): `shared`, every player sees what any party member sees; `callout`, each sees through
   * their own character, plus what allies report with a 📣 Call Out.
   */
  intelSharing: IntelSharing = 'shared';
  readonly mapLabel = MapCatalogService.label;

  constructor(
    private campaignService: CampaignService,
    private hub: GameHubService,
    private store: Store,
    combatProfiles: CombatProfileService,
    mapCatalog: MapCatalogService
  ) {
    this.maps$ = mapCatalog.getMaps();
    this.monsters$ = store.select(EncounterState.monsterCombatants);
    this.profiles$ = combatProfiles.getProfiles().pipe(map(p => CombatProfileService.forSide(p, 'enemy')));
    this.profiles$.subscribe({
      next: p => this.newMonsterProfileId ??= p[0]?.id ?? null,
      error: e => console.error('[gm-flow] failed to load combat profiles:', e),
    });

    // This component is destroyed while an encounter is on screen. When the GM returns to the
    // lobby afterwards, pick the session back up instead of starting over at "Create Campaign".
    const joinCode = store.selectSnapshot(SessionState.joinCode);
    if (store.selectSnapshot(SessionState.isGm) && joinCode) {
      this.gmCampaignId = store.selectSnapshot(SessionState.campaignId);
      this.gmGameSessionId = store.selectSnapshot(SessionState.gameSessionId);
      this.gmJoinCode = joinCode;
      this.gmConnected = hub.isConnected();
    }
  }

  createCampaign(): void {
    if (!this.campaignName) {
      this.gmError = 'Campaign name is required.';
      return;
    }
    this.gmError = '';
    this.campaignService.createCampaign(this.campaignName).subscribe({
      next: (res) => { this.gmCampaignId = res.id; },
      error: (e) => { this.gmError = 'Failed to create campaign: ' + (e?.message ?? 'Unknown error'); },
    });
  }

  startSession(): void {
    if (!this.gmCampaignId) return;
    this.gmError = '';
    this.campaignService.startSession(this.gmCampaignId).subscribe({
      next: (res) => {
        this.gmJoinCode = res.joinCode;
        this.gmGameSessionId = res.gameSessionId;
        this.store.dispatch(new SetGmSession(this.gmCampaignId!, res.gameSessionId, res.joinCode));
      },
      error: (e) => { this.gmError = 'Failed to start session: ' + (e?.message ?? 'Unknown error'); },
    });
  }

  async connectAsGm(): Promise<void> {
    if (!this.gmJoinCode) return;
    try {
      this.gmError = '';
      await this.hub.connect();
      await this.hub.joinSession(this.gmJoinCode, 'GM', null);
      this.gmConnected = true;
    } catch (e: any) {
      console.error('[gm connect] error:', e);
      this.gmError = 'Failed to connect: ' + (e?.message ?? 'Unknown error');
    }
  }

  async addMonster(): Promise<void> {
    const name = this.newMonsterName.trim();
    if (!name || !this.gmJoinCode) return;
    await this.hub.addMonster(this.gmJoinCode, name, this.newMonsterAi, this.newMonsterProfileId, this.newMonsterHidden);
    this.newMonsterName = '';
  }

  async startEncounter(): Promise<void> {
    if (!this.gmJoinCode) return;
    try {
      this.encounterError = '';
      await this.hub.startEncounter(this.gmJoinCode, this.mapId, this.fogOfWar, this.fogOfWar ? this.intelSharing : 'shared');
    } catch (e: any) {
      console.error('[startEncounter] error:', e);
      this.encounterError = 'Failed to start encounter: ' + (e?.message ?? 'Unknown error');
    }
  }
}
