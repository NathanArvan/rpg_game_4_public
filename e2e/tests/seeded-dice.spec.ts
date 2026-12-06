import { expect, test } from '@playwright/test';
import { cell, expectPlanningRound, feedEntries, newActor, startQuickBattle, tokenAt } from './support/actors';

/**
 * Exact outcomes with seeded dice (TESTING_ROADMAP item 6). The stack must run with Dice:Seed=1:
 * docker-compose.override.yml (local dev) and docker-compose.e2e.yml (CI) both set it. Each round's
 * rolls then depend only on the seed and the round number, and plans resolve in the combatants'
 * creation order (the preset's order), so the same plan gives the same result every run.
 *
 * If a rules change moves these numbers (a new roll, a different roll order), re-read them from one
 * run's combat log and update them here, like a characterization test.
 */

test('Seeded dice: Cleave and Mend land exactly the same every run (Abilities preset)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Abilities');

  // Same plan as the Abilities test in quick-battle.spec.ts: the Bruiser (9,9) Cleaves, the
  // Skirmisher (10,11) Mends the hurt Scout (11,12), and the AI plays the goblins, Shaman and Ogre.
  const actionBar = page.locator('.action-bar');
  await expect(actionBar).toContainText('Planning for Bruiser');
  await actionBar.locator('.ability-btn', { hasText: 'Cleave' }).click();
  await page.locator('.armed-confirm', { hasText: 'Use Cleave' }).click();
  await expect(page.locator('.planned-action-display')).toContainText('Cleave');

  await tokenAt(page, 10, 11).click();
  await expect(actionBar).toContainText('Planning for Skirmisher');
  await actionBar.locator('.ability-btn', { hasText: 'Mend' }).click();
  await tokenAt(page, 11, 12).click();
  await expect(page.locator('.planned-action-display')).toContainText('Mend on Scout');

  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expectPlanningRound(page, 2, 30_000);

  // Since 3M PR 0 the AI walks through allies: the Shaman passes over Goblin 1 to (8,9), inside Cleave's area, and that
  // extra roll moves Mend's.
  for (const line of [
    "Bruiser's Cleave misses Goblin 1",
    "Bruiser's Cleave hits Goblin 2 for 5 damage (HP: 10 → 5)",
    "Bruiser's Cleave misses Goblin 3",
    "Bruiser's Cleave hits Shaman for 7 damage (HP: 10 → 3)",
    "Bruiser's Cleave hits Ogre for 7 damage (HP: 28 → 21)",
    "Skirmisher's Mend heals Scout for 4 (HP: 5 → 9)",
  ])
    await expect(feedEntries(page).filter({ hasText: line })).toHaveCount(1);

  const hp = (name: string) => page.locator('app-encounter-tracker tr', { hasText: name }).locator('td').nth(1);
  await expect(hp('Goblin 2')).toHaveText('5/10');
  await expect(hp('Ogre')).toHaveText('21/28');
  await expect(hp('Shaman')).toHaveText('3/10');
  await expect(hp('Scout')).toHaveText('9/12');
  await expect(hp('Bruiser')).toHaveText('0/24');
});

test('Seeded dice: Firebolt sets the Ogre Burning, and it burns at the end of the round (Conditions preset, 3B.4)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Conditions');
  const actionBar = page.locator('.action-bar');

  // Round 1: the Scout (11,13) Marks Goblin 1 (10,7) (Exposed: -3 Dodge through round 2); everyone else defends.
  await tokenAt(page, 11, 13).click();
  await expect(actionBar).toContainText('Planning for Scout');
  await actionBar.locator('.ability-btn', { hasText: 'Mark' }).click();
  await tokenAt(page, 10, 7).click();
  await expect(page.locator('.planned-action-display')).toContainText('Mark on Goblin 1');
  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expectPlanningRound(page, 2, 30_000);

  // Round 2: the Scout Firebolts the Ogre where it now stands (it walked to (9,9) in round 1).
  await tokenAt(page, 11, 13).click();
  await expect(actionBar).toContainText('Planning for Scout');
  await actionBar.locator('.ability-btn', { hasText: 'Firebolt' }).click();
  await tokenAt(page, 9, 9).click();
  await expect(page.locator('.planned-action-display')).toContainText('Firebolt on Ogre');
  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expectPlanningRound(page, 3, 30_000);

  // The Ogre doesn't resist (its d100 is over the Brute's 25%); Burning and Goblin 2's Envenom on the
  // Bruiser (round 1) tick at the end of the round, before conditions expire.
  for (const line of [
    "Scout's Firebolt hits Ogre for 9 damage (HP: 28 → 19)",
    "Scout's Firebolt: Ogre is Burning until the end of next round",
    'Bruiser takes 2 damage from Poisoned (HP: 5 → 3)',
    'Ogre takes 4 damage from Burning (HP: 19 → 15)',
  ])
    await expect(feedEntries(page).filter({ hasText: line })).toHaveCount(1);

  const ogreRow = page.locator('app-encounter-tracker tr', { hasText: 'Ogre' });
  await expect(ogreRow.locator('td').nth(1)).toHaveText('15/28');
  await expect(ogreRow.locator('.chip[data-condition="burning"]')).toContainText('this round');
});

