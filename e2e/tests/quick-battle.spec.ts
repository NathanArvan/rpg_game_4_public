import { expect, test } from '@playwright/test';
import {
  ROUND_PLAYBACK_TIMEOUT, cell, centerOnSelected, expectPlanningRound, feedEntries, fitMap, newActor, startQuickBattle, tokenAt,
} from './support/actors';

/**
 * Quick Battle: one person, no session setup, a party against AI enemies.
 * Preset layouts live in server/src/RpgGame.Api/QuickBattle/Presets/.
 */

test('Training Dummy: play a Quick Battle to victory, then play again', async ({ browser }) => {
  test.setTimeout(240_000);
  const page = await newActor(browser);
  await startQuickBattle(page, 'Training Dummy');

  // Quick Battle has no planning timer.
  await expect(page.locator('app-round-banner .timer')).toHaveCount(0);
  await expect(page.locator('app-quick-battle-panel')).toContainText('training-dummy');
  // The log reads oldest first and opens with the battle's start.
  await expect(feedEntries(page).first()).toContainText('Battle Start');

  // Hero (9,9) hits the 1-HP Dummy (9,10); the Dummy's dodge is 1, so the first hit wins.
  const result = page.locator('.result-card');
  for (let round = 1; round <= 15 && !(await result.isVisible()); round++) {
    await expectPlanningRound(page, round);
    await tokenAt(page, 9, 10).click();
    await expect(page.locator('.planned-action-display')).toContainText('Melee Attack on Dummy');
    // The Dummy (AI) is already locked in, so the round resolves the moment we lock in.
    await page.getByRole('button', { name: 'Lock In', exact: true }).click();
    await expect(feedEntries(page).filter({ hasText: `Round ${round} Resolution` })).toHaveCount(1);
    await expect(page.locator('app-round-banner .phase')).toHaveText(
      new RegExp(`Planning\\s+.\\s+Round ${round + 1}\\b|Encounter over`), { timeout: ROUND_PLAYBACK_TIMEOUT });
  }

  await expect(result.locator('.headline')).toHaveText('Victory');

  // The overlay sums the battle up (H2.2b): one hit landed, and the Dummy had 1 HP.
  const hero = result.locator('app-battle-summary tbody tr');
  await expect(hero).toHaveCount(1);
  await expect(hero.locator('td').first()).toHaveText('1');
  await expect(hero.locator('td').nth(2)).toHaveText(/\d+%1 \/ \d+/);

  // The full report, then the list of past battles and back into the report from there.
  await page.getByRole('link', { name: /Full report/ }).click();
  await expect(page).toHaveURL(/\/battles\/[0-9a-f-]{36}$/);
  await expect(page.locator('app-battle-report-view .head')).toContainText('Victory');
  await page.locator('[data-combatant=Dummy] .open').click();
  await expect(page.locator('app-combatant-details')).toContainText('1 time');
  await page.getByRole('link', { name: 'Past battles' }).click();
  await expect(page.locator('tbody tr')).toHaveCount(1);
  await page.getByTestId('outcome-filter').selectOption('enemy');
  await expect(page.locator('.empty')).toHaveText('No battles match these filters.');
  await page.getByTestId('outcome-filter').selectOption('party');
  await page.getByTestId('preset-filter').selectOption({ label: 'Training Dummy' });
  await page.locator('tbody a').click();
  await expect(page.locator('app-battle-report-view')).toBeVisible();

  // The battle is still where it was left.
  await page.getByRole('link', { name: 'Lobby' }).last().click();
  await page.getByRole('button', { name: 'Play again' }).click();
  await expect(result).toHaveCount(0);
  await expectPlanningRound(page, 1);
  await expect(tokenAt(page, 9, 10)).toBeVisible(); // a fresh Dummy
});

test('Skirmish: the basic attacks are buttons next to the abilities', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Skirmish');

  const actionBar = page.locator('.action-bar');
  const plan = page.locator('.planned-action-display');
  await expect(actionBar.locator('.ability-btn').nth(0)).toContainText('Melee Attack');
  await expect(actionBar.locator('.ability-btn').nth(1)).toContainText('Ranged Attack');

  // The Bruiser (8,2) shoots a goblin on row 14, then plans a melee attack on it from out of reach.
  const goblin = page.locator('.token.ability-target').first();
  await actionBar.locator('[data-ability=ranged_attack]').click();
  await expect(actionBar.locator('.armed-hint')).toContainText('Ranged Attack: click an enemy');
  await goblin.click();
  await expect(plan).toContainText('Ranged Attack on Goblin');
  await expect(page.getByTestId('reach-warning')).toHaveCount(0);

  await actionBar.locator('[data-ability=melee_attack]').click();
  await goblin.click();
  await expect(plan).toContainText('2. Melee Attack on Goblin');
  await expect(page.getByTestId('reach-warning')).toContainText('is out of melee reach from (8, 2)');
  await expect(actionBar.locator('[data-ability=melee_attack]')).toBeDisabled(); // 4 of 4 AP
});

