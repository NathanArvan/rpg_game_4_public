import { expect, test } from '@playwright/test';
import {
  cell,
  expectPlanningRound,
  feedEntries,
  fitMap,
  gmAddMonster,
  gmLockInEnemies,
  gmOpenSession,
  gmSetFog,
  newActor,
  playerCreateCharacter,
  playerJoinSession,
  playerLockIn,
  tokenAt,
  ROUND_PLAYBACK_TIMEOUT,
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

/**
 * Information sharing (3C PR 3, SPRINT_3C S8): a "callout" encounter with two players. Player A walks toward the GM's goblin
 * and Calls Out what it sees; player B, who never sees the goblin, gets it as a ghost ("reported by …") in the next planning
 * phase and can shoot at it. Works for any random profile: A walks 4 + 4 cells (every party profile moves 4+), ending 6 from
 * the goblin (every vision is 6+); B stays 14 away (vision 10 at most).
 */
test('Call Out: what one player reports shows as a ghost the other can target', async ({ browser }) => {
  const gm = await newActor(browser);
  const a = await newActor(browser);
  const b = await newActor(browser);
  const stamp = Date.now() % 10000;

  const joinCode = await gmOpenSession(gm, `E2E Callout Campaign ${Date.now()}`);
  await gmAddMonster(gm, 'Goblin', { ai: false });
  await playerCreateCharacter(a);
  await playerCreateCharacter(b);
  const nameA = await playerJoinSession(a, joinCode, `E2E Caller ${stamp}`);
  await playerJoinSession(b, joinCode, `E2E Archer ${stamp}`);
  for (const name of [`E2E Caller ${stamp}`, `E2E Archer ${stamp}`])
    await expect(gm.locator('.players-section li', { hasText: name })).toBeVisible();

  await expect(gm.getByTestId('gm-fog-of-war')).toBeChecked();
  await gm.getByTestId('gm-intel-callout').check();
  await gm.getByRole('button', { name: 'Start Encounter' }).click();
  for (const page of [gm, a, b]) await expectPlanningRound(page, 1);
  const xA = Number(await a.locator('.token-layer .token.my-token').getAttribute('data-x'));

  // Round 1: A walks 4 cells, the goblin 5 toward the party; B defends.
  await cell(a, xA, 4).click();
  await playerLockIn(a);
  await b.getByRole('button', { name: /Defend/ }).click();
  await playerLockIn(b);
  await gm.locator('.enemy-row .enemy-info', { hasText: 'Goblin' }).click();
  await cell(gm, 0, 14).click();
  await gmLockInEnemies(gm);
  for (const page of [gm, a, b]) await expectPlanningRound(page, 2);
  await expect(b.getByTestId('call-out')).toBeVisible();
  await expect(tokenAt(b, 0, 14)).toHaveCount(0);

  // Round 2: A walks 4 more and calls out (1 AP); the goblin defends.
  await cell(a, xA, 8).click();
  await a.getByTestId('call-out').click();
  await expect(a.locator('.planned-action-display')).toContainText('Call Out');
  await playerLockIn(a);
  await b.getByRole('button', { name: /Defend/ }).click();
  await playerLockIn(b);
  await gmLockInEnemies(gm);

  const report = `${nameA} calls out: Goblin at (0, 14)`;
  for (const page of [gm, a, b]) {
    await expect(feedEntries(page).filter({ hasText: report })).toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });
    await expectPlanningRound(page, 3);
  }

  // Round 3: B sees a ghost where A reported the goblin, and shoots at it.
  const ghost = b.locator('[data-testid="intel-ghost"][data-x="0"][data-y="14"]');
  await expect(ghost).toBeVisible();
  await expect(ghost).toHaveAttribute('title', new RegExp(`reported by ${nameA}, round 2`));
  await ghost.click();
  await expect(b.locator('.planned-action-display')).toContainText('Ranged Attack on Goblin');
  await expect(b.getByTestId('intel-warning')).toContainText('may have moved');
  await playerLockIn(b);
  await a.getByRole('button', { name: /Defend/ }).click();
  await playerLockIn(a);
  await gmLockInEnemies(gm);
  for (const page of [gm, a, b]) await expectPlanningRound(page, 4);
  await expect(feedEntries(b).filter({ hasText: '⚠' })).toHaveCount(0);
});

