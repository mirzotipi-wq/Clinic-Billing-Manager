import { expect, test, type Page } from '@playwright/test'
import { mockStaff, receptionist, reviewer } from './staff-fixtures'

const invoice = { invoiceReference: 'INV-100', totalCents: 10000, outstandingCents: 4000 }
const payment = { providerReference: 'STAFF-060', invoiceReference: 'INV-100', amountCents: 6000,
  status: 'applied', outstandingCents: 4000 }

async function records(page: Page) {
  await page.route('**/api/invoices', route => route.fulfill({ json: [invoice] }))
  await page.route('**/api/payments', route => route.fulfill({ json: [payment] }))
}

test('keyboard sign-in restores a rejected password field and announces sign-in and sign-out destinations', async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 800 })
  await mockStaff(page, null)
  await records(page)
  await page.goto('/')
  const signInHeading = page.getByRole('heading', { name: 'Staff sign in', exact: true })
  await expect(signInHeading).toBeVisible()

  // Initial rendering must not move focus past the site's normal skip link.
  await page.keyboard.press('Tab')
  await expect(page.getByRole('link', { name: 'Skip to content' })).toBeFocused()
  await page.keyboard.press('Enter')
  await page.keyboard.press('Tab')
  const username = page.getByLabel('Username', { exact: true })
  const password = page.getByLabel('Password', { exact: true })
  await expect(username).toBeFocused()
  await page.keyboard.type(receptionist.username)
  await page.keyboard.press('Tab')
  await expect(password).toBeFocused()
  await page.keyboard.type('incorrect-fictional-password')
  await page.keyboard.press('Tab')
  await page.keyboard.press('Enter')

  const error = 'The username or password was not accepted. Try again.'
  await expect(page.getByRole('alert')).toHaveText(error)
  await expect(password).toBeEnabled()
  await expect(password).toBeFocused()
  await expect(password).toHaveValue('')
  await expect(password).toHaveAccessibleDescription(error)
  await expect(username).toHaveAccessibleDescription(error)
  await expect(password).toHaveAttribute('aria-invalid', 'true')

  // Correct the rejected password without using a pointer or restarting tab navigation.
  await page.keyboard.type('fictional-test-password')
  await page.keyboard.press('Tab')
  await page.keyboard.press('Enter')
  await expect(page.getByRole('heading', { name: 'Payments', exact: true })).toBeFocused()
  await expect(page.getByRole('rowheader', { name: payment.providerReference, exact: true })).toBeVisible()
  await page.keyboard.press('Shift+Tab')
  await expect(page.getByRole('button', { name: 'Sign out', exact: true })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(signInHeading).toBeFocused()
  await expect(page.getByRole('status')).toHaveText('You have signed out.')
  await page.keyboard.press('Tab')
  await expect(username).toBeFocused()
})

test('an expired session moves keyboard focus to sign-in after clearing billing records', async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 800 })
  await mockStaff(page)
  let expired = false
  await page.route('**/api/invoices', route => route.fulfill(expired
    ? { status: 401, json: { code: 'authentication_required' } }
    : { json: [invoice] }))
  await page.route('**/api/payments', route => route.fulfill({ json: [payment] }))
  await page.goto('/')
  const refresh = page.getByRole('button', { name: 'Refresh records', exact: true })
  await expect(refresh).toBeEnabled()
  await refresh.focus()
  expired = true
  await page.keyboard.press('Enter')
  await expect(page.getByRole('heading', { name: 'Staff sign in', exact: true })).toBeFocused()
  await expect(page.getByRole('status')).toContainText('Your session has ended')
  await expect(page.getByRole('table', { name: 'Payment register' })).toHaveCount(0)
  await page.keyboard.press('Tab')
  await expect(page.getByLabel('Username', { exact: true })).toBeFocused()
})

test('keyboard history retry preserves focus and maximum-length invoice amounts remain readable at 320 px', async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 800 })
  await mockStaff(page, reviewer)
  const providerReference = 'P'.repeat(64)
  const invoiceReference = 'I'.repeat(64)
  const reason = 'R'.repeat(240)
  await page.route('**/api/invoices', route => route.fulfill({ json: [
    { invoiceReference, totalCents: 2147483647, outstandingCents: 2147477647 },
  ] }))
  await page.route('**/api/payments', route => route.fulfill({ json: [
    { ...payment, providerReference, invoiceReference, outstandingCents: 2147477647 },
  ] }))
  let attempts = 0
  await page.route('**/api/payments/*/audit', route => {
    attempts += 1
    return route.fulfill(attempts === 1 ? { status: 503, json: { code: 'database_unavailable' } }
      : { json: { status: 'attributed', audit: { providerReference, invoiceReference,
        actorId: receptionist.id, actorDisplayName: 'A'.repeat(100),
        matchedAtUtc: '2026-12-05T02:00:00+00:00', reason } } })
  })
  await page.goto('/')
  const trigger = page.getByRole('button', { name: `View match history ${providerReference}`, exact: true })
  await expect(trigger).toBeEnabled()
  await page.keyboard.press('Tab')
  await expect(page.getByRole('link', { name: 'Skip to content' })).toBeFocused()
  await page.keyboard.press('Enter')
  for (let step = 0; step < 8 && !await trigger.evaluate(element => element === document.activeElement); step++) {
    await page.keyboard.press('Tab')
  }
  await expect(trigger).toBeFocused()
  await page.keyboard.press('Enter')
  const heading = page.getByRole('heading', { name: `Match history: ${providerReference}`, exact: true })
  await expect(heading).toBeFocused()
  await expect(page.getByRole('alert').filter({ hasText: 'Could not load matching evidence' })).toBeVisible()
  await page.keyboard.press('Tab')
  await expect(page.getByRole('button', { name: 'Close history', exact: true })).toBeFocused()
  await page.keyboard.press('Tab')
  await expect(page.getByRole('button', { name: 'Retry history', exact: true })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(page.getByText(reason, { exact: true })).toBeVisible()
  await expect(heading).toBeFocused()
  expect(attempts).toBe(2)

  const cells = page.getByRole('table', { name: 'Invoice balances' }).getByRole('cell')
  await expect(cells).toHaveText(['$21,474,836.47', '$21,474,776.47'])
  for (const cell of await cells.all()) {
    const textBounds = await cell.evaluate(element => {
      const range = document.createRange()
      range.selectNodeContents(element)
      return Array.from(range.getClientRects(), rect => ({ left: rect.left, right: rect.right }))
    })
    expect(textBounds).toHaveLength(1) // The currency value must remain on one readable line.
    expect(textBounds[0].left).toBeGreaterThanOrEqual(0)
    expect(textBounds[0].right).toBeLessThanOrEqual(320)
  }
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320)
  await page.keyboard.press('Tab')
  await expect(page.getByRole('button', { name: 'Close history', exact: true })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(trigger).toBeFocused()
})