test('Skirmish: command three heroes in one round with Lock In All, queueing two moves (AP)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Skirmish');

  // Bruiser (8,2), Skirmisher (10,2), Scout (12,2); goblins on row 14.
  const actionBar = page.locator('.action-bar');
  await expect(actionBar).toContainText('Planning for Bruiser');
  await expect(actionBar.locator('.ap-budget')).toHaveText(/AP 0\/4/);
  // The Bruiser (4 AP, 4 cells a round) queues two moves of 2 cells each (3B.2).
  await cell(page, 8, 4).click();
  await cell(page, 8, 6).click();
  await expect(actionBar.locator('.ap-budget')).toHaveText(/AP 2\/4/);
  await expect(page.locator('.planned-action-display')).toContainText('1. Move to (8, 4) → 2. Move to (8, 6)');
  await expect(cell(page, 8, 7)).not.toHaveClass(/in-range/); // movement budget used up

  await tokenAt(page, 10, 2).click();
  await expect(actionBar).toContainText('Planning for Skirmisher');
  await cell(page, 10, 5).click();

  await page.locator('app-encounter-tracker tr', { hasText: 'Scout' }).click(); // the tracker selects too
  await expect(actionBar).toContainText('Planning for Scout');
  await cell(page, 12, 6).click();

  const lockIn = page.getByRole('button', { name: /Lock In All/ });
  await expect(lockIn).toHaveText(/Lock In All \(3\/3 planned\)/);
  await lockIn.click();

  await expect(feedEntries(page).filter({ hasText: 'Round 1 Resolution' })).toHaveCount(1);
  for (const line of ['Bruiser moves to (8, 4)', 'Bruiser moves to (8, 6)', 'Skirmisher moves to (10, 5)', 'Scout moves to (12, 6)'])
    await expect(feedEntries(page).filter({ hasText: line })).toHaveCount(1);
  await expect(feedEntries(page).filter({ hasText: 'Tick 2' })).toHaveCount(1);
  await expect(feedEntries(page).filter({ hasText: /Goblin \d moves to/ })).toHaveCount(3);
  await expectPlanningRound(page, 2, 15_000); // two ticks of playback
  await expect(tokenAt(page, 8, 6)).toBeVisible();

  // The round timeline stays up for review: one column per tick, the Bruiser's two moves in T1 and T2.
  const timeline = page.locator('app-round-timeline');
  await expect(timeline.locator('h4')).toContainText('Last round (1)');
  await expect(timeline.locator('.tick-head')).toHaveText(['T1', 'T2']);
  const bruiser = timeline.locator('tr', { hasText: 'Bruiser' });
  await expect(bruiser.locator('.lane-name .ap')).toHaveText('2/4 AP');
  await expect(bruiser.locator('.slot.slot-move')).toHaveCount(2);
  await timeline.locator('.tick-head', { hasText: 'T1' }).click();
  await expect(timeline.locator('.details li', { hasText: 'Bruiser moves 2 cells to (8, 4)' })).toHaveCount(1);
});

test('Skirmish: the Bruiser walks straight through the Skirmisher standing in the way (3M PR 0)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Skirmish');

  // Bruiser (8,2) → (11,2) passes over the Skirmisher (10,2), who stays put (defends).
  await expect(page.locator('.action-bar')).toContainText('Planning for Bruiser');
  await expect(cell(page, 11, 2)).toHaveClass(/in-range/);
  await cell(page, 11, 2).click();
  await expect(page.locator('.planned-action-display')).toContainText('Move to (11, 2)');
  await page.getByRole('button', { name: /Lock In All/ }).click();

  await expect(feedEntries(page).filter({ hasText: 'Bruiser moves to (11, 2)' })).toHaveCount(1);
  await expectPlanningRound(page, 2, 15_000);
  await expect(tokenAt(page, 11, 2)).toBeVisible();
  await expect(tokenAt(page, 10, 2)).toBeVisible(); // the Skirmisher didn't move
});

test('Open Field: a 48×32 map opens on the party; Fit reaches the far side, Center on selected comes back (3M.1)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Open Field');

  // Too big to fit with readable cells: zoom 1, framed on the party in the top-left corner (Bruiser at (3,3)).
  await expect(page.getByTestId('camera-zoom')).toHaveText('100%');
  await expect(tokenAt(page, 3, 3)).toBeInViewport();
  const warchief = tokenAt(page, 46, 29);
  await expect(warchief).not.toBeInViewport();

  // Fit: the whole map shows, and the Warchief in the far corner can be clicked (a ranged attack, 2 AP).
  await fitMap(page);
  await expect(warchief).toBeInViewport();
  await warchief.click();
  await expect(page.locator('.planned-action-display')).toContainText('Ranged Attack on Warchief');

  // Back to the Bruiser at zoom 1... the camera keeps Fit's zoom, so zoom in first, then centre on him.
  await page.getByTestId('camera-zoom-in').click();
  await page.getByTestId('camera-zoom-in').click();
  await centerOnSelected(page);
  await expect(tokenAt(page, 3, 3)).toBeInViewport();
  await cell(page, 3, 5).click();
  await expect(page.locator('.planned-action-display')).toContainText('Move to (3, 5)');

  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expect(feedEntries(page).filter({ hasText: 'Bruiser moves to (3, 5)' })).toHaveCount(1);
  await expectPlanningRound(page, 2);
  await expect(tokenAt(page, 3, 5)).toBeAttached();
});

