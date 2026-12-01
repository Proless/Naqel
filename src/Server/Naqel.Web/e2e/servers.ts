/** The servers the tests run against, which tools/docker/e2e-web.sh starts. */
export const servers = {
  open: process.env.NAQEL_OPEN ?? 'http://localhost:8080',
  protected: process.env.NAQEL_PROTECTED ?? 'http://localhost:8081',
  // A server without a password that a test gives one, so it's used by that test only
  fresh: process.env.NAQEL_FRESH ?? 'http://localhost:8082',
  password: process.env.NAQEL_PASSWORD ?? 'e2e-password',
  // Folders in the open server's container: one with a file in it, and one to save to
  input: '/e2e/in',
  output: '/e2e/out',
}

/** Where screenshots for people to look at go, as well as the failures'. */
export const screenshots = `${process.env.NAQEL_RESULTS ?? 'test-results'}/screenshots`

/** Waits until what animates once (a dialog opening, a drawer sliding in) has finished, before a screenshot. */
export async function settled(page: import('@playwright/test').Page): Promise<void> {
  await page.evaluate(() =>
    Promise.all(
      document
        .getAnimations()
        .filter((animation) => animation.effect?.getComputedTiming().iterations !== Infinity)
        .map((animation) => animation.finished.catch(() => undefined)),
    ),
  )
}
