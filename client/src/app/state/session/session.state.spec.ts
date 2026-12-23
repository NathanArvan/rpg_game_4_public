import { TestBed } from '@angular/core/testing';
import { provideStore, Store } from '@ngxs/store';
import { SessionState } from './session.state';
import { ForgetSession, JoinSession, LeaveQuickBattle, PlayerPresenceChanged, SetGmSession, SetQuickBattleSession } from './session.actions';
import { RestoreEncounter } from '../encounter/encounter.actions';
import { SAVED_SESSION_KEY, loadSession } from './saved-session';
import { makeRejoinResult } from '../../testing/builders';
import { ConnectedPlayer } from './session.model';

const makePlayer = (overrides: Partial<ConnectedPlayer> = {}): ConnectedPlayer => ({
  userId: 'u1',
  displayName: 'Frodo',
  characterId: 'ch1',
  isOnline: true,
  ...overrides,
});

describe('SessionState', () => {
  let store: Store;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideStore([SessionState])],
    });
    store = TestBed.inject(Store);
  });

  describe('PlayerPresenceChanged', () => {
    it('adds a new online player', () => {
      store.dispatch(new PlayerPresenceChanged(makePlayer({ userId: 'u1', isOnline: true })));

      const players = store.selectSnapshot(SessionState.connectedPlayers);
      expect(players.length).toBe(1);
      expect(players[0].userId).toBe('u1');
    });

    it('updates an existing player when they reconnect', () => {
      store.dispatch(new PlayerPresenceChanged(makePlayer({ userId: 'u1', displayName: 'Frodo' })));
      store.dispatch(new PlayerPresenceChanged(makePlayer({ userId: 'u1', displayName: 'Frodo Baggins' })));

      const players = store.selectSnapshot(SessionState.connectedPlayers);
      expect(players.length).toBe(1);
      expect(players[0].displayName).toBe('Frodo Baggins');
    });

    it('removes a player when they go offline', () => {
      store.dispatch(new PlayerPresenceChanged(makePlayer({ userId: 'u1', isOnline: true })));
      store.dispatch(new PlayerPresenceChanged(makePlayer({ userId: 'u1', isOnline: false })));

      const players = store.selectSnapshot(SessionState.connectedPlayers);
      expect(players.length).toBe(0);
    });

    it('keeps other players when one goes offline', () => {
      store.dispatch(new PlayerPresenceChanged(makePlayer({ userId: 'u1', isOnline: true })));
      store.dispatch(new PlayerPresenceChanged(makePlayer({ userId: 'u2', displayName: 'Samwise', isOnline: true })));
      store.dispatch(new PlayerPresenceChanged(makePlayer({ userId: 'u1', isOnline: false })));

      const players = store.selectSnapshot(SessionState.connectedPlayers);
      expect(players.length).toBe(1);
      expect(players[0].userId).toBe('u2');
    });

    it('sets status to connected', () => {
      store.dispatch(new PlayerPresenceChanged(makePlayer()));

      expect(store.selectSnapshot(SessionState.status)).toBe('connected');
    });
  });

  describe('SetGmSession', () => {
    it('sets isGm, campaignId, gameSessionId, and joinCode', () => {
      store.dispatch(new SetGmSession('camp-1', 'sess-1', 'ABC123'));

      const state = store.snapshot().session;
      expect(state.isGm).toBeTrue();
      expect(state.campaignId).toBe('camp-1');
      expect(state.gameSessionId).toBe('sess-1');
      expect(state.joinCode).toBe('ABC123');
    });
  });

  describe('the saved session (SPRINT_H2_1 R7)', () => {
    beforeEach(() => sessionStorage.removeItem(SAVED_SESSION_KEY));
    afterEach(() => sessionStorage.removeItem(SAVED_SESSION_KEY));

    it('is saved on joining, connecting as GM and starting a Quick Battle', () => {
      store.dispatch(new JoinSession('JOIN01', 'Ann', 'ch1'));
      expect(loadSession()).toEqual({ joinCode: 'JOIN01', quickBattlePresetId: null });
      store.dispatch(new SetGmSession('camp', 'sess', 'GM0001'));
      expect(loadSession()).toEqual({ joinCode: 'GM0001', quickBattlePresetId: null });
      store.dispatch(new SetQuickBattleSession('camp', 'sess', 'QB0001', 'skirmish'));
      expect(loadSession()).toEqual({ joinCode: 'QB0001', quickBattlePresetId: 'skirmish' });
    });

    it('is cleared on leaving a Quick Battle and on Return to lobby', () => {
      store.dispatch(new SetQuickBattleSession('camp', 'sess', 'QB0001', 'skirmish'));
      store.dispatch(new LeaveQuickBattle());
      expect(loadSession()).toBeNull();

      store.dispatch(new SetGmSession('camp', 'sess', 'GM0001'));
      store.dispatch(new ForgetSession());
      expect(loadSession()).toBeNull();
    });
  });

  describe('RestoreEncounter', () => {
    afterEach(() => sessionStorage.removeItem(SAVED_SESSION_KEY));

    it('puts the session back: who, the role, who is connected, and the Quick Battle preset', () => {
      const result = makeRejoinResult({ isGm: false, quickBattlePresetId: 'skirmish' });
      store.dispatch(new RestoreEncounter(result));

      const state = store.selectSnapshot(s => s.session);
      expect(state).toEqual(jasmine.objectContaining({
        campaignId: 'camp-1', gameSessionId: 'sess-1', joinCode: 'ABC123', isGm: false, status: 'connected',
        quickBattlePresetId: 'skirmish', connectedPlayers: result.players,
      }));
      expect(loadSession()).toEqual({ joinCode: 'ABC123', quickBattlePresetId: 'skirmish' });
    });

    it('restores a GM in their lobby when there is no battle', () => {
      store.dispatch(new RestoreEncounter(makeRejoinResult({ isGm: true, encounter: null })));
      expect(store.selectSnapshot(SessionState.isGm)).toBeTrue();
      expect(store.selectSnapshot(SessionState.joinCode)).toBe('ABC123');
    });
  });
});
