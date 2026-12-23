import { Browser, expect, Locator, Page } from '@playwright/test';

/**
 * Small page-object helpers for driving the lobby and combat UI.
 * Each actor gets its own BrowserContext so auth (sessionStorage) and SignalR connections are isolated,
 * exactly like two people on two machines.
 */

/**
 * How fast rounds play back in the browser (the client's `rpg.playback.speedOverride`). Match the API's
 * `Playback__Speed` (docker-compose.e2e.yml: 4), or the client finishes early and waits for the server anyway.
 * `E2E_PLAYBACK_SPEED=1` watches rounds at normal speed.
 */
export const PLAYBACK_SPEED = Number(process.env.E2E_PLAYBACK_SPEED ?? 4);

export async function newActor(browser: Browser): Promise<Page> {
  const context = await browser.newContext();
  await context.addInitScript(speed => localStorage.setItem('rpg.playback.speedOverride', String(speed)), PLAYBACK_SPEED);
  const page = await context.newPage();
  page.on('pageerror', err => console.error(`[pageerror] ${err.message}`));
  await page.goto('/');
  await quickRegister(page);
  return page;
}

export async function quickRegister(page: Page): Promise<void> {
  await page.getByRole('button', { name: /Quick Register/ }).click();
  await expect(page.getByRole('button', { name: 'Logout' })).toBeVisible();
}

/** GM: create campaign → start session → connect. Returns the join code. */
export async function gmOpenSession(page: Page, campaignName: string): Promise<string> {
  await page.getByRole('button', { name: 'GM', exact: true }).click();
  await page.getByPlaceholder('Campaign name').fill(campaignName);
  await page.getByRole('button', { name: 'Create Campaign' }).click();
  await page.getByRole('button', { name: 'Start Session' }).click();

  const joinCodeBox = page.locator('.join-code');
  await expect(joinCodeBox).toHaveText(/^\s*[A-Z0-9]{6}\s*$/);
  const joinCode = (await joinCodeBox.innerText()).trim();

  await page.getByRole('button', { name: 'Connect to Session' }).click();
  await expect(page.getByPlaceholder('Monster name')).toBeVisible();
  return joinCode;
}

/** GM: stage a monster in the lobby. AI-controlled by default, like the checkbox. */
export async function gmAddMonster(page: Page, name: string, { ai = true }: { ai?: boolean } = {}): Promise<void> {
  await page.getByPlaceholder('Monster name').fill(name);
  await page.getByLabel(/AI controls this monster/).setChecked(ai);
  await page.getByRole('button', { name: /Add Monster/ }).click();
  await expect(page.locator('.monster-list .monster-name', { hasText: name })).toBeVisible();
}

/** Player: quick-create a character of a random class on /character, then return to the lobby. */
export async function playerCreateCharacter(page: Page): Promise<void> {
  await page.getByRole('link', { name: 'My Characters' }).click();
  await page.getByRole('button', { name: /Quick Create Random/ }).click();
  // The new character is listed as "<name> — <Class> 1" (H2.1)
  await expect(page.locator('.character-card').first()).toContainText(/ — \w+ 1/);
  await page.getByRole('link', { name: /Back to Lobby/ }).click();
}

/** Player: join with the (only) character. Returns the character name as shown in combat. */
export async function playerJoinSession(page: Page, joinCode: string, displayName: string): Promise<string> {
  await page.getByPlaceholder(/Join code/).fill(joinCode);
  await page.getByPlaceholder('Display name in session').fill(displayName);
  const characterSelect = page.locator('app-player-join select');
  const characterOption = characterSelect.locator('option').nth(1); // index 0 is the placeholder
  await expect(characterOption).toBeAttached();
  // Option text is "<name> — <Class> <level> (<hp>/<max> HP)" (H2.1)
  const characterName = (await characterOption.innerText()).replace(/\s*—.*$/, '').trim();
  await characterSelect.selectOption({ index: 1 });
  await page.getByRole('button', { name: 'Join Session' }).click();
  return characterName;
}

// ---- Combat helpers ----

export function cell(page: Page, x: number, y: number): Locator {
  return page.locator(`.grid .cell[data-x="${x}"][data-y="${y}"]`);
}

/** Tokens live in a layer above the cells (so they can glide), tagged with the cell they're on. */
export function tokenAt(page: Page, x: number, y: number): Locator {
  return page.locator(`.token-layer .token[data-x="${x}"][data-y="${y}"]`);
}

export function feedEntries(page: Page): Locator {
  return page.locator('app-feed .entry');
}

/**
 * How long a round's playback may run before the next planning phase opens (the server waits it out, at speed 1
 * without `Playback__Speed`).
 * Each attack plays on its own (about 3 s with its card), so a busy round can take most of a minute. Also used for
 * a feed line that arrives during playback.
 */
export const ROUND_PLAYBACK_TIMEOUT = 60_000;

/** @param timeout ms to wait. */
export async function expectPlanningRound(page: Page, round: number, timeout = ROUND_PLAYBACK_TIMEOUT): Promise<void> {
  await expect(page.locator('app-round-banner .phase')).toHaveText(new RegExp(`Planning\\s+.\\s+Round ${round}\\b`), { timeout });
}

/** Lobby (GM): tick or untick "Fog of war" before Start Encounter (3C; on by default since PR 2). */
export async function gmSetFog(page: Page, on: boolean): Promise<void> {
  await page.getByTestId('gm-fog-of-war').setChecked(on);
}

export async function playerLockIn(page: Page): Promise<void> {
  await page.getByRole('button', { name: 'Lock In', exact: true }).click();
  await expect(page.getByRole('button', { name: /Locked in/ })).toBeDisabled();
}

export async function gmLockInEnemies(page: Page): Promise<void> {
  await page.getByRole('button', { name: 'Lock In Enemies' }).click();
}

// ---- Quick Battle ----

/** Lobby: start a Quick Battle from a preset (by its menu name) and wait for round 1. */
export async function startQuickBattle(page: Page, presetName: string): Promise<void> {
  await page.getByLabel('Battle preset').selectOption({ label: presetName });
  await page.getByRole('button', { name: 'Start Quick Battle' }).click();
  await expect(page.locator('app-combat-layout')).toBeVisible();
  await expectPlanningRound(page, 1);
}

// ---- Map camera (3M.1) ----

/**
 * The map is a pan / zoom viewport: Playwright scrolls elements into view, but not through the camera's CSS
 * transform. On a map bigger than the screen, bring a cell into view first: Fit shows the whole map.
 */
export async function fitMap(page: Page): Promise<void> {
  await page.getByTestId('camera-fit').click();
}

/** Centres the camera on the character being planned for (◎, or the C key). */
export async function centerOnSelected(page: Page): Promise<void> {
  await page.getByTestId('camera-center').click();
}
