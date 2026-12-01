import { defineConfig } from '@playwright/test'

// Runs against servers that tools/docker/e2e-web.sh starts from the image: NAQEL_OPEN without a password, and
// NAQEL_PROTECTED with the password in NAQEL_PASSWORD
export default defineConfig({
  testDir: 'e2e',
  globalSetup: './e2e/global-setup.ts',
  outputDir: process.env.NAQEL_RESULTS ?? 'test-results',
  reporter: 'list',
  timeout: 30_000,
  workers: 1,
  use: {
    browserName: 'chromium',
    viewport: { width: 1280, height: 800 },
    trace: 'off',
    screenshot: 'only-on-failure',
  },
})
