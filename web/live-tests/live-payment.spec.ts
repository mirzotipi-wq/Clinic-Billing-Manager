import { expect, test } from '@playwright/test'

// The integration job runs this only against its disposable, freshly exercised Compose database.
test('a receptionist can import, match and replay payments against SQL Server', async ({ page }) => {
  await page.goto('/')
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
  await page.getByLabel('Invoice (optional)', { exact: true }).selectOption('INV-100')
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
  const allocation = register.getByRole('row').filter({
    has: page.getByRole('rowheader', { name: unmatchedReference, exact: true }),
  })
  await expect(allocation).toHaveCount(0)
  await page.getByLabel('Provider reference', { exact: true }).fill(unmatchedReference)
  await page.getByLabel('Amount (CAD)', { exact: true }).fill('0.75')
  const importInvoice = page.getByLabel('Invoice (optional)', { exact: true })
  await importInvoice.selectOption('')
  await submit.click()
  await expect(page.getByRole('status')).toContainText('Imported BROWSER-075. Awaiting an invoice match.')
  await expect(allocation.getByRole('cell', { name: 'Unmatched', exact: true })).toBeVisible()
  await expect(balance).toHaveText('$38.75')

  await allocation.getByRole('button', { name: 'Match BROWSER-075' }).click()
  await page.getByLabel('Invoice to match', { exact: true }).selectOption('INV-100')
  await page.getByLabel('Reason for matching', { exact: true }).fill('Fictional receipt confirms INV-100')
  await page.getByRole('button', { name: 'Confirm match', exact: true }).click()
  await expect(page.getByRole('status')).toContainText('Matched BROWSER-075. INV-100 has $38.00 outstanding.')
  await expect(balance).toHaveText('$38.00')

  await expect(importInvoice).toHaveValue('')
  await submit.click()
  await expect(page.getByRole('status')).toContainText('Already imported BROWSER-075. INV-100 has $38.00 outstanding.')
  await page.reload()
  await expect(balance).toHaveText('$38.00')
  await expect(allocation).toHaveCount(1)
  await expect(allocation.getByRole('cell', { name: 'INV-100', exact: true })).toBeVisible()
  await expect(allocation.getByRole('cell', { name: 'Applied', exact: true })).toBeVisible()
})
