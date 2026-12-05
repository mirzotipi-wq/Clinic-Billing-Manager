import { expect, test } from '@playwright/test'

test('shows a pending check, reports the result, and recovers after a failed recheck', async ({ page }) => {
  let releaseFirstCheck!: () => void
  const firstCheck = new Promise<void>(resolve => { releaseFirstCheck = resolve })
  let requests = 0

  await page.route('**/api/health', async route => {
    requests += 1
    if (requests === 1) await firstCheck
    if (requests === 2) {
      await route.fulfill({ status: 503, json: { status: 'unavailable' } })
    } else {
      await route.fulfill({ json: { status: 'ok' } })
    }
  })

  await page.goto('/health')
  await expect(page.getByRole('heading', { name: 'Service health' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Checking…' })).toBeDisabled()
  releaseFirstCheck()
  await expect(page.getByText('Online', { exact: true })).toBeVisible()

  await page.getByRole('button', { name: 'Check again' }).click()
  await expect(page.getByRole('status')).toContainText('HTTP 503')
  await page.getByRole('button', { name: 'Retry check' }).click()
  await expect(page.getByText('Online', { exact: true })).toBeVisible()
  expect(requests).toBe(3)
})

test('rejects an unexpected response from a reachable service', async ({ page }) => {
  await page.route('**/api/health', route => route.fulfill({ json: { status: 'starting' } }))
  await page.goto('/health')
  await expect(page.getByRole('status')).toContainText('unexpected health response')
  await expect(page.getByRole('button', { name: 'Retry check' })).toBeEnabled()
})
