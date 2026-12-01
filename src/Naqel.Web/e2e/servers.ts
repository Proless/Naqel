/** The servers the tests run against, which tools/docker/e2e-web.sh starts. */
export const servers = {
  open: process.env.NAQEL_OPEN ?? 'http://localhost:8080',
  protected: process.env.NAQEL_PROTECTED ?? 'http://localhost:8081',
  password: process.env.NAQEL_PASSWORD ?? 'e2e-password',
  // Folders in the open server's container: one with a file in it, and one to save to
  input: '/e2e/in',
  output: '/e2e/out',
}

/** Where screenshots for people to look at go, as well as the failures'. */
export const screenshots = `${process.env.NAQEL_RESULTS ?? 'test-results'}/screenshots`
