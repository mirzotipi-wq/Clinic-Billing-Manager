import { expect, test, type Page } from '@playwright/test'
import { mockStaff, receptionist, reviewer, signIn } from './staff-fixtures'

const invoices = [{ invoiceReference: 'INV-100', totalCents: 10000, outstandingCents: 4000 }]
const payment = { providerReference: 'STAFF-060', amountCents: 6000, invoiceReference: 'INV-100',
  status: 'applied', outstandingCents: 4000 }
const audit = { providerReference: 'STAFF-060', invoiceReference: 'INV-100', actorId: receptionist.id,
  actorDisplayName: receptionist.displayName, matchedAtUtc: '2026-12-05T02:00:00+00:00',
  reason: 'Fictional receipt confirms the selected invoice.' }

async function lists(page: Page) {
  await page.route('**/api/invoices', route => route.fulfill({ json: invoices }))
  await page.route('**/api/payments', route => route.fulfill({ json: [payment] }))
}

test('signs in individually, recovers from invalid credentials and removes records before sign-out completes', async ({ page }) => {
  const auth = await mockStaff(page, null)
  await lists(page)
  let billingReads = 0
  page.on('request', request => { if (/\/api\/(invoices|payments)$/.test(request.url())) billingReads += 1 })
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Staff sign in' })).toBeVisible()
  expect(billingReads).toBe(0)
  await page.getByLabel('Username', { exact: true }).fill('  receptionist.demo  ')
  await page.getByLabel('Password', { exact: true }).fill('wrong-password')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(page.getByRole('alert')).toContainText('username or password was not accepted')
  await expect(page.getByLabel('Password', { exact: true })).toHaveValue('')
  expect(billingReads).toBe(0)
  await signIn(page)
  await expect(page.getByText('Alex Receptionist', { exact: true })).toBeVisible()
  await expect(page.getByRole('rowheader', { name: 'STAFF-060', exact: true })).toBeVisible()
  await expect.poll(auth.tokenCount).toBeGreaterThanOrEqual(2)

  let release!: () => void
  const blockedLogout = new Promise<void>(resolve => { release = resolve })
  await page.route('**/api/auth/logout', async route => {
    expect(route.request().headers()['x-csrf-token']).toContain('staff-receptionist-csrf-')
    await blockedLogout
    await route.fulfill({ status: 204 })
  })
  await page.getByRole('button', { name: 'Sign out', exact: true }).click()
  await expect(page.getByRole('status')).toHaveText('Signing out…')
  await expect(page.getByRole('table', { name: 'Payment register' })).toHaveCount(0)
  release()
  await expect(page.getByRole('heading', { name: 'Staff sign in' })).toBeVisible()
  await expect(page.getByRole('status')).toHaveText('You have signed out.')
  expect(await page.evaluate(() => ({ local: localStorage.length, session: sessionStorage.length })))
    .toEqual({ local: 0, session: 0 })
})

