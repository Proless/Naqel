import { defineConfig } from '@playwright/test'
import { workers } from './e2e/servers'

// Runs against servers that deploy/docker/e2e-web.sh starts from the image. The specs run at once, NAQEL_WORKERS of them,
// and the tests of one after another, but for a spec that says its tests may run at once too
export default defineConfig({
  testDir: 'e2e',
  globalSetup: './e2e/global-setup.ts',
  outputDir: process.env.NAQEL_RESULTS ?? 'test-results',
  reporter: 'list',
  timeout: 30_000,
  workers,
  use: {
    browserName: 'chromium',
    viewport: { width: 1280, height: 800 },
    trace: 'off',
    screenshot: 'only-on-failure',
  },
})
