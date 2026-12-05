import { expect, test, type Page } from '@playwright/test'
import type { Invoice, Payment } from '../src/payments'
import { mockStaff } from './staff-fixtures'

test.beforeEach(async ({ page }) => { await mockStaff(page) })

function invoice(reference: string, cents: number): Invoice {
  return { invoiceReference: reference, totalCents: cents, outstandingCents: cents }
}

async function serveLists(page: Page, invoices: Invoice[], payments: Payment[]) {
  await page.route('**/api/invoices', route => route.fulfill({ json: invoices }))
  await page.route('**/api/payments', route => route.fulfill({ json: payments }))
}

test('imports a partial payment, replays it once and reports a conflict without changing the balance', async ({ page }) => {
  const target = invoice('INV-100', 10000)
  const payments: Payment[] = []
  const requests: unknown[] = []
  await serveLists(page, [target], payments)
  await page.route('**/api/payments/import', async route => {
    expect(route.request().headers()['x-csrf-token']).toContain('staff-receptionist-csrf-')
    requests.push(route.request().postDataJSON())
    if (requests.length === 3) {
      await route.fulfill({ status: 409, json: { code: 'reference_conflict' } })
      return
    }
    if (requests.length === 1) {
      target.outstandingCents = 4000
      payments.push({ providerReference: 'PAY-60', amountCents: 6000, invoiceReference: 'INV-100',
        status: 'applied', outstandingCents: 4000 })
    }
    await route.fulfill({ status: requests.length === 1 ? 201 : 200, json: payments[0] })
  })
  await page.goto('/')
  await page.getByLabel('Provider reference').fill('PAY-60')
  await page.getByLabel('Amount (CAD)').fill('60.00')
  await page.getByLabel('Invoice (optional)').selectOption('INV-100')
  const submit = page.getByRole('button', { name: 'Import payment' })
  const balances = page.getByRole('table', { name: 'Invoice balances' })
  const register = page.getByRole('table', { name: 'Payment register' })
  const request = { providerReference: 'PAY-60', amountCents: 6000, invoiceReference: 'INV-100' }

  await submit.click()
  await expect(page.getByRole('status')).toContainText('Imported PAY-60')
  await expect(balances.getByRole('row', { name: /INV-100/ })).toContainText('$40.00')
  await expect(register.getByRole('row', { name: /PAY-60/ })).toContainText('Applied')
  await submit.click()
  await expect(page.getByRole('status')).toContainText('Already imported PAY-60')
  await page.getByLabel('Amount (CAD)').fill('61.00')
  await submit.click()
  await expect(page.getByRole('alert').filter({ hasText: /different import details/i })).toBeVisible()
  await expect(register.getByRole('row')).toHaveCount(2) // Column headings and the original payment.
  await expect(balances.getByRole('row', { name: /INV-100/ })).toContainText('$40.00')
  expect(requests).toEqual([request, request, { ...request, amountCents: 6100 }])
})

test('matches an ambiguous payment using only the keyboard on a 320 px screen', async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 800 })
  const provider = 'P'.repeat(64)
  const invoices = [invoice('INV-075-A', 7500), invoice('INV-075-B', 7500)]
  const payment: Payment = { providerReference: provider, amountCents: 7500, invoiceReference: null,
    status: 'unmatched', outstandingCents: null }
  const requests: unknown[] = []
  await serveLists(page, invoices, [payment])
  await page.route('**/api/payments/*/match', async route => {
    requests.push(route.request().postDataJSON())
    invoices[1].outstandingCents = 0
    Object.assign(payment, { invoiceReference: 'INV-075-B', outstandingCents: 0, status: 'applied' })
    await route.fulfill({ json: payment })
  })
  await page.goto('/')
  const match = page.getByRole('button', { name: 'Match ' + provider })
  await expect(match).toBeEnabled()

  await page.keyboard.press('Tab')
  await expect(page.getByRole('link', { name: 'Skip to content' })).toBeFocused()
  await page.keyboard.press('Enter')
  // The register is reachable from the skip link using the document's normal tab order.
  for (let i = 0; i < 10 && !await match.evaluate(el => el === document.activeElement); i++) {
    await page.keyboard.press('Tab')
  }
  await expect(match).toBeFocused()
  await page.keyboard.press('Enter')
  const select = page.getByLabel('Invoice to match')
  const reason = page.getByLabel('Reason for matching')
  await expect(select).toBeFocused()
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320)

  await page.keyboard.press('End')
  await expect(select).toHaveValue('INV-075-B')
  await page.keyboard.press('Tab')
  await expect(reason).toBeFocused()
  await page.keyboard.press('Tab')
  await expect(page.getByRole('button', { name: 'Confirm match' })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(reason).toBeFocused()
  expect(requests).toEqual([])
  await page.keyboard.type('Confirmed with fictional remittance')
  await page.keyboard.press('Tab')
  await page.keyboard.press('Enter')
  await expect(page.getByRole('status')).toContainText('Matched ' + provider)
  await expect(page.getByRole('heading', { name: 'Payment register' })).toBeFocused()
  const balances = page.getByRole('table', { name: 'Invoice balances' })
  await expect(balances.getByRole('row', { name: /INV-075-B/ })).toContainText('$0.00')
  await expect(balances.getByRole('row', { name: /INV-075-A/ })).toContainText('$75.00')
  await expect(match).toHaveCount(0)
  expect(requests).toEqual([{ invoiceReference: 'INV-075-B', reason: 'Confirmed with fictional remittance' }])
})

test('recovers from an unavailable database and keeps prior balances visible on a failed refresh', async ({ page }) => {
  let available = false
  await page.route('**/api/invoices', route => available
    ? route.fulfill({ json: [invoice('INV-100', 10000)] })
    : route.fulfill({ status: 503, json: { code: 'database_unavailable' } }))
  await page.route('**/api/payments', route => route.fulfill({ json: [] }))
  await page.goto('/')
  const submit = page.getByRole('button', { name: 'Import payment' })
  await expect(page.getByRole('alert').filter({ hasText: /could not load/i })).toBeVisible()
  await expect(submit).toBeDisabled()
  available = true
  await page.getByRole('button', { name: /retry loading/i }).click()
  await expect(submit).toBeEnabled()
  const row = page.getByRole('table', { name: 'Invoice balances' }).getByRole('row', { name: /INV-100/ })
  await expect(row).toContainText('$100.00')
  available = false
  await page.getByRole('button', { name: 'Refresh records' }).click()
  await expect(page.getByRole('alert').filter({ hasText: /last successful refresh/i })).toBeVisible()
  await expect(row).toContainText('$100.00')
  await expect(submit).toBeDisabled()
})