test('Seeded dice: Slowed, Shield Bash\'s stun and Weakened (Crowd Control preset, 3B.4 PR 3)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Crowd Control');
  const actionBar = page.locator('.action-bar');

  // Round 1: the Bruiser (9,12) defends (the others too, unplanned). Goblin 1 walks next to it and Goblin 2's
  // Hamstring Slows it.
  await expect(actionBar).toContainText('Planning for Bruiser');
  await actionBar.getByRole('button', { name: /Defend/ }).click();
  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expectPlanningRound(page, 2, 30_000);
  await expect(feedEntries(page).filter({ hasText: "Goblin 2's Hamstring: Bruiser is Slowed until the end of next round" })).toHaveCount(1);

  // Round 2: Slowed shows in the action bar (2 cells instead of 4); the Bruiser Shield Bashes Goblin 1 (9,11) in tick 1.
  await expect(actionBar.locator('[data-testid="move-note"]')).toHaveText('🦶 2 (-2 Slowed)');
  await actionBar.locator('.ability-btn', { hasText: 'Shield Bash' }).click();
  await tokenAt(page, 9, 11).click();
  await expect(page.locator('.planned-action-display')).toContainText('Shield Bash on Goblin 1');
  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expectPlanningRound(page, 3, 30_000);

  // Goblin 1 is stunned for the rest of round 2: its tick-2 swing never happens. The Shaman's Sap Weakens the Bruiser.
  for (const line of [
    "Bruiser's Shield Bash hits Goblin 1 for 4 damage (HP: 10 → 6)",
    "Bruiser's Shield Bash: Goblin 1 is Stunned until the end of the round",
    "Goblin 1 is Stunned and can't act",
    "Shaman's Sap: Bruiser is Weakened until the end of next round",
    'Goblin 1 is no longer Stunned',
  ])
    await expect(feedEntries(page).filter({ hasText: line })).toHaveCount(1);

  // Round 3: Goblin 1 acts again (no chip); the Bruiser has one AP less.
  await expect(page.locator('app-encounter-tracker tr', { hasText: 'Goblin 1' }).locator('.chip')).toHaveCount(0);
  await expect(actionBar.locator('.ap-budget')).toHaveText('AP 0/3 (-1 Weakened)');
});

test("Seeded dice: the Brute's opportunity attack rolls first, at the Bruiser's first step (Reactions preset, 3B.6)", async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Reactions');

  // Same plan as the Reactions test in quick-battle.spec.ts: the Bruiser (9,10) walks away from the Brute (9,9),
  // the Skirmisher (11,10) Disengages away from Goblin 1, and the Scout defends.
  await cell(page, 9, 12).click();
  await tokenAt(page, 11, 10).click();
  await page.getByTestId('disengage-toggle').click();
  await cell(page, 11, 12).click();
  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expectPlanningRound(page, 2, 30_000);

  // The opportunity attack takes the round's first d20 (a miss), so the goblins' attacks roll after it.
  for (const line of [
    'Bruiser moves to (9, 12)',
    'Skirmisher disengages to (11, 12)',
    "Brute's opportunity attack on Bruiser misses",
    "Brute's Power Strike on Bruiser fails — target out of range",
  ])
    await expect(feedEntries(page).filter({ hasText: line })).toHaveCount(1);
  await expect(feedEntries(page).filter({ hasText: 'Goblin 2 swings at Scout and misses' })).toHaveCount(2);
  await expect(feedEntries(page).filter({ hasText: 'opportunity attack on Skirmisher' })).toHaveCount(0);
  await expect(page.locator('app-encounter-tracker tr', { hasText: 'Bruiser' }).locator('td').nth(1)).toHaveText('24/24');
});

test("Seeded dice: the Scout's Overwatch shoots the Goblin Archer at its third step (Reactions preset, 3B.6 PR 2)", async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Reactions');

  // Same plan as the Brace / Overwatch test in quick-battle.spec.ts: the Bruiser braces, the Scout takes up Overwatch.
  // The Goblin Archer walks (16,2) → (11,7); at (13,5) it is 6 cells from the Scout (13,11), and the shot rolls first
  // (a miss with seed 1). Nobody moves in tick 2, so the Archer's own Overwatch and the Bruiser's Brace go unused.
  const actionBar = page.locator('.action-bar');
  await actionBar.locator('.ability-btn', { hasText: 'Brace' }).click();
  await tokenAt(page, 13, 11).click();
  await actionBar.locator('.ability-btn', { hasText: 'Overwatch' }).click();
  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expectPlanningRound(page, 2, 30_000);

  for (const line of [
    'Bruiser prepares Brace',
    'Scout prepares Overwatch',
    'Goblin Archer moves to (11, 7)',
    "Scout's Overwatch misses Goblin Archer",
    'Goblin Archer prepares Overwatch',
    "Bruiser's Brace goes unused",
    "Goblin Archer's Overwatch goes unused",
  ])
    await expect(feedEntries(page).filter({ hasText: line })).toHaveCount(1);
});


test('Seeded dice: the Goblin Sniper shoots the Bruiser from out of sight (Fog preset, 3C PR 2)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Fog');

  // Everyone defends. The Sniper (0,14, vision 12) sees the Bruiser (8,15, vision 6); nobody in the party sees the Sniper,
  // so its Twin Shot is anonymous. The Ogre steps into the Skirmisher's sight mid-move.
  await page.getByRole('button', { name: /Defend/ }).click();
  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expectPlanningRound(page, 2, 40_000);
  for (const line of [
    'An unseen enemy misses Bruiser',
    'Ogre comes into sight at (15, 5)',
    'Goblin Scout strikes Bruiser for 3 damage (HP: 24 → 21)',
  ])
    await expect(feedEntries(page).filter({ hasText: line })).toHaveCount(1);
  await expect(feedEntries(page).filter({ hasText: 'Goblin Sniper' })).toHaveCount(0);
});
