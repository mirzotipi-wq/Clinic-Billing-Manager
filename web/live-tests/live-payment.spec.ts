import { expect, test, type APIRequestContext, type Page } from '@playwright/test'

type Audit = {
  status: 'attributed'
  audit: {
    providerReference: string
    invoiceReference: string
    actorId: string
    actorDisplayName: string
    matchedAtUtc: string
    reason: string
  }
}

async function read(request: APIRequestContext, path: string) {
  const response = await request.get(path)
  expect(response.status(), `${path} must be readable by signed-in staff`).toBe(200)
  expect(response.headers()['cache-control']).toContain('no-store')
  return response.json()
}

async function signIn(page: Page, role: 'receptionist' | 'reviewer') {
  const password = process.env[`CLINIC_${role.toUpperCase()}_PASSWORD`]
  if (!password) throw new Error(`Set CLINIC_${role.toUpperCase()}_PASSWORD for the disposable live stack`)
  await expect(page.getByRole('heading', { name: 'Staff sign in', exact: true })).toBeVisible()
  await page.getByLabel('Username', { exact: true }).fill(`${role}.demo`)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Payments', exact: true })).toBeVisible()
  await expect(page.getByText(role === 'receptionist' ? 'Alex Receptionist' : 'Riley Reviewer', { exact: true })).toBeVisible()
}

async function billingSnapshot(request: APIRequestContext) {
  return {
    invoices: await read(request, '/api/invoices'),
    payments: await read(request, '/api/payments'),
    audit: await read(request, '/api/payments/BROWSER-075/audit'),
  }
}

