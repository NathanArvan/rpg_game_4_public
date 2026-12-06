import { expect, test } from '@playwright/test';
import {
  cell,
  expectPlanningRound,
  feedEntries,
  gmAddMonster,
  gmLockInEnemies,
  gmOpenSession,
  gmSetFog,
  newActor,
  playerCreateCharacter,
  playerJoinSession,
  playerLockIn,
  tokenAt,
} from './support/actors';

/**
 * Full Phase 3A loop with two real users (GM + player) in isolated browser contexts:
 * lobby → encounter → round 1 move → round 2 ranged attack, asserting both screens stay in sync.
 *
 * Spawn rules (EncounterService): players start on row 0, monsters on row 19, left to right.
 */
test('GM and player play two simultaneous rounds', async ({ browser }) => {
  const gm = await newActor(browser);
  const player = await newActor(browser);
  const displayName = `E2E Hero ${Date.now() % 10000}`;
  const monsterName = 'Goblin';
  let characterName = '';

  await test.step('lobby: GM opens a session and stages a monster; player joins', async () => {
    const joinCode = await gmOpenSession(gm, `E2E Campaign ${Date.now()}`);
    await gmAddMonster(gm, monsterName, { ai: false }); // this spec covers manual GM planning

    await playerCreateCharacter(player);
    characterName = await playerJoinSession(player, joinCode, displayName);

    // Presence broadcast reaches the GM over SignalR
    await expect(gm.locator('.players-section li', { hasText: displayName })).toBeVisible();
  });

  await test.step('GM starts the encounter; both screens enter round 1 planning', async () => {
    await gmSetFog(gm, false); // both screens see the whole board (fog of war has its own test)
    await gm.getByRole('button', { name: 'Start Encounter' }).click();
    for (const page of [gm, player]) {
      await expect(page.locator('app-combat-layout')).toBeVisible();
      await expectPlanningRound(page, 1);
      await expect(tokenAt(page, 0, 0)).toBeVisible(); // player
      await expect(tokenAt(page, 0, 19)).toBeVisible(); // monster
    }
    await expect(tokenAt(player, 0, 0)).toHaveClass(/my-token/);
  });

  await test.step('round 1: player plans a move, both sides lock in, move resolves everywhere', async () => {
    await cell(player, 3, 3).click();
    await expect(player.locator('.planned-action-display')).toContainText('Move');
    await playerLockIn(player);

    // GM sees the lock-in before committing enemies (they default to defend)
    await expect(gm.locator('app-encounter-tracker .lock-in-list')).toContainText(characterName);
    await gmLockInEnemies(gm);

    for (const page of [gm, player]) {
      await expect(feedEntries(page).filter({ hasText: 'Round 1 Resolution' })).toHaveCount(1);
      await expect(feedEntries(page).filter({ hasText: `${characterName} moves to (3, 3)` })).toHaveCount(1);
      await expectPlanningRound(page, 2);
      await expect(tokenAt(page, 3, 3)).toBeVisible();
      await expect(tokenAt(page, 0, 0)).toHaveCount(0);
    }
  });

  await test.step('round 2: player plans a ranged attack on the monster; result is logged on both screens', async () => {
    await tokenAt(player, 0, 19).click();
    await expect(player.locator('.planned-action-display')).toContainText('Ranged Attack');
    await playerLockIn(player);
    await gmLockInEnemies(gm);

    // Hit or miss is random (d20 vs 10), so assert on the attack line rather than the outcome.
    const attackLine = new RegExp(`${characterName}.*${monsterName}`);
    for (const page of [gm, player]) {
      await expect(feedEntries(page).filter({ hasText: 'Round 2 Resolution' })).toHaveCount(1);
      await expect(feedEntries(page).filter({ hasText: attackLine })).toHaveCount(1);
      await expectPlanningRound(page, 3);
    }
  });
});

/**
 * Fog of war (3C PR 2, on by default): the GM's manual goblin shoots the player's character from beyond its sight. The GM's
 * feed names the goblin; the player's says "An unseen enemy", and the goblin never shows on the player's board.
 */
test('Fog of war: the GM sees who attacked, the player sees an unseen enemy', async ({ browser }) => {
  const gm = await newActor(browser);
  const player = await newActor(browser);
  const displayName = `E2E Fog ${Date.now() % 10000}`;
  let characterName = '';

  const joinCode = await gmOpenSession(gm, `E2E Fog Campaign ${Date.now()}`);
  await gmAddMonster(gm, 'Goblin', { ai: false });
  await playerCreateCharacter(player);
  characterName = await playerJoinSession(player, joinCode, displayName);
  await expect(gm.locator('.players-section li', { hasText: displayName })).toBeVisible();

  await expect(gm.getByTestId('gm-fog-of-war')).toBeChecked();
  await gm.getByRole('button', { name: 'Start Encounter' }).click();
  for (const page of [gm, player]) await expectPlanningRound(page, 1);
  await expect(tokenAt(gm, 0, 19)).toBeVisible();
  await expect(tokenAt(player, 0, 19)).toHaveCount(0); // 19 rows away: out of the character's sight

  // The player defends; the GM has the goblin shoot them (a token out of reach → ranged attack).
  await player.getByRole('button', { name: /Defend/ }).click();
  await playerLockIn(player);
  await gm.locator('.enemy-row .enemy-info', { hasText: 'Goblin' }).click();
  await tokenAt(gm, 0, 0).click();
  await expect(gm.locator('.enemy-plan-badge').first()).toContainText("Ranged Attack");
  await gmLockInEnemies(gm);

  // Hit or miss is random, so match either.
  await expect(feedEntries(gm).filter({ hasText: new RegExp(`Goblin shoots at ${characterName}`) })).toHaveCount(1);
  await expect(feedEntries(player).filter({ hasText: new RegExp(`An unseen enemy (hits|misses) ${characterName}`) })).toHaveCount(1);
  await expect(feedEntries(player).filter({ hasText: 'Goblin' })).toHaveCount(0);
  for (const page of [gm, player]) await expectPlanningRound(page, 2);
  await expect(tokenAt(player, 0, 19)).toHaveCount(0);
});