test('Farmstead: walls take no clicks; the move highlight and the walk follow the path round the shed (3M.2)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Farmstead');
  await fitMap(page);

  // Scout (16,17), move 8; a 4×2 shed fills (15..18, 14..15). Goblins start too far away to reach it this round.
  await tokenAt(page, 16, 17).click();
  const actionBar = page.locator('.action-bar');
  await expect(actionBar).toContainText('Planning for Scout');

  // A wall cell: drawn on the map, never highlighted, and a click queues nothing.
  await expect(cell(page, 16, 15)).toHaveClass(/wall/);
  await cell(page, 16, 15).click();
  await expect(actionBar.locator('.ap-budget')).toHaveText(/AP 0\/5/);

  // (16,13) is 4 cells in a straight line but 7 round the shed: still in range, and hovering it previews the path.
  await expect(cell(page, 16, 13)).toHaveClass(/in-range/);
  await cell(page, 16, 13).hover();
  await expect(cell(page, 14, 14)).toHaveClass(/path-preview/);
  await expect(page.locator('.path-layer polyline')).toHaveCount(1);
  await cell(page, 16, 13).click();
  await expect(page.locator('.planned-action-display')).toContainText('Move to (16, 13)');
  // 1 cell of movement left after the detour: (16,11) is out of range now.
  await expect(cell(page, 16, 11)).not.toHaveClass(/in-range/);

  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expect(feedEntries(page).filter({ hasText: 'Scout moves to (16, 13)' })).toHaveCount(1);
  await expectPlanningRound(page, 2);
  await expect(tokenAt(page, 16, 13)).toBeVisible();

  // The round timeline counts the cells walked: the path round the shed, not the straight line.
  const timeline = page.locator('app-round-timeline');
  await timeline.locator('.tick-head', { hasText: 'T1' }).click();
  await expect(timeline.locator('.details li', { hasText: 'Scout moves 7 cells to (16, 13)' })).toHaveCount(1);
});

test('Marsh: wading costs 2 a cell, so the move highlight reaches half as far into the water (3M PR 5)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Marsh');
  await fitMap(page);

  // Bruiser (3,14), move 4, on the marsh's west shore (Maps/marsh.json): shallow water from x = 4.
  await tokenAt(page, 3, 14).click();
  const actionBar = page.locator('.action-bar');
  await expect(actionBar).toContainText('Planning for Bruiser');
  await expect(actionBar.locator('[data-testid="movement-left"]')).toHaveText('🦶 4 movement left');

  // Two cells into the water is as far as 4 points go; four dry cells north are in reach.
  await expect(cell(page, 5, 14)).toHaveClass(/in-range/);
  await expect(cell(page, 6, 14)).not.toHaveClass(/in-range/);
  await expect(cell(page, 2, 10)).toHaveClass(/in-range/);
  await expect(cell(page, 4, 14)).toHaveAttribute('title', /Shallow water — costs 2/);

  // The legend lists the map's terrain and what it costs.
  await page.getByTestId('terrain-legend-toggle').click();
  await expect(page.getByTestId('terrain-legend')).toContainText('Shallow water — costs 2');
  await expect(page.getByTestId('terrain-legend')).toContainText("Deep water — can't be crossed");

  await cell(page, 5, 14).click();
  await expect(page.locator('.planned-action-display')).toContainText('Move to (5, 14)');
  await expect(actionBar.locator('[data-testid="movement-left"]')).toHaveText('🦶 0 movement left');

  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expect(feedEntries(page).filter({ hasText: 'Bruiser moves to (5, 14)' })).toHaveCount(1);
  await expectPlanningRound(page, 2);
  await expect(tokenAt(page, 5, 14)).toBeVisible();
});

test('Ruins: a target behind a pillar is greyed, and a shot at it is wasted with "no line of sight" (3M PR 3)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Ruins');
  await fitMap(page);

  // The pillar at (14,13) stands between the Scout (14,15) and the Lookout (14,11). The Lookout shoots the Bruiser,
  // which it can see, so it stays put in round 1.
  await tokenAt(page, 14, 15).click();
  const actionBar = page.locator('.action-bar');
  await expect(actionBar).toContainText('Planning for Scout');
  const lookout = tokenAt(page, 14, 11);
  await expect(lookout).toHaveClass(/out-of-sight/);
  await expect(lookout).toHaveAttribute('title', /No line of sight from \(14, 15\)/);

  // Clicking it still queues the attack (the target might move), with a warning.
  await lookout.click();
  await expect(page.locator('.planned-action-display')).toContainText('Lookout');
  await expect(page.getByTestId('sight-warning')).toContainText('No line of sight from (14, 15) right now');

  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expect(feedEntries(page).filter({ hasText: "Scout's attack on Lookout fails — no line of sight" })).toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });
});

test('Ley Points: the Bruiser Channels the heart and hits the Thrall for "+3 channeling" (3M PR 4)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Ley Points');
  await fitMap(page);

  // The Bruiser (a Ravager) starts on the heart (12,9), a raw power-3 ley point, next to the Thrall (13,9), whose Dodge 1
  // means the Bruiser's melee always hits.
  const actionBar = page.locator('.action-bar');
  await expect(actionBar).toContainText('Planning for Bruiser');
  await expect(page.getByTestId('channeling-note')).toContainText('⚡ Channeling Heart (Ravager): +3 melee damage');
  await expect(cell(page, 12, 9)).toHaveAttribute('title', /Heart — raw ley energy, power 3/);
  await expect(page.locator('app-encounter-tracker tr', { hasText: 'Bruiser' })).toContainText('Channeling: Ravager');

  await tokenAt(page, 13, 9).click();
  await expect(page.locator('.planned-action-display')).toContainText('Melee Attack on Thrall');
  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expect(feedEntries(page).filter({ hasText: 'Bruiser strikes Thrall for' }).filter({ hasText: '(+3 channeling)' }))
    .toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });
});

test('Hill Fort: the Bruiser attacks down the slope with "+2 high ground" (3M PR 6)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Hill Fort');
  await fitMap(page);

  // The Bruiser starts on the knoll (4,15), one level above the Sentry (5,15), whose Dodge 1 means the melee always hits.
  await expect(page.locator('.action-bar')).toContainText('Planning for Bruiser');
  await expect(cell(page, 4, 15)).toHaveAttribute('title', /Height 1/);
  await expect(cell(page, 5, 15)).toHaveAttribute('title', /Height 0/);
  const sentry = tokenAt(page, 5, 15);
  await expect(sentry.getByTestId('high-ground-badge')).toBeVisible();
  await expect(sentry).toHaveAttribute('title', /High ground from \(4, 15\): \+2 to hit/);
  await expect(page.getByTestId('height-overlay-toggle')).toBeVisible();

  await sentry.click();
  await expect(page.locator('.planned-action-display')).toContainText('Melee Attack on Sentry');
  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expect(feedEntries(page).filter({ hasText: 'Bruiser strikes Sentry (+2 high ground) for' }))
    .toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });
});