test('reviewer sees immutable attribution, legacy evidence and no-manual-match state without write controls', async ({ page }) => {
  await mockStaff(page, reviewer)
  await page.route('**/api/invoices', route => route.fulfill({ json: invoices }))
  await page.route('**/api/payments', route => route.fulfill({ json: [payment,
    { ...payment, providerReference: 'LEGACY-060' },
    { ...payment, providerReference: 'UNMATCHED-060', invoiceReference: null, status: 'unmatched', outstandingCents: null },
  ] }))
  await page.route('**/api/payments/*/audit', route => {
    const reference = route.request().url().split('/').at(-2)
    return route.fulfill({ json: reference === 'STAFF-060' ? { status: 'attributed', audit }
      : { status: reference === 'LEGACY-060' ? 'legacy' : 'not_manually_matched', audit: null } })
  })
  await page.goto('/')
  await expect(page.getByText(/Read-only access:/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Import payment', exact: true })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /^Match / })).toHaveCount(0)
  await page.getByRole('button', { name: 'View match history STAFF-060', exact: true }).click()
  const history = page.getByRole('region', { name: 'Match history: STAFF-060', exact: true })
  await expect(history).toContainText('Alex Receptionist')
  await expect(history).toContainText('staff-receptionist')
  await expect(history).toContainText('2026-12-05 02:00:00.000 UTC')
  await expect(history).toContainText(audit.reason)
  await page.getByRole('button', { name: 'Close history', exact: true }).click()
  await expect(page.getByRole('button', { name: 'View match history STAFF-060', exact: true })).toBeFocused()
  await page.getByRole('button', { name: 'View match history LEGACY-060', exact: true }).click()
  await expect(page.getByText(/legacy match has no recorded staff identity or timestamp/)).toBeVisible()
  await page.getByRole('button', { name: 'View match history UNMATCHED-060', exact: true }).click()
  await expect(page.getByText(/No manual match has been recorded/)).toBeVisible()
})

test('expired reads clear billing data and a late successful response cannot repopulate it', async ({ page }) => {
  await mockStaff(page)
  let expired = false
  let release!: () => void
  const delayedRead = new Promise<void>(resolve => { release = resolve })
  await page.route('**/api/invoices', route => expired
    ? route.fulfill({ status: 401, json: { code: 'authentication_required' } })
    : route.fulfill({ json: invoices }))
  await page.route('**/api/payments', async route => {
    if (expired) await delayedRead
    await route.fulfill({ json: [payment] })
  })
  await page.goto('/')
  await expect(page.getByRole('rowheader', { name: 'STAFF-060', exact: true })).toBeVisible()
  expired = true
  await page.getByRole('button', { name: 'Refresh records', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Staff sign in' })).toBeVisible()
  await expect(page.getByRole('status')).toContainText('Your session has ended')
  release()
  await expect(page.getByRole('table', { name: 'Payment register' })).toHaveCount(0)
  await expect(page.getByText('Alex Receptionist', { exact: true })).toHaveCount(0)
})

test('an expired payment write requires sign-in and leaves no stale success or records', async ({ page }) => {
  await mockStaff(page)
  await lists(page)
  await page.route('**/api/payments/import', route => route.fulfill({ status: 401, json: { code: 'authentication_required' } }))
  await page.goto('/')
  await page.getByLabel('Provider reference', { exact: true }).fill('EXPIRED-1')
  await page.getByLabel('Amount (CAD)', { exact: true }).fill('1.00')
  await page.getByRole('button', { name: 'Import payment', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Staff sign in' })).toBeVisible()
  await expect(page.getByRole('table', { name: 'Payment register' })).toHaveCount(0)
  await expect(page.getByText(/Imported EXPIRED/)).toHaveCount(0)
})

test('a rejected CSRF token refreshes only on explicit resubmission, without automatically replaying a payment', async ({ page }) => {
  const auth = await mockStaff(page)
  await lists(page)
  const requestTokens: string[] = []
  await page.route('**/api/payments/import', async route => {
    requestTokens.push(route.request().headers()['x-csrf-token'])
    await route.fulfill(requestTokens.length === 1
      ? { status: 400, json: { code: 'invalid_csrf_token' } }
      : { status: 201, json: { ...payment, providerReference: 'TOKEN-1' } })
  })
  await page.goto('/')
  await page.getByLabel('Provider reference', { exact: true }).fill('TOKEN-1')
  await page.getByLabel('Amount (CAD)', { exact: true }).fill('1.00')
  const submit = page.getByRole('button', { name: 'Import payment', exact: true })
  await submit.click()
  await expect(page.getByRole('alert').filter({ hasText: /secure request expired/ })).toBeVisible()
  expect(requestTokens).toHaveLength(1)
  await submit.click()
  await expect(page.getByRole('status')).toContainText('Imported TOKEN-1')
  expect(requestTokens).toHaveLength(2)
  expect(requestTokens[0]).not.toBe(requestTokens[1])
  expect(auth.tokenCount()).toBe(2)
})

test('failed sign-out keeps records hidden and offers a retry without claiming success', async ({ page }) => {
  await mockStaff(page)
  await lists(page)
  let attempts = 0
  await page.route('**/api/auth/logout', route => {
    attempts += 1
    return route.fulfill(attempts === 1 ? { status: 503, json: { code: 'database_unavailable' } } : { status: 204 })
  })
  await page.goto('/')
  await expect(page.getByRole('rowheader', { name: 'STAFF-060', exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Sign out', exact: true }).click()
  await expect(page.getByRole('alert')).toContainText('could not confirm sign-out')
  await expect(page.getByRole('table', { name: 'Payment register' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Retry sign out', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Staff sign in' })).toBeVisible()
})
