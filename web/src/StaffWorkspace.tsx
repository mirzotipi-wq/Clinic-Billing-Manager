import { useEffect, useRef, useState, type FormEvent } from 'react'
import { apiFetch, csrfToken, isStaff, postWithCsrf, resetAuthentication, SessionEnded,
  sessionEndedEvent, type Staff } from './auth'
import { PaymentWorkbench } from './PaymentWorkbench'

type View = 'checking' | 'signin' | 'workbench' | 'unavailable' | 'signing-out' | 'logout-error'

export function StaffWorkspace() {
  const [view, setView] = useState<View>('checking')
  const [staff, setStaff] = useState<Staff | null>(null)
  const [notice, setNotice] = useState('')
  const [retry, setRetry] = useState(0)
  const [focusView, setFocusView] = useState(false)
  const operation = useRef(0)

  useEffect(() => {
    // Preserve normal browser focus on the first visit, then announce staff view changes.
    if (focusView) document.getElementById('main-content')?.querySelector<HTMLElement>('h1')?.focus()
  }, [view, focusView])

  useEffect(() => {
    function expired() {
      operation.current += 1
      setFocusView(true)
      setStaff(null)
      setNotice('Your session has ended. Sign in again to continue.')
      setView('signin')
    }
    window.addEventListener(sessionEndedEvent, expired)
    return () => window.removeEventListener(sessionEndedEvent, expired)
  }, [])

  useEffect(() => {
    const controller = new AbortController()
    const current = ++operation.current
    setView('checking')
    const timeout = window.setTimeout(() => controller.abort(), 15000)
    apiFetch('/api/auth/session', { signal: controller.signal }, false)
      .then(async response => {
        if (current !== operation.current) return
        if (response.status === 401) {
          resetAuthentication()
          setStaff(null)
          setView('signin')
          return
        }
        if (!response.ok) throw new Error('Session unavailable')
        const body: unknown = await response.json()
        if (current !== operation.current) return
        if (!body || typeof body !== 'object' || !('staff' in body) || !isStaff(body.staff)) {
          throw new Error('Invalid session')
        }
        setStaff(body.staff)
        setView('workbench')
      })
      .catch(() => { if (current === operation.current) setView('unavailable') })
      .finally(() => window.clearTimeout(timeout))
    return () => { operation.current += 1; controller.abort(); window.clearTimeout(timeout) }
  }, [retry])

  async function signOut() {
    const current = ++operation.current
    setFocusView(true)
    // Unmount the workbench immediately, including its records and pending reads.
    setStaff(null)
    setView('signing-out')
    try {
      const response = await postWithCsrf('/api/auth/logout', undefined)
      if (current !== operation.current) return
      if (!response.ok) throw new Error('Sign-out not confirmed')
      resetAuthentication()
      setNotice('You have signed out.')
      setView('signin')
      // A later sign-in also obtains a fresh token if this background preparation fails.
      void csrfToken().catch(() => {})
    } catch (error) {
      if (current !== operation.current || error instanceof SessionEnded) return
      setView('logout-error')
    }
  }

  if (view === 'workbench' && staff) return (
    <PaymentWorkbench key={staff.id} staff={staff} onSignOut={() => void signOut()} />
  )
  if (view === 'signin') return <SignIn notice={notice} onSignedIn={next => {
    operation.current += 1
    setFocusView(true)
    setNotice('')
    setStaff(next)
    setView('workbench')
  }} />

  return <main className="shell signin-page" id="main-content">
    <h1 tabIndex={-1}>Staff access</h1>
    {(view === 'checking' || view === 'signing-out') &&
      <p className="intro" role="status">{view === 'checking' ? 'Checking your session…' : 'Signing out…'}</p>}
    {view === 'unavailable' && <div className="panel signin-panel">
      <p role="alert">Could not check your session. Check service health and try again.</p>
      <button type="button" onClick={() => { setFocusView(true); setRetry(value => value + 1) }}>Retry session check</button>
    </div>}
    {view === 'logout-error' && <div className="panel signin-panel">
      <p role="alert">Billing records are hidden, but the service could not confirm sign-out. Retry to end the session.</p>
      <button type="button" onClick={() => void signOut()}>Retry sign out</button>
    </div>}
  </main>
}

function SignIn({ notice, onSignedIn }: { notice: string; onSignedIn: (staff: Staff) => void }) {
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [credentialsRejected, setCredentialsRejected] = useState(false)
  const passwordInput = useRef<HTMLInputElement>(null)
  const mounted = useRef(true)
  const saving = useRef(false)
  useEffect(() => () => { mounted.current = false }, [])
  useEffect(() => {
    // React must enable the fieldset before its password field can receive focus.
    if (!busy && error) passwordInput.current?.focus()
  }, [busy, error])

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (saving.current) return
    saving.current = true
    setBusy(true)
    setError('')
    setCredentialsRejected(false)
    try {
      const response = await postWithCsrf('/api/auth/login', { username: username.trim(), password }, { requireStaff: false })
      if (!mounted.current) return
      const body = await response.json().catch(() => null)
      if (!response.ok) {
        const messages: Record<string, string> = {
          invalid_credentials: 'The username or password was not accepted. Try again.',
          too_many_attempts: 'Too many sign-in attempts. Wait a minute and try again.',
          invalid_csrf_token: 'Your secure request expired. Try signing in again.',
          invalid_request: 'Enter your staff username and password.',
          database_unavailable: 'Staff sign-in is unavailable. Check service health and try again.',
        }
        setCredentialsRejected(body?.code === 'invalid_credentials')
        setError(messages[body?.code] ?? 'The service could not sign you in. Try again.')
        return
      }
      if (!isStaff(body?.staff)) throw new Error('Invalid sign-in response')
      resetAuthentication()
      // Principal-specific antiforgery tokens cannot be carried across sign-in.
      void csrfToken().catch(() => {})
      onSignedIn(body.staff)
    } catch (failure) {
      if (mounted.current && !(failure instanceof SessionEnded)) {
        setError('The service could not confirm sign-in. Check service health and try again.')
      }
    } finally {
      saving.current = false
      if (mounted.current) {
        setPassword('')
        setBusy(false)
      }
    }
  }

  return <main className="shell signin-page" id="main-content">
    <div className="signin-intro"><p className="eyebrow">Clinic workspace</p><h1 tabIndex={-1}>Staff sign in</h1>
      <p className="intro">Use your individual staff account to work with fictional billing records.</p></div>
    {notice && <p className="feedback" role="status">{notice}</p>}
    <section className="panel signin-panel" aria-labelledby="signin-heading">
      <h2 id="signin-heading">Your account</h2>
      <form onSubmit={submit}>
        <fieldset disabled={busy}>
          <label>Username<input autoComplete="username" autoCapitalize="none" spellCheck={false}
            aria-describedby={error ? 'signin-error' : undefined} aria-invalid={credentialsRejected || undefined}
            required maxLength={64} value={username} onChange={event => setUsername(event.target.value)} /></label>
          <label>Password<input ref={passwordInput} type="password" autoComplete="current-password"
            aria-describedby={error ? 'signin-error' : undefined} aria-invalid={credentialsRejected || undefined}
            required maxLength={1024} value={password} onChange={event => setPassword(event.target.value)} /></label>
          <button type="submit">{busy ? 'Signing in…' : 'Sign in'}</button>
        </fieldset>
      </form>
      <div className="feedback error" id="signin-error" role="alert">{error}</div>
    </section>
  </main>
}
