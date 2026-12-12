import { ComponentFixture, TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { RoundCaptureService } from '../../../core/ux/round-capture.service';
import { PREVIEW_FIELD } from '../../lab/scenes/preview-field.scene';
import { LabScene } from '../../lab/scenes/scene.model';
import { provideStore, Store } from '@ngxs/store';
import { QuickBattlePanelComponent } from './quick-battle-panel.component';
import { GameHubService } from '../../../core/services/game-hub.service';
import { QuickBattleService } from '../../../core/services/quick-battle.service';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { SessionState } from '../../../state/session/session.state';
import { SetQuickBattleSession } from '../../../state/session/session.actions';

describe('QuickBattlePanelComponent', () => {
  let fixture: ComponentFixture<QuickBattlePanelComponent>;
  const quickBattle = jasmine.createSpyObj<QuickBattleService>('QuickBattleService', ['start', 'leave']);
  const lastRound = signal<LabScene | null>(null);

  beforeEach(async () => {
    quickBattle.start.and.resolveTo();
    await TestBed.configureTestingModule({
      imports: [QuickBattlePanelComponent],
      providers: [
        provideStore([EncounterState, SessionState]),
        { provide: GameHubService, useValue: jasmine.createSpyObj('GameHubService', ['forceResolve']) },
        { provide: QuickBattleService, useValue: quickBattle },
        { provide: RoundCaptureService, useValue: { lastRound } },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(QuickBattlePanelComponent);
    fixture.detectChanges();
  });

  it('is hidden outside a quick battle', () => {
    expect(fixture.nativeElement.querySelector('.quick-battle-panel')).toBeNull();
  });

  it('restarts the same preset', async () => {
    TestBed.inject(Store).dispatch(new SetQuickBattleSession('c', 's', 'QB1234', 'ambush'));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.preset').textContent).toContain('ambush');

    await fixture.componentInstance.restart();
    expect(quickBattle.start).toHaveBeenCalledWith('ambush');
  });

  it('copies the last round as a Scene Lab scene (dev builds)', async () => {
    TestBed.inject(Store).dispatch(new SetQuickBattleSession('c', 's', 'QB1234', 'ambush'));
    fixture.detectChanges();
    const button = () => fixture.nativeElement.querySelector('[data-testid=copy-round]') as HTMLButtonElement;
    expect(button().disabled).toBeTrue();

    lastRound.set(PREVIEW_FIELD);
    fixture.detectChanges();
    expect(button().disabled).toBeFalse();
    const write = spyOn(navigator.clipboard, 'writeText').and.resolveTo();
    await fixture.componentInstance.copyRound();
    expect(JSON.parse(write.calls.mostRecent().args[0]).id).toBe('preview-field');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid=copy-status]').textContent).toContain('Copied round 3');
    lastRound.set(null);
  });
});
