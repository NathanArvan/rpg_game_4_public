import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideStore, Store } from '@ngxs/store';
import { of } from 'rxjs';
import { BattleReportService } from '../../../core/services/battle-report.service';
import { EncounterResultComponent } from './encounter-result.component';
import { EncounterState } from '../../../state/encounter/encounter.state';
import { FeedState } from '../../../state/feed/feed.state';
import { EncounterEnded, EncounterStarted } from '../../../state/encounter/encounter.actions';
import { QuickBattleService } from '../../../core/services/quick-battle.service';
import { SessionState } from '../../../state/session/session.state';
import { SetGmSession, SetQuickBattleSession } from '../../../state/session/session.actions';
import { loadSession } from '../../../state/session/saved-session';
import { makeBattleReport, makeCharacterResult } from '../../../testing/builders';

describe('EncounterResultComponent', () => {
  let component: EncounterResultComponent;
  let fixture: ComponentFixture<EncounterResultComponent>;
  let store: Store;
  let quickBattle: jasmine.SpyObj<QuickBattleService>;

  beforeEach(async () => {
    quickBattle = jasmine.createSpyObj<QuickBattleService>('QuickBattleService', ['start', 'leave']);
    quickBattle.start.and.resolveTo();
    await TestBed.configureTestingModule({
      imports: [EncounterResultComponent],
      providers: [
        provideStore([EncounterState, FeedState, SessionState]),
        { provide: QuickBattleService, useValue: quickBattle },
        provideRouter([]),
        { provide: BattleReportService, useValue: { get: (id: string) => of(makeBattleReport({ encounterId: id })) } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(EncounterResultComponent);
    component = fixture.componentInstance;
    store = TestBed.inject(Store);
    fixture.detectChanges();
  });

  it('renders nothing until the encounter ends', () => {
    expect(fixture.nativeElement.querySelector('.result-card')).toBeNull();
  });

  it('shows Victory to a player when the party wins', () => {
    store.dispatch(new EncounterEnded('party', 3));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.headline').textContent).toContain('Victory');
    expect(fixture.nativeElement.querySelector('.detail').textContent).toContain('round 3');
  });

  it('shows Defeat to a player when the enemies win', () => {
    store.dispatch(new EncounterEnded('enemy', 2));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.headline').textContent).toContain('Defeat');
  });

  it('shows the neutral wording to the GM', () => {
    component.isGm = true;
    store.dispatch(new EncounterEnded('enemy', 2));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.headline').textContent).toContain('Enemies win');
  });

  it('says the battle was abandoned when the GM ended it', () => {
    store.dispatch(new EncounterEnded('abandoned', 3));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.headline').textContent).toContain('Battle abandoned');
    expect(fixture.nativeElement.querySelector('.detail').textContent).toContain('nothing carries over');
    expect(fixture.nativeElement.querySelector('.result-card').classList).toContain('draw');
  });

  it('leaves the battle when returning to the lobby', () => {
    store.dispatch(new EncounterEnded('draw', 4));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.play-again-btn')).toBeNull(); // not a quick battle
    fixture.nativeElement.querySelector('.return-btn').click();
    expect(quickBattle.leave).toHaveBeenCalled();
  });

  it('offers Play again in a quick battle', () => {
    store.dispatch(new SetQuickBattleSession('c', 's', 'QB1234', 'training-dummy'));
    store.dispatch(new EncounterEnded('party', 2));
    fixture.detectChanges();
    fixture.nativeElement.querySelector('.play-again-btn').click();
    expect(quickBattle.start).toHaveBeenCalledWith('training-dummy');
  });

  it('lists each character\'s result, saying what an injury cost (SPRINT_H2_1 R3)', () => {
    store.dispatch(new EncounterEnded('party', 3, [
      makeCharacterResult({ name: 'Mira', hpAfter: 12, maxHp: 14 }),
      makeCharacterResult({ characterId: 'ch2', name: 'Bram', hpBefore: 21, hpAfter: 1, maxHp: 19, injuriesGained: 1, maxHpLost: 2 }),
    ]));
    fixture.detectChanges();
    const lines = [...fixture.nativeElement.querySelectorAll('.result')].map((li: HTMLElement) => li.textContent!.trim());
    expect(lines).toEqual(['Mira 12 / 14 HP', 'Bram 1 / 19 HP — injured (−2 max HP)']);
    expect(fixture.nativeElement.querySelector('.result.injured').textContent).toContain('Bram');
  });

  it('calls it a Retreat when the party got away, and says who was left behind (SPRINT_H2_2 E7)', () => {
    store.dispatch(new EncounterEnded('retreat', 4, [
      makeCharacterResult({ name: 'Mira', hpAfter: 5, maxHp: 14 }),
      makeCharacterResult({ characterId: 'ch2', name: 'Bram', hpAfter: 1, maxHp: 19, injuriesGained: 2, maxHpLost: 4, leftBehind: true }),
      makeCharacterResult({ characterId: 'ch3', name: 'Worn', hpAfter: 1, maxHp: 15, leftBehind: true }),
    ]));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.headline').textContent).toBe('Retreat');
    expect(fixture.nativeElement.querySelector('.detail').textContent).toBe('The party got away in round 4');
    const lines = [...fixture.nativeElement.querySelectorAll('.result')].map((li: HTMLElement) => li.textContent!.trim());
    expect(lines).toEqual(['Mira 5 / 14 HP', 'Bram 1 / 19 HP — left behind (−4 max HP)', 'Worn 1 / 15 HP — left behind']);
  });

  it('shows the battle\'s summary with a link to its report (H2.2b)', () => {
    store.dispatch([new EncounterStarted('enc-9', []), new EncounterEnded('party', 3)]);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('app-battle-summary .full-report').getAttribute('href')).toBe('/battles/enc-9');
  });

  it('lists nothing without characters (Quick Battle)', () => {
    store.dispatch(new EncounterEnded('party', 3));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.results')).toBeNull();
  });

  it('forgets the session on Return to lobby, so a reload doesn\'t go back in (SPRINT_H2_1 R7)', () => {
    store.dispatch(new SetGmSession('camp', 'sess', 'GM0001'));
    component.returnToLobby();
    expect(loadSession()).toBeNull();
    expect(quickBattle.leave).toHaveBeenCalled();
  });
});