/**
 * Persistent characters (H2.1 PR 3, SPRINT_H2_1 P3–P5): the player creates a Ranger with the class picker, joins with it
 * and fights as "Ranger 1"; the GM ends the battle with ⏹ End encounter, both screens say "Battle abandoned", and the
 * character is free again with nothing carried over.
 */
test('Characters: created by class, fought as their class, freed when the GM ends the battle', async ({ browser }) => {
  const gm = await newActor(browser);
  const player = await newActor(browser);
  const characterName = `Mira ${Date.now() % 10000}`;

  await test.step('the player creates a Ranger with the class picker', async () => {
    await player.getByRole('link', { name: 'My Characters' }).click();
    await player.getByRole('button', { name: '+ New Character' }).click();
    await player.getByLabel('Name').fill(characterName);
    await player.locator('[data-class="ranger"]').click();
    await expect(player.locator('[data-class="ranger"]')).toHaveAttribute('aria-pressed', 'true');
    await player.getByRole('button', { name: 'Create', exact: true }).click();
    const card = player.locator('.character-card', { hasText: characterName });
    await expect(card).toContainText(`${characterName} — Ranger 1`);
    await expect(card.locator('.hp-text')).toHaveText(/^(\d+) \/ \1$/); // full HP
    await player.getByRole('link', { name: /Back to Lobby/ }).click();
  });

  await test.step('it joins and fights as "Ranger 1"', async () => {
    const joinCode = await gmOpenSession(gm, `E2E Characters ${Date.now()}`);
    await gmAddMonster(gm, 'Goblin', { ai: false });
    await expect(player.locator('app-player-join select option').nth(1)).toHaveText(
      new RegExp(`${characterName} — Ranger 1 \\((\\d+)/\\1 HP\\)`));
    expect(await playerJoinSession(player, joinCode, 'Ranger player')).toBe(characterName);
    await gmSetFog(gm, false);
    await gm.getByRole('button', { name: 'Start Encounter' }).click();
    for (const page of [gm, player]) await expectPlanningRound(page, 1);
    await expect(player.locator('app-encounter-tracker')).toContainText('Ranger 1');
  });

  await test.step('the GM ends the encounter: abandoned on both screens', async () => {
    gm.once('dialog', dialog => dialog.accept());
    await gm.getByRole('button', { name: /End encounter/ }).click();
    for (const page of [gm, player]) {
      await expect(page.locator('.result-card .headline')).toHaveText('Battle abandoned');
      await expect(feedEntries(page).filter({ hasText: '— Battle abandoned in round 1 —' })).toHaveCount(1);
    }
  });

  await test.step('the character is free again, at full HP', async () => {
    await player.getByRole('button', { name: 'Return to lobby' }).click();
    await player.getByRole('link', { name: 'My Characters' }).click();
    const card = player.locator('.character-card', { hasText: characterName });
    await expect(card.locator('.hp-text')).toHaveText(/^(\d+) \/ \1$/);
    await expect(card).not.toContainText('In a battle');
  });
});

/**
 * H2.1 PR 4 (SPRINT_H2_1 R1–R7): a page reload mid-planning comes back to the same round with the queue intact, and a
 * character's HP after a battle is its HP at the start of the next. The GM's goblin and the player's Ranger shoot each
 * other until one falls; with seeded dice it plays the same way every run, and whatever HP the Ranger ends on (1 and an
 * injury if she went down) is what the character screen and the next battle show.
 */
