import { defineConfig } from '@playwright/test';

// Browser smoke tests (SM-07, D97). Prerequisite, explicit and separate: bash scripts/e2e-db-reset.sh --confirm-reset
// Playwright starts and stops its own API (127.0.0.1:5181, database skillmatch_e2e) and Vite (127.0.0.1:5175); it never reuses
// or stops another server. Uses installed Google Chrome by default; set PW_CHANNEL=chromium after `npx playwright install chromium`.
const channel = process.env.PW_CHANNEL === 'chromium' ? undefined : (process.env.PW_CHANNEL ?? 'chrome');

export default defineConfig({
  testDir: './e2e',
  fullyParallel: false,
  workers: 1, // tests share one database and run sequentially
  retries: 0,
  timeout: 60_000,
  expect: { timeout: 15_000 },
  outputDir: 'test-results',
  reporter: [['list'], ['html', { open: 'never', outputFolder: 'playwright-report' }]],
  use: {
    baseURL: 'http://127.0.0.1:5175',
    channel,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  webServer: [
    {
      command: 'bash ../../scripts/e2e-api.sh',
      url: 'http://127.0.0.1:5181/api/health',
      reuseExistingServer: false,
      timeout: 180_000,
      stdout: 'ignore',
      stderr: 'pipe',
    },
    {
      command: 'node node_modules/vite/bin/vite.js --config vite.e2e.config.ts',
      url: 'http://127.0.0.1:5175',
      reuseExistingServer: false,
      timeout: 60_000,
    },
  ],
});
