import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideStore, Store } from '@ngxs/store';
import { of } from 'rxjs';
import { GmFlowComponent } from './gm-flow.component';
import { GameHubService } from '../../../core/services/game-hub.service';
import { CampaignService } from '../../../core/services/campaign.service';
import { CombatProfileService } from '../../../core/services/combat-profile.service';
import { MapCatalogService } from '../../../core/services/map-catalog.service';
import { SessionState } from '../../../state/session/session.state';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { SetGmSession } from '../../../state/session/session.actions';

describe('GmFlowComponent: map picker (3M.2)', () => {
  let fixture: ComponentFixture<GmFlowComponent>;
  let hub: jasmine.SpyObj<GameHubService>;

  beforeEach(async () => {
    hub = jasmine.createSpyObj<GameHubService>('GameHubService', ['startEncounter', 'isConnected']);
    hub.startEncounter.and.resolveTo();
    hub.isConnected.and.returnValue(true);
    await TestBed.configureTestingModule({
      imports: [GmFlowComponent],
      providers: [
        provideStore([SessionState, EncounterState]),
        { provide: GameHubService, useValue: hub },
        { provide: CampaignService, useValue: {} },
        { provide: CombatProfileService, useValue: { getProfiles: () => of([]) } },
        { provide: MapCatalogService, useValue: { getMaps: () => of([
          { id: 'farmstead', name: 'Farmstead', description: 'A farm', width: 24, height: 20 },
        ]) } },
      ],
    }).compileComponents();
    TestBed.inject(Store).dispatch(new SetGmSession('camp', 'sess', 'ABC123'));
    fixture = TestBed.createComponent(GmFlowComponent);
    fixture.componentInstance.playerCount = 1;
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  });

  const select = () => fixture.nativeElement.querySelector('select.map-select') as HTMLSelectElement;

  it('offers the blank field first, then the map files with their size', () => {
    const options = Array.from(select().options).map(o => o.textContent!.trim());
    expect(options).toEqual(['Blank field (20×20)', 'Farmstead (24×20)']);
  });

  it('starts on a blank map by default', async () => {
    await fixture.componentInstance.startEncounter();
    expect(hub.startEncounter).toHaveBeenCalledWith('ABC123', null, true, 'shared');
  });

  it('starts on the picked map', async () => {
    select().value = select().options[1].value;
    select().dispatchEvent(new Event('change'));
    fixture.detectChanges();
    await fixture.componentInstance.startEncounter();
    expect(hub.startEncounter).toHaveBeenCalledWith('ABC123', 'farmstead', true, 'shared');
  });

  it('starts with fog of war by default, and without it when the box is unticked (3C PR 2)', async () => {
    await fixture.whenStable();
    const box = fixture.nativeElement.querySelector('[data-testid="gm-fog-of-war"]') as HTMLInputElement;
    expect(box.checked).toBeTrue();
    box.click();
    fixture.detectChanges();
    await fixture.componentInstance.startEncounter();
    expect(hub.startEncounter).toHaveBeenCalledWith('ABC123', null, false, 'shared');
    expect(fixture.nativeElement.querySelector('[data-testid="gm-intel-sharing"]')).toBeNull();
  });

  it('offers intel sharing with fog on, and starts a Call Out encounter when picked (3C PR 3)', async () => {
    await fixture.whenStable();
    fixture.detectChanges();
    const callout = fixture.nativeElement.querySelector('[data-testid="gm-intel-callout"]') as HTMLInputElement;
    expect((fixture.nativeElement.querySelector('[data-testid="gm-intel-shared"]') as HTMLInputElement)).toBeTruthy();
    callout.click();
    fixture.detectChanges();
    await fixture.whenStable();
    await fixture.componentInstance.startEncounter();
    expect(hub.startEncounter).toHaveBeenCalledWith('ABC123', null, true, 'callout');
  });
});