test('Fog: only the enemies the party sees are on screen, and fogged cells are out of sight (3C PR 1)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Fog');
  await fitMap(page);
  await expect(page.getByTestId('fog-badge')).toBeVisible();

  // The Skirmisher (15,13) sees the Goblin Sentry (15,6) through the north gate; nobody sees the Goblin Lurker (3,2).
  await expect(tokenAt(page, 15, 6)).toBeVisible();
  await expect(tokenAt(page, 3, 2)).toHaveCount(0);
  const tracker = page.locator('app-encounter-tracker');
  await expect(tracker).toContainText('Goblin Sentry');
  await expect(tracker).not.toContainText('Goblin Lurker');

  // A fogged cell says so; a lit one doesn't.
  await expect(cell(page, 3, 2)).toHaveAttribute('title', /Out of sight/);
  await expect(cell(page, 15, 8)).not.toHaveAttribute('title', /Out of sight/);
});

test('Fog: a shot from out of sight reads "An unseen enemy", and the shooter stays hidden (3C PR 2)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Fog');
  await fitMap(page);

  // The Goblin Sniper (0,14, vision 12) has the Bruiser (8,15, vision 6) in sight; nobody in the party sees it.
  await expect(tokenAt(page, 0, 14)).toHaveCount(0);
  await page.getByRole('button', { name: /Defend/ }).click(); // the selected hero defends; the others default to it
  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expectPlanningRound(page, 2, 40_000);
  await expect(feedEntries(page).filter({ hasText: /An unseen enemy (hits|misses) Bruiser/ }).first()).toBeVisible();
  await expect(feedEntries(page).filter({ hasText: 'Goblin Sniper' })).toHaveCount(0);
  await expect(page.locator('app-encounter-tracker')).not.toContainText('Goblin Sniper');
});

test('Lurkers: your Hidden Scout is translucent with a Hidden chip, and stays hidden out of the patrol\'s sight (3C PR 4)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Lurkers');
  await fitMap(page);

  // The Scout starts Hidden in the north-middle clearing (13,3), behind the hedge.
  const scout = tokenAt(page, 13, 3);
  await expect(scout).toHaveClass(/hidden-token/);
  const scoutRow = page.locator('app-encounter-tracker tr', { hasText: 'Scout' });
  await expect(scoutRow.locator('[data-condition="hidden"]')).toContainText('Hidden');

  // A round of everyone defending: the patrol, far down the path, neither spots nor targets the Scout.
  await page.getByRole('button', { name: /Defend/ }).click();
  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expectPlanningRound(page, 2, 40_000);
  await expect(feedEntries(page).filter({ hasText: /spots Scout|Scout has been spotted/ })).toHaveCount(0);
  await expect(tokenAt(page, 13, 3)).toHaveClass(/hidden-token/);
});

test('Ambush: the Hidden goblins aren\'t on the party\'s screen (3C PR 4)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Ambush');
  await fitMap(page);
  await expect(page.getByTestId('fog-badge')).toBeVisible();
  const tracker = page.locator('app-encounter-tracker');
  await expect(tracker).toContainText('Knight');
  for (const name of ['Goblin Archer', 'Goblin Bowman', 'Ogre']) await expect(tracker).not.toContainText(name);
  await expect(tokenAt(page, 21, 11)).toHaveCount(0);
});

test('Class: Vanguard: heroes built from a class show their class and level, with their traits in the tooltip (H2.1 PR 1)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Class: Vanguard');

  const kestrel = page.locator('app-encounter-tracker tr', { hasText: 'Kestrel' }).locator('.profile-name');
  await expect(kestrel).toHaveText('Ranger 1');
  await expect(kestrel).toHaveAttribute('title', /Keen Eyes: /);
  const bram = page.locator('app-encounter-tracker tr', { hasText: 'Bram' }).locator('.profile-name');
  await expect(bram).toHaveText('Vanguard 1');
  await expect(bram).toHaveAttribute('title', /Steadfast: /);
  // The class's level-1 abilities are on the action bar.
  await expect(page.locator('.action-bar')).toContainText('Planning for Bram');
  await expect(page.locator('.action-bar .ability-btn', { hasText: 'Shield Bash' })).toBeVisible();
});

test('Class: Rogue: the Rogue starts Hidden, with Ambusher in its trait tooltip (H2.1 PRs 2, 2b)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Class: Rogue');
  await fitMap(page);

  const wrenRow = page.locator('app-encounter-tracker tr', { hasText: 'Wren' });
  const wren = wrenRow.locator('.profile-name');
  await expect(wren).toHaveText('Rogue 1');
  await expect(wren).toHaveAttribute('title', /Ambusher: \+2 more to hit and \+2 damage when attacking from hiding\./);
  await expect(wren).not.toHaveAttribute('title', /Coming soon/);
  await expect(wrenRow.locator('[data-condition="hidden"]')).toContainText('Hidden');
  await expect(tokenAt(page, 13, 3)).toHaveClass(/hidden-token/);
  // The Rogue's level-1 abilities: Hide and Envenom.
  await tokenAt(page, 13, 3).click();
  await expect(page.locator('.action-bar')).toContainText('Planning for Wren');
  await expect(page.locator('.action-bar .ability-btn', { hasText: 'Envenom' })).toBeVisible();
});