test('Characters: a reload mid-planning rejoins the round, and HP carries into the next battle', async ({ browser }) => {
  test.setTimeout(600_000); // a shoot-out of several rounds
  const gm = await newActor(browser);
  const player = await newActor(browser);
  const characterName = `Kes ${Date.now() % 10000}`;

  await test.step('a Ranger joins a GM encounter', async () => {
    await player.getByRole('link', { name: 'My Characters' }).click();
    await player.getByRole('button', { name: '+ New Character' }).click();
    await player.getByLabel('Name').fill(characterName);
    await player.locator('[data-class="ranger"]').click();
    await player.getByRole('button', { name: 'Create', exact: true }).click();
    await expect(player.locator('.character-card', { hasText: characterName })).toBeVisible();
    await player.getByRole('link', { name: /Back to Lobby/ }).click();

    const joinCode = await gmOpenSession(gm, `E2E Rejoin ${Date.now()}`);
    await gmAddMonster(gm, 'Goblin', { ai: false });
    await playerJoinSession(player, joinCode, 'Ranger player');
    await gmSetFog(gm, false);
    await gm.getByRole('button', { name: 'Start Encounter' }).click();
    for (const page of [gm, player]) await expectPlanningRound(page, 1);
  });

  await test.step('a reload mid-planning comes back to round 1 with the move still queued', async () => {
    await cell(player, 3, 3).click();
    await expect(player.locator('.planned-action-display')).toContainText('Move');
    await player.reload();
    await expect(player.locator('app-combat-layout')).toBeVisible();
    await expectPlanningRound(player, 1);
    await expect(player.locator('.planned-action-display')).toContainText('Move');
    await expect(feedEntries(player).filter({ hasText: '— Rejoined (round 1) —' })).toHaveCount(1);

    // The reloaded page still gets the round: it's back in the session's groups.
    await playerLockIn(player);
    await expect(gm.locator('app-encounter-tracker .lock-in-list')).toContainText(characterName);
    await gmLockInEnemies(gm);
    for (const page of [gm, player]) await expectPlanningRound(page, 2);
    await expect(tokenAt(player, 3, 3)).toBeVisible();
  });

  let hpAfter = '';
  await test.step('they shoot it out until one side falls; the result shows her HP', async () => {
    const result = player.locator('.result-card');
    for (let round = 2; round < 40 && !(await result.isVisible()); round++) {
      await fitMap(player); // the camera follows playback; the whole 20×20 board fits
      await tokenAt(player, 0, 19).click();
      await playerLockIn(player);
      await fitMap(gm);
      await gm.locator('.enemy-row .enemy-info', { hasText: 'Goblin' }).click();
      await tokenAt(gm, 3, 3).click();
      await gmLockInEnemies(gm);
      await expect(player.locator('.result-card').or(player.locator('app-round-banner .phase', {
        hasText: new RegExp(`Planning\\s+.\\s+Round ${round + 1}\\b`),
      }))).toBeVisible({ timeout: ROUND_PLAYBACK_TIMEOUT });
    }
    const line = result.locator('.result', { hasText: characterName });
    await expect(line).toHaveText(new RegExp(`^${characterName} \\d+ / \\d+ HP`));
    hpAfter = (await line.innerText()).match(/(\d+ \/ \d+) HP/)![1];
  });

  await test.step('the character screen and the next battle start her at that HP', async () => {
    await player.getByRole('button', { name: 'Return to lobby' }).click();
    await player.getByRole('link', { name: 'My Characters' }).click();
    await expect(player.locator('.character-card', { hasText: characterName }).locator('.hp-text')).toHaveText(hpAfter);
    await player.getByRole('link', { name: /Back to Lobby/ }).click();

    await gm.getByRole('button', { name: 'Return to lobby' }).click();
    await gmAddMonster(gm, 'Goblin', { ai: false });
    await gm.getByRole('button', { name: 'Start Encounter' }).click();
    await expectPlanningRound(player, 1);
    await expect(player.locator('app-encounter-tracker')).toContainText(hpAfter.replace(' / ', '/'));
  });
});
