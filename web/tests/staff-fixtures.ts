import { expect, type Page } from '@playwright/test'
import type { Staff } from '../src/auth'

export const receptionist: Staff = {
  id: 'staff-receptionist', username: 'receptionist.demo', displayName: 'Alex Receptionist', role: 'receptionist',
}
export const reviewer: Staff = {
  id: 'staff-reviewer', username: 'reviewer.demo', displayName: 'Riley Reviewer', role: 'reviewer',
}

// UI-only fixtures use the same session/token shapes as the real API. The live suite signs in against SQL Server.
export async function mockStaff(page: Page, initial: Staff | null = receptionist) {
  let staff = initial
  let tokens = 0
  await page.route('**/api/auth/session', route => staff
    ? route.fulfill({ json: { staff } })
    : route.fulfill({ status: 401, json: { code: 'authentication_required' } }))
  await page.route('**/api/auth/csrf', route => {
    tokens += 1
    return route.fulfill({ json: { token: `${staff?.id ?? 'anonymous'}-csrf-${tokens}` } })
  })
  await page.route('**/api/auth/login', async route => {
    expect(route.request().headers()['x-csrf-token']).toMatch(/-csrf-\d+$/)
    const body = route.request().postDataJSON()
    const identity = [receptionist, reviewer].find(person => person.username === body.username)
    if (!identity || body.password !== 'fictional-test-password') {
      await route.fulfill({ status: 401, json: { code: 'invalid_credentials' } })
      return
    }
    staff = identity
    await route.fulfill({ json: { staff } })
  })
  await page.route('**/api/auth/logout', async route => {
    expect(route.request().headers()['x-csrf-token']).toContain(`${staff?.id}-csrf-`)
    staff = null
    await route.fulfill({ status: 204 })
  })
  return { tokenCount: () => tokens }
}

export async function signIn(page: Page, username = receptionist.username) {
  await page.getByLabel('Username', { exact: true }).fill(username)
  await page.getByLabel('Password', { exact: true }).fill('fictional-test-password')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
}