test('Veterans: the level-7 Ranger walks in and Volleys three enemies (H2.1 PR 1)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Veterans');
  await expect(page.locator('app-encounter-tracker tr', { hasText: 'Kestrel' }).locator('.profile-name')).toHaveText('Ranger 7');

  // Kestrel (11,2): 7 movement at level 7 and 5 AP. Walk 7 south (1 AP), then Volley (4 AP, 3 targets within 8).
  const actionBar = page.locator('.action-bar');
  await tokenAt(page, 11, 2).click();
  await expect(actionBar).toContainText('Planning for Kestrel');
  await cell(page, 11, 9).click();
  await expect(page.locator('.planned-action-display')).toContainText('Move to (11, 9)');
  const volley = actionBar.locator('.ability-btn', { hasText: 'Volley' });
  await expect(volley).toContainText('4 AP');
  await volley.click();
  for (const [x, y] of [[7, 14], [13, 14], [10, 15]]) await tokenAt(page, x, y).click();
  await expect(page.locator('.planned-action-display')).toContainText('Volley');
  await expect(actionBar.locator('.ap-budget')).toHaveText(/AP 5\/5/);

  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expect(feedEntries(page).filter({ hasText: /Kestrel's Volley (hits|misses)/ }).first())
    .toBeVisible({ timeout: ROUND_PLAYBACK_TIMEOUT });
});

test('Rescue: a downed hero bleeds out unless an ally stabilizes them (3B.5)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Rescue');
  const tracker = page.locator('app-encounter-tracker');
  const archerRow = tracker.locator('tr', { hasText: 'Archer' });

  await expect(page.locator('[data-ability=stabilize]')).toBeDisabled(); // nobody is down yet

  // Round 1: the Ogre (AI) hits the 1-HP Archer, who goes down instead of dying. Its queued
  // second attack is wasted: finishing blows have to be planned.
  await page.getByRole('button', { name: /Defend/ }).click();               // the Knight defends
  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expectPlanningRound(page, 2);
  await expect(archerRow).toContainText('DOWN (2)');
  await expect(feedEntries(page).filter({ hasText: 'Archer for' }).filter({ hasText: 'goes down!' })).toHaveCount(1);
  await expect(tokenAt(page, 9, 10)).toHaveClass(/downed-token/);
  await expect(page.locator('.stabilize-hint')).toContainText('Archer is bleeding out');

  // Round 2: the Knight (already next to the Archer) uses the Stabilize button, disabled until now, on them.
  await page.locator('[data-ability=stabilize]').click();
  await tokenAt(page, 9, 10).click();
  await expect(page.locator('.planned-action-display')).toContainText('Stabilize Archer');
  await page.getByRole('button', { name: 'Lock In', exact: true }).click();
  await expect(feedEntries(page).filter({ hasText: 'Knight stabilizes Archer' })).toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });
  await expect(archerRow).toContainText('STABLE', { timeout: ROUND_PLAYBACK_TIMEOUT });
});

test('Abilities: queue Power Strike on an adjacent goblin; it resolves and goes on cooldown (3B.3)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Abilities');

  // Bruiser (9,9) starts next to Goblin 1 (9,8). Its profile gives it Power Strike (3 AP, cooldown 2).
  const actionBar = page.locator('.action-bar');
  await expect(actionBar).toContainText('Planning for Bruiser');
  const strike = actionBar.locator('.ability-btn', { hasText: 'Power Strike' });
  await expect(strike).toContainText('3 AP');
  await strike.click();
  await expect(page.locator('.armed-hint')).toContainText('Power Strike: click an enemy');
  await expect(tokenAt(page, 9, 8)).toHaveClass(/ability-target/);
  await tokenAt(page, 9, 8).click();
  await expect(page.locator('.planned-action-display')).toContainText('Power Strike on Goblin 1');
  await expect(actionBar.locator('.ap-budget')).toHaveText(/AP 3\/4/);
  await expect(strike).toBeDisabled(); // once per round

  // The other two heroes defend.
  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expect(feedEntries(page).filter({ hasText: "Bruiser's Power Strike" })).toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });

  // Round 2: Power Strike is cooling down (2 rounds), so it can't be planned.
  await expectPlanningRound(page, 2);
  await expect(actionBar).toContainText('Planning for Bruiser');
  const strikeNow = page.locator('.action-bar .ability-btn', { hasText: 'Power Strike' });
  await expect(strikeNow).toContainText('⏳ 2');
  await expect(strikeNow).toBeDisabled();
  await expect(page.locator('app-encounter-tracker tr', { hasText: 'Bruiser' }).locator('.cooldown-chip'))
    .toContainText('Power Strike 2');
});

