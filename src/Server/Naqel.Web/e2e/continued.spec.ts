import { expect, test } from '@playwright/test'
import { job } from './jobs'
import { screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.open })

// A torrent file that finished downloading continued as a torrent (10c): both jobs say how they're linked, and one
// that couldn't continue says why. The list is answered here, with the jobs as the server links them.
const jobs = [
  job('d1', 'Completed', 'https://example.test/film.torrent', 'film.torrent', 20e3, 20e3, 0, { engine: 'naqel', completed: new Date().toISOString(), data: { continuedAs: 't1' } }),
  job('t1', 'Transferring', 'location://downloads/film.torrent', 'film.mkv', 400e6, 1.4e9, 3e6, { engine: 'bittorrent', resolver: 'bittorrent', data: { continuedFrom: 'd1' } }),
  job('d2', 'Completed', 'https://example.test/other.torrent', 'other.torrent', 20e3, 20e3, 0, {
    engine: 'naqel',
    destination: 'location://cloud/',
    completed: new Date().toISOString(),
    data: { followUpProblem: 'other.torrent: BitTorrent can only save to folder locations' },
  }),
]

test("a torrent file's download links to the torrent it continued as, and back", async ({ page }) => {
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
  await page.goto('/transfers')

  await page.locator('[data-job="d1"]').getByRole('button', { name: 'film.torrent', exact: true }).click()
  const details = page.getByTestId('details')
  await expect(details.getByTestId('continued-as')).toHaveText('film.mkv')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/continued-as.png` })

  await details.getByTestId('continued-as').getByRole('button', { name: 'film.mkv' }).click()
  await expect(page.getByRole('complementary', { name: 'film.mkv' })).toBeVisible()
  await expect(details.getByTestId('continues')).toHaveText('film.torrent')
  await details.getByTestId('continues').getByRole('button', { name: 'film.torrent' }).click()
  await expect(page.getByRole('complementary', { name: 'film.torrent' })).toBeVisible()
})

test("a torrent file that couldn't continue says why", async ({ page }) => {
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
  await page.goto('/transfers')

  await page.locator('[data-job="d2"]').getByRole('button', { name: 'other.torrent', exact: true }).click()
  await expect(page.getByTestId('details').getByTestId('hand-over-problem')).toContainText('BitTorrent can only save to folder locations')
  await expect(page.getByTestId('details').getByTestId('continued-as')).toHaveCount(0)
})
