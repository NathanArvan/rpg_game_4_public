import { defineConfig, devices } from '@playwright/test';

/**
 * E2E tests run against an already-running stack (docker compose, or API + `npm start` on the host).
 * Point at a different host with E2E_BASE_URL.
 */
export default defineConfig({
  testDir: './tests',
  // Tests run side by side against the one server: each registers its own users and opens its own session, and seeded
  // dice depend only on the seed and the round number (DiceSetup.RoundSeededDice), so they don't see each other.
  // E2E_WORKERS=1 runs them one at a time.
  fullyParallel: true,
  workers: Number(process.env.E2E_WORKERS ?? 3),
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  timeout: 180_000,
  expect: { timeout: 10_000 },
  reporter: process.env.CI ? [['list'], ['html', { open: 'never' }]] : [['list'], ['html', { open: 'on-failure' }]],
  use: {
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:4200',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
});