test('Abilities: Cleave both adjacent goblins and Mend the hurt Scout (3B.3)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Abilities');

  // Bruiser (9,9) starts next to Goblin 1 (9,8) and Goblin 2 (10,8). Cleave finds its own targets.
  const actionBar = page.locator('.action-bar');
  await expect(actionBar).toContainText('Planning for Bruiser');
  await actionBar.locator('.ability-btn', { hasText: 'Cleave' }).click();
  await expect(page.locator('.armed-hint')).toContainText('Cleave hits every enemy adjacent');
  await expect(cell(page, 10, 8)).toHaveClass(/ability-range/);
  await page.locator('.armed-confirm', { hasText: 'Use Cleave' }).click();
  await expect(page.locator('.planned-action-display')).toContainText('Cleave');

  // The Skirmisher (10,11) mends the Scout (11,12), who starts on 5 of 12 HP. Clicking the
  // Scout with Mend armed targets them instead of switching to planning for them.
  await tokenAt(page, 10, 11).click();
  await expect(actionBar).toContainText('Planning for Skirmisher');
  await actionBar.locator('.ability-btn', { hasText: 'Mend' }).click();
  await expect(tokenAt(page, 11, 12)).toHaveClass(/ability-target/);
  await tokenAt(page, 11, 12).click();
  await expect(actionBar).toContainText('Planning for Skirmisher');
  await expect(page.locator('.planned-action-display')).toContainText('Mend on Scout');

  await page.getByRole('button', { name: /Lock In All/ }).click();
  // Both starting goblins get their own Cleave line (enemies who walk up in the same tick are hit too).
  for (const goblin of ['Goblin 1', 'Goblin 2'])
    await expect(feedEntries(page).filter({ hasText: new RegExp(`Bruiser's Cleave (hits|misses) ${goblin}\\b`) })).toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });
  await expect(feedEntries(page).filter({ hasText: "Skirmisher's Mend heals Scout for" })).toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });
});

test('Abilities: the Scout walks its full range, Dashes 3 more cells and still shoots (3B.3)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Abilities');

  // Scout (11,12): 8 cells of movement and 5 AP. Walk 8 east, Dash 3 south (on top of the budget), shoot.
  const actionBar = page.locator('.action-bar');
  await tokenAt(page, 11, 12).click();
  await expect(actionBar).toContainText('Planning for Scout');
  await cell(page, 19, 12).click();
  await expect(page.locator('.planned-action-display')).toContainText('Move to (19, 12)');

  await actionBar.locator('.ability-btn', { hasText: 'Dash' }).click();
  await expect(page.locator('.armed-hint')).toContainText('Dash: click a highlighted cell');
  await expect(cell(page, 19, 15)).toHaveClass(/ability-move-range/);
  await expect(cell(page, 19, 16)).not.toHaveClass(/ability-move-range/);
  await cell(page, 19, 15).click();
  await expect(page.locator('.planned-action-display')).toContainText('Dash to (19, 15)');

  // Goblin 3 (14,6) is far away: the click is a ranged attack.
  await tokenAt(page, 14, 6).click();
  await expect(page.locator('.planned-action-display')).toContainText('Ranged Attack on Goblin 3');
  await expect(actionBar.locator('.ap-budget')).toHaveText(/AP 4\/5/);

  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expect(feedEntries(page).filter({ hasText: /Scout moves to \(\d+, \d+\) with Dash/ })).toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });
  await expect(feedEntries(page).filter({ hasText: /Scout (shoots at|'s attack on) Goblin 3/ })).toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });
});

test('Conditions: the Scout Marks a goblin; the chip shows and lasts into the next round, and defenders are Guarded (3B.4)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Conditions');

  // Scout (11,13) has Mark (range 8); Goblin 1 starts at (10,7).
  const actionBar = page.locator('.action-bar');
  await tokenAt(page, 11, 13).click();
  await expect(actionBar).toContainText('Planning for Scout');
  const mark = actionBar.locator('.ability-btn', { hasText: 'Mark' });
  await expect(mark).toHaveAttribute('title', /Applies Marked .* until end of next round/);
  await mark.click();
  await expect(tokenAt(page, 10, 7)).toHaveClass(/ability-target/);
  await tokenAt(page, 10, 7).click();
  await expect(page.locator('.planned-action-display')).toContainText('Mark on Goblin 1');

  // The Bruiser and the Skirmisher defend (unplanned), so they're Guarded.
  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expect(feedEntries(page).filter({ hasText: "Scout's Mark: Goblin 1 is Marked until the end of next round" })).toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });
  await expect(feedEntries(page).filter({ hasText: 'Bruiser is Guarded until the end of the round' })).toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });

  // Round 2: Marked and Exposed are still on Goblin 1 (they last until the end of this round); Guarded is gone.
  await expectPlanningRound(page, 2);
  const goblinRow = page.locator('app-encounter-tracker tr', { hasText: 'Goblin 1' });
  await expect(goblinRow.locator('.chip[data-condition="marked"]')).toContainText('this round');
  await expect(goblinRow.locator('.chip[data-condition="exposed"]')).toBeVisible();
  // (Only Guarded is checked: Goblin 2's Envenom may have Poisoned the Bruiser.)
  await expect(page.locator('app-encounter-tracker tr', { hasText: 'Bruiser' }).locator('.chip[data-condition="guarded"]')).toHaveCount(0);
});

test('Crowd Control: the Scout Entangles a goblin; it is Rooted into the next round (3B.4 PR 3)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Crowd Control');

  // Scout (11,13) has Entangle (range 6, no roll); Goblin 1 starts at (9,9).
  const actionBar = page.locator('.action-bar');
  await tokenAt(page, 11, 13).click();
  await expect(actionBar).toContainText('Planning for Scout');
  const entangle = actionBar.locator('.ability-btn', { hasText: 'Entangle' });
  await expect(entangle).toHaveAttribute('title', /Applies Rooted \(can't move\)/);
  await entangle.click();
  await tokenAt(page, 9, 9).click();
  await expect(page.locator('.planned-action-display')).toContainText('Entangle on Goblin 1');

  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expect(feedEntries(page).filter({ hasText: "Scout's Entangle: Goblin 1 is Rooted until the end of next round" }))
    .toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });

  // Round 2: the chip is still on Goblin 1 (it lasts until the end of this round).
  await expectPlanningRound(page, 2);
  await expect(page.locator('app-encounter-tracker tr', { hasText: 'Goblin 1' }).locator('.chip[data-condition="rooted"]'))
    .toContainText('this round');
});

