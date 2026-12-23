/**
 * The session this tab is in, kept in `sessionStorage` next to the JWT (H2.1, SPRINT_H2_1 R7) so a page reload can rejoin
 * it. Saved on joining (JoinSession, the GM's connect, a Quick Battle) and cleared on Leave, Return to lobby and logout.
 */
export interface SavedSession {
  joinCode: string;
  /** Set when the session is a Quick Battle: with no battle left to rejoin, there's nothing to go back to. */
  quickBattlePresetId: string | null;
}

export const SAVED_SESSION_KEY = 'rpg.session';

export function saveSession(session: SavedSession): void {
  sessionStorage.setItem(SAVED_SESSION_KEY, JSON.stringify(session));
}

export function loadSession(): SavedSession | null {
  try {
    const saved = JSON.parse(sessionStorage.getItem(SAVED_SESSION_KEY) ?? 'null') as SavedSession | null;
    return saved && typeof saved.joinCode === 'string' && saved.joinCode
      ? { joinCode: saved.joinCode, quickBattlePresetId: saved.quickBattlePresetId ?? null }
      : null;
  } catch {
    return null;
  }
}

export function clearSession(): void {
  sessionStorage.removeItem(SAVED_SESSION_KEY);
}
