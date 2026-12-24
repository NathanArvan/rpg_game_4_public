import { expect, test } from '@playwright/test';

/**
 * The Scene Lab (/lab, docs/design/SCENE_LAB.md): hand-written scenes on the real combat layout. No API needed.
 * (📋 Copy round is dev-build only, so it's covered by unit tests, not here.)
 */

test('Scene Lab: scenes, beats, compare mode and focus', async ({ page }) => {
  await page.goto('/preview'); // the old sandbox redirects to the lab's kitchen-sink scene
  await expect(page).toHaveURL(/\/lab\?scene=preview-field/);
  await expect(page.getByTestId('lab-title')).toHaveText('Preview Field (kitchen sink)');

  // Jump to the opportunity attack's log beat (its card, landing and log line are beats of their own): it plays and holds there.
  const beat = page.locator('[data-testid^=lab-beat-]').filter({ hasText: "Goblin 1's opportunity attack on Zara Forge" });
  await beat.click();
  await expect(beat).toHaveClass(/current/);
  await expect(page).toHaveURL(/beat=\d+/);
  await expect(page.locator('app-feed')).toContainText("Goblin 1's opportunity attack on Zara Forge");

  // Compare elevation: one lettered pane per variant, the current look first.
  await page.getByTestId('lab-compare-elevation').click();
  await expect(page).toHaveURL(/compare=elevation/);
  const panes = page.locator('app-compare-pane');
  await expect(panes).toHaveCount(2);
  await expect(panes.first()).toContainText('A');
  await expect(panes.first()).toContainText('current');

  // Follow one combatant: the others are dimmed.
  await page.getByTestId('lab-compare-elevation').click(); // stop comparing
  await page.getByTestId('lab-focus').selectOption({ label: 'Isolde Blade' });
  await expect(page).toHaveURL(/focus=c2/);
  await expect(page.locator('.token.review-dimmed').first()).toBeVisible();
});

test('Scene Lab: the end of a battle and its report, with no server (H2.2b)', async ({ page }) => {
  await page.goto('/lab?scene=battle-end');
  await expect(page.locator('.result-card app-battle-summary tbody tr')).toHaveCount(3);
  await expect(page.locator('.result-card app-insight-list')).toContainText('Kestrel: High ground turned 2 misses into hits.');
  await page.getByTestId('lab-scene-battle-report').click();
  await expect(page.locator('[data-insights=Bram] li')).toHaveCount(2); // the report has them all (PR 3)
  await page.getByTestId('lab-scene-battle-report-fogged').click();
  await expect(page.locator('app-battle-report-view [data-combatant="Unseen enemies"]')).toBeVisible();
});