test('Reactions: stepping away from the Brute draws an opportunity attack; a Disengage draws none (3B.6)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Reactions');

  // Bruiser (9,10) next to the Brute (9,9); Skirmisher (11,10) next to Goblin 1 (11,9); Scout (13,11) next to Goblin 2.
  // The AI enemies all attack the hero next to them, so none of them moves and each can react.
  const actionBar = page.locator('.action-bar');
  await expect(actionBar).toContainText('Planning for Bruiser');
  // The move preview marks cells that step out of the Brute's reach.
  await expect(cell(page, 9, 12)).toHaveClass(/threatened/);
  await expect(cell(page, 9, 12)).toHaveAttribute('title', /opportunity attack from Brute/);
  await expect(cell(page, 8, 10)).not.toHaveClass(/threatened/); // still next to the Brute
  await cell(page, 9, 12).click();
  await expect(page.locator('.planned-action-display')).toContainText('Move to (9, 12)');

  // The Skirmisher Disengages away from Goblin 1 instead (2 AP): no threat shown while it's armed.
  await tokenAt(page, 11, 10).click();
  await expect(actionBar).toContainText('Planning for Skirmisher');
  await expect(cell(page, 11, 12)).toHaveClass(/threatened/);
  await page.getByTestId('disengage-toggle').click();
  await expect(page.getByTestId('disengage-hint')).toBeVisible();
  await expect(cell(page, 11, 12)).not.toHaveClass(/threatened/);
  await cell(page, 11, 12).click();
  await expect(page.locator('.planned-action-display')).toContainText('Disengage to (11, 12)');
  await expect(actionBar.locator('.ap-budget')).toHaveText(/AP 2\/5/); // the Skirmisher has 5 AP

  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expect(feedEntries(page).filter({ hasText: 'Round 1 Resolution' })).toHaveCount(1);
  await expect(feedEntries(page).filter({ hasText: "Brute's opportunity attack on Bruiser" })).toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });
  await expect(feedEntries(page).filter({ hasText: 'Skirmisher disengages to (11, 12)' })).toHaveCount(1);
  await expect(feedEntries(page).filter({ hasText: 'opportunity attack on Skirmisher' })).toHaveCount(0);
  await expectPlanningRound(page, 2);
  await expect(page.locator('app-round-timeline tr', { hasText: 'Bruiser' }).locator('.provoked')).toHaveCount(1);
});

test('Reactions: Brace ends the queue and goes unused; Overwatch shoots the Goblin Archer as it walks in (3B.6 PR 2)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Reactions');

  // The Bruiser braces: queued at once, with no target, and nothing can follow it.
  const actionBar = page.locator('.action-bar');
  await expect(actionBar).toContainText('Planning for Bruiser');
  const brace = actionBar.locator('.ability-btn', { hasText: 'Brace' });
  await expect(brace).toHaveAttribute('title', /Reacts when an enemy steps into reach/);
  await brace.click();
  await expect(page.locator('.planned-action-display')).toContainText('Brace');
  await expect(page.getByTestId('watching-hint')).toContainText('nothing can follow a prepared reaction');
  await expect(actionBar.locator('.ability-btn', { hasText: 'Power Strike' })).toBeDisabled();

  // The Scout takes up Overwatch: the Goblin Archer (16,2) walks toward the Skirmisher and comes within 6 cells.
  await tokenAt(page, 13, 11).click();
  await expect(actionBar).toContainText('Planning for Scout');
  await actionBar.locator('.ability-btn', { hasText: 'Overwatch' }).click();
  await expect(page.locator('.planned-action-display')).toContainText('Overwatch');

  await page.getByRole('button', { name: /Lock In All/ }).click();
  for (const line of ['Bruiser prepares Brace', 'Scout prepares Overwatch', "Bruiser's Brace goes unused"])
    await expect(feedEntries(page).filter({ hasText: line })).toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });
  await expect(feedEntries(page).filter({ hasText: /Scout's Overwatch (hits|misses) Goblin Archer/ })).toHaveCount(1);
  await expectPlanningRound(page, 2);
  // Brace is on cooldown now, though it never fired.
  await tokenAt(page, 9, 10).click();
  await expect(actionBar).toContainText('Planning for Bruiser');
  await expect(actionBar.locator('.ability-btn', { hasText: 'Brace' })).toBeDisabled();
});


test('Reactions (3B.6 PR 3): the Bruiser intercepts the swing meant for the Skirmisher; the Brute readies Parry', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Reactions');

  // The Bruiser (9,10) prepares Intercept: an attack trigger, queued at once like Brace.
  const actionBar = page.locator('.action-bar');
  await expect(actionBar).toContainText('Planning for Bruiser');
  const intercept = actionBar.locator('.ability-btn', { hasText: 'Intercept' });
  await expect(intercept).toHaveAttribute('title', /Reacts when an ally within 1 cell is attacked/);
  await intercept.click();
  await expect(page.locator('.planned-action-display')).toContainText('Intercept');

  // The Skirmisher steps from (11,10) to (10,10), next to the Bruiser and still next to Goblin 1 (no opportunity attack).
  // Goblin 1's swing at her in tick 1 is the first attack on an ally next to the Bruiser, so he takes it.
  await tokenAt(page, 11, 10).click();
  await expect(actionBar).toContainText('Planning for Skirmisher');
  await cell(page, 10, 10).click();

  await page.getByRole('button', { name: /Lock In All/ }).click();
  for (const line of ['Bruiser prepares Intercept', "Bruiser intercepts Goblin 1's attack on Skirmisher", 'Brute prepares Parry'])
    await expect(feedEntries(page).filter({ hasText: line })).toHaveCount(1, { timeout: ROUND_PLAYBACK_TIMEOUT });
  // The intercepted attack names the Bruiser as its target.
  await expect(feedEntries(page).filter({ hasText: /Goblin 1 (strikes|swings at) Bruiser/ }).first()).toBeVisible();
  await expect(feedEntries(page).filter({ hasText: /Goblin 1 (strikes|swings at) Skirmisher/ })).toHaveCount(1); // only its 2nd swing
  await expectPlanningRound(page, 2);
});