// No routes are mocked here. CI runs this against its disposable, migrated SQL Server stack
// after the Python integration checks have established INV-100's $40.00 balance.
test('staff can match and review persisted attribution while denied writes leave SQL state unchanged', async ({ page, browser }) => {
  await page.goto('/')
  await signIn(page, 'receptionist')
  const balance = page.getByRole('table', { name: 'Invoice balances' })
    .getByRole('row').filter({ has: page.getByRole('rowheader', { name: 'INV-100', exact: true }) })
    .getByRole('cell').last()
  await expect(balance).toHaveText('$40.00')

  const providerReference = 'BROWSER-125'
  const register = page.getByRole('table', { name: 'Payment register' })
  const receipt = register.getByRole('rowheader', { name: providerReference, exact: true })
  await expect(receipt).toHaveCount(0)
  await page.getByLabel('Provider reference', { exact: true }).fill(providerReference)
  await page.getByLabel('Amount (CAD)', { exact: true }).fill('1.25')
  await page.getByLabel('Invoice (optional)').selectOption('INV-100')
  const submit = page.getByRole('button', { name: 'Import payment', exact: true })
  await submit.click()
  await expect(page.getByRole('status')).toContainText('Imported BROWSER-125.')
  await expect(balance).toHaveText('$38.75')
  await submit.click()
  await expect(page.getByRole('status')).toContainText('Already imported BROWSER-125.')
  await page.reload()
  await expect(balance).toHaveText('$38.75')
  await expect(receipt).toHaveCount(1)

  const unmatchedReference = 'BROWSER-075'
  const reason = 'Fictional receipt confirms INV-100'
  const auditPath = `/api/payments/${unmatchedReference}/audit`
  const allocation = register.getByRole('row').filter({
    has: page.getByRole('rowheader', { name: unmatchedReference, exact: true }),
  })
  await expect(allocation).toHaveCount(0)
  await page.getByLabel('Provider reference', { exact: true }).fill(unmatchedReference)
  await page.getByLabel('Amount (CAD)', { exact: true }).fill('0.75')
  const importInvoice = page.getByLabel('Invoice (optional)')
  await importInvoice.selectOption('')
  await submit.click()
  await expect(page.getByRole('status')).toContainText('Imported BROWSER-075. Awaiting an invoice match.')
  await expect(allocation.getByRole('cell', { name: 'Unmatched', exact: true })).toBeVisible()
  await expect(balance).toHaveText('$38.75')
  expect(await read(page.request, auditPath)).toEqual({ status: 'not_manually_matched', audit: null })

  await allocation.getByRole('button', { name: 'Match BROWSER-075', exact: true }).click()
  await page.getByLabel('Invoice to match').selectOption('INV-100')
  await page.getByLabel('Reason for matching', { exact: true }).fill(reason)
  const beforeMatch = Date.now()
  await page.getByRole('button', { name: 'Confirm match', exact: true }).click()
  await expect(page.getByRole('status')).toContainText('Matched BROWSER-075. INV-100 has $38.00 outstanding.')
  const afterMatch = Date.now()
  await expect(balance).toHaveText('$38.00')

  const original: Audit = await read(page.request, auditPath)
  expect(original).toEqual({ status: 'attributed', audit: {
    providerReference: unmatchedReference, invoiceReference: 'INV-100',
    actorId: 'staff-receptionist', actorDisplayName: 'Alex Receptionist',
    matchedAtUtc: expect.any(String), reason,
  } })
  const matchedAt = Date.parse(original.audit.matchedAtUtc)
  expect(matchedAt).toBeGreaterThanOrEqual(beforeMatch)
  expect(matchedAt).toBeLessThanOrEqual(afterMatch)
  expect(original.audit.matchedAtUtc).toMatch(/(?:Z|\+00:00)$/)
  await allocation.getByRole('button', { name: 'View match history BROWSER-075', exact: true }).click()
  const history = page.getByRole('region', { name: 'Match history: BROWSER-075', exact: true })
  await expect(history).toContainText('Alex Receptionist')
  await expect(history).toContainText('staff-receptionist')
  await expect(history).toContainText(reason)
  await expect(history.locator('time')).toHaveAttribute('datetime', original.audit.matchedAtUtc)
  await expect(history.locator('time')).toContainText('UTC')
  await page.getByRole('button', { name: 'Close history', exact: true }).click()

  await expect(importInvoice).toHaveValue('')
  await submit.click()
  await expect(page.getByRole('status')).toContainText('Already imported BROWSER-075. INV-100 has $38.00 outstanding.')
  expect(await read(page.request, auditPath)).toEqual(original)
  await page.reload()
  await expect(balance).toHaveText('$38.00')
  await expect(allocation).toHaveCount(1)
  await expect(allocation.getByRole('cell', { name: 'INV-100', exact: true })).toBeVisible()
  await expect(allocation.getByRole('cell', { name: 'Applied', exact: true })).toBeVisible()
  expect(await read(page.request, auditPath)).toEqual(original)

  await page.getByRole('button', { name: 'Sign out', exact: true }).click()
  await expect(page.getByRole('table', { name: 'Payment register' })).toHaveCount(0)
  await signIn(page, 'reviewer')
  await expect(page.getByText(/Read-only access:/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Import payment', exact: true })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /^Match / })).toHaveCount(0)
  await allocation.getByRole('button', { name: 'View match history BROWSER-075', exact: true }).click()
  await expect(history).toContainText('Alex Receptionist')
  await expect(history).toContainText(reason)
  await expect(history.locator('time')).toHaveAttribute('datetime', original.audit.matchedAtUtc)
  await expect(balance).toHaveText('$38.00')

  const beforeDenied = await billingSnapshot(page.request)
  const deniedBodies = [
    { path: '/api/payments/import', data: { providerReference: 'DENIED-BROWSER', amountCents: 1 } },
    { path: '/api/payments/BROWSER-075/match', data: { invoiceReference: 'INV-100', reason: 'Rejected reviewer change' } },
  ]
  for (const { path, data } of deniedBodies) {
    const response = await page.request.post(path, { data })
    expect(response.status()).toBe(403)
    expect(await response.json()).toEqual({ code: 'access_denied' })
  }

  const anonymous = await browser.newContext({ baseURL: new URL(page.url()).origin })
  try {
    for (const path of ['/api/invoices', '/api/payments', auditPath]) {
      const response = await anonymous.request.get(path)
      expect(response.status()).toBe(401)
      expect(await response.json()).toEqual({ code: 'authentication_required' })
    }
    for (const { path, data } of deniedBodies) {
      const response = await anonymous.request.post(path, { data })
      expect(response.status()).toBe(401)
      expect(await response.json()).toEqual({ code: 'authentication_required' })
    }
  } finally {
    await anonymous.close()
  }
  expect(await billingSnapshot(page.request)).toEqual(beforeDenied)
  expect(await read(page.request, auditPath)).toEqual(original)
  await page.reload()
  await expect(balance).toHaveText('$38.00')
  await expect(allocation).toHaveCount(1)
})
