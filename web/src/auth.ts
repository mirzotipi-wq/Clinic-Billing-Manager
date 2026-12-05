export type Staff = {
  id: string
  username: string
  displayName: string
  role: 'receptionist' | 'reviewer'
}

export const sessionEndedEvent = 'clinic-session-ended'
export class SessionEnded extends Error {}

let generation = 0
let token: string | null = null
let pendingToken: Promise<string> | null = null

// Tokens only live in this module's memory, never in browser storage or a URL.
export function resetAuthentication() {
  generation += 1
  token = null
  pendingToken = null
}

export function forgetCsrfToken() {
  token = null
  pendingToken = null
}

export function isStaff(value: unknown): value is Staff {
  if (!value || typeof value !== 'object') return false
  const staff = value as Partial<Staff>
  return typeof staff.id === 'string' && typeof staff.username === 'string'
    && typeof staff.displayName === 'string'
    && (staff.role === 'receptionist' || staff.role === 'reviewer')
}

export async function csrfToken(): Promise<string> {
  if (token) return token
  if (pendingToken) return pendingToken
  const started = generation
  const request = (async () => {
    const response = await fetch('/api/auth/csrf', {
      credentials: 'same-origin', cache: 'no-store', signal: AbortSignal.timeout(15000),
    })
    if (!response.ok) throw new Error('Could not prepare a secure request.')
    const payload: unknown = await response.json()
    if (started !== generation) throw new SessionEnded()
    if (!payload || typeof payload !== 'object' || !('token' in payload)
      || typeof payload.token !== 'string' || !payload.token) {
      throw new Error('Invalid request token.')
    }
    token = payload.token
    return token
  })()
  pendingToken = request
  try {
    return await request
  } finally {
    if (pendingToken === request) pendingToken = null
  }
}

export async function apiFetch(path: string, options: RequestInit = {}, requireStaff = true) {
  const started = generation
  const response = await fetch(path, {
    credentials: 'same-origin', cache: 'no-store', ...options,
  })
  // A late response from a previous identity must not clear or populate a new session.
  if (started !== generation) throw new SessionEnded()
  if (requireStaff && response.status === 401) {
    resetAuthentication()
    window.dispatchEvent(new Event(sessionEndedEvent))
    throw new SessionEnded()
  }
  return response
}

export async function postWithCsrf(path: string, body: object | undefined,
  options: { requireStaff?: boolean; signal?: AbortSignal } = {}) {
  const started = generation
  const requestToken = await csrfToken()
  if (started !== generation) throw new SessionEnded()
  const response = await apiFetch(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': requestToken },
    body: body === undefined ? undefined : JSON.stringify(body),
    signal: options.signal ?? AbortSignal.timeout(15000),
  }, options.requireStaff ?? true)
  if (response.status === 400) {
    const payload = await response.clone().json().catch(() => null)
    if (payload?.code === 'invalid_csrf_token') forgetCsrfToken()
  }
  return response
}