test('Stamina rules: the checkbox, the forecast, and stamina spent after a round (stamina prototype PR 2)', async ({ browser }) => {
  const page = await newActor(browser);
  const checkbox = page.getByTestId('stamina-rules');
  await checkbox.check();
  await startQuickBattle(page, 'Class: Vanguard');
  await fitMap(page);
  await expect(page.getByTestId('stamina-badge')).toBeVisible();

  const bar = page.locator('.action-bar');
  await expect(bar).toContainText('Planning for Bram');
  await expect(bar.getByRole('button', { name: /Defend/ })).toHaveCount(0);
  await expect(page.locator('.lock-in-btn')).toHaveText('Rest');

  // Two attacks cost 3 each: 12 → 6, and no AP is held back.
  await tokenAt(page, 8, 10).click();
  await tokenAt(page, 8, 10).click();
  await expect(page.getByTestId('stamina-forecast')).toContainText('Stamina 12 → 6, then +2 at the end of the round');

  await page.locator('.lock-in-btn').click();
  await expectPlanningRound(page, 2);
  await expect(feedEntries(page).filter({ hasText: /Bram recovers \d+ stamina/ })).toHaveCount(1);
  const bram = page.locator('app-encounter-tracker tr', { hasText: 'Bram' }).getByTestId('tracker-stamina');
  await expect(bram).toHaveAttribute('title', /^Stamina -?\d\/12/); // under 10: at most 6 + 2
  await expect(bram).toHaveText(/^-?\d\/12$/); // and readable without hovering
});

test('Outnumbered: Hold Fast and Break Away with the stamina rules (stamina prototype PR 3)', async ({ browser }) => {
  const page = await newActor(browser);
  await page.getByTestId('stamina-rules').check();
  await startQuickBattle(page, 'Outnumbered');
  await fitMap(page);

  // Bram (7,8), a Vanguard, holds fast; Wren (24,8), a Rogue, breaks away.
  const bar = page.locator('.action-bar');
  await expect(bar).toContainText('Planning for Bram');
  await expect(bar.locator('[data-ability=break_away]')).toHaveCount(0);
  await bar.locator('[data-ability=hold_fast]').click();
  await bar.getByRole('button', { name: 'Use Hold Fast' }).click();
  await expect(page.locator('.planned-action-display')).toContainText('Hold Fast');

  await tokenAt(page, 24, 8).click();
  await expect(bar).toContainText('Planning for Wren');
  await expect(bar.locator('[data-ability=hold_fast]')).toHaveCount(0);
  await bar.locator('[data-ability=break_away]').click();
  await cell(page, 21, 8).click();
  await expect(page.locator('.planned-action-display')).toContainText('Break Away to (21, 8)');

  await page.getByRole('button', { name: /Lock In All/ }).click();
  await expectPlanningRound(page, 2);
  await expect(feedEntries(page).filter({ hasText: "Bram uses Hold Fast (can't be Staggered this round)" })).toHaveCount(1); // already full
  await expect(feedEntries(page).filter({ hasText: 'Wren moves to (21, 8) with Break Away' })).toHaveCount(1);
});

test('Skirmish: the party escapes off the map edge, one now and two later, and the battle is a Retreat (H2.2 PR 3a)', async ({ browser }) => {
  const page = await newActor(browser);
  await startQuickBattle(page, 'Skirmish');
  await fitMap(page);

  const bar = page.locator('.action-bar');
  const escape = bar.getByTestId('escape');
  const row = (name: string) => page.locator('app-encounter-tracker tr', { hasText: name });
  const token = (name: string) => page.locator(`.token[title^="${name}"]`);

  // Round 1: all three walk from row 2 to the top edge (the goblins start on row 14); the Bruiser leaves straight away.
  await expect(bar).toContainText('Planning for Bruiser');
  await expect(escape).toBeDisabled();
  await cell(page, 8, 0).click();
  await escape.click();
  await expect(page.locator('.planned-action-display')).toContainText('Escape');
  await expect(page.getByTestId('escape-hint')).toBeVisible();
  for (const [name, x] of [['Skirmisher', 10], ['Scout', 12]] as const) {
    await tokenAt(page, x, 2).click();
    await expect(bar).toContainText(`Planning for ${name}`);
    await cell(page, x, 0).click();
  }
  await page.getByRole('button', { name: /Lock In All/ }).click();

  // He's gone from the board, the tracker says so, and the battle goes on.
  await expectPlanningRound(page, 2);
  await expect(feedEntries(page).filter({ hasText: 'Bruiser escapes off the map' })).toHaveCount(1);
  await expect(row('Bruiser')).toContainText('ESCAPED');
  await expect(token('Bruiser')).toHaveCount(0);
  await expect(token('Scout')).toHaveCount(1);

  // Round 2: the others follow, before any goblin can stop them.
  for (const x of [10, 12]) {
    await tokenAt(page, x, 0).click();
    await escape.click();
  }
  await page.getByRole('button', { name: /Lock In All/ }).click();
  const result = page.locator('.result-card');
  await expect(result.locator('.headline')).toHaveText('Retreat', { timeout: ROUND_PLAYBACK_TIMEOUT });
  await expect(result.locator('.detail')).toContainText('The party got away in round 2');
});
