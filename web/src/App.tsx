import { useEffect, useState } from 'react'

const healthEndpoint = '/api/health'
const timeoutMs = 5000

type HealthCheck =
  | { state: 'checking' }
  | { state: 'online' | 'error'; detail: string; completedAt: Date; durationMs: number }

const stateLabels = { checking: 'Checking', online: 'Online', error: 'Check failed' }

export function App() {
  const [attempt, setAttempt] = useState(0)
  const [check, setCheck] = useState<HealthCheck>({ state: 'checking' })

  useEffect(() => {
    const controller = new AbortController()
    const started = performance.now()
    let active = true
    const timer = window.setTimeout(() => controller.abort(), timeoutMs)

    function finish(state: 'online' | 'error', detail: string) {
      if (active) {
        setCheck({
          state,
          detail,
          completedAt: new Date(),
          durationMs: Math.round(performance.now() - started),
        })
      }
    }

    async function run() {
      try {
        const response = await fetch(healthEndpoint, {
          headers: { Accept: 'application/json' },
          cache: 'no-store',
          signal: controller.signal,
        })
        if (!response.ok) {
          finish('error', `The API returned HTTP ${response.status}. Check the local service and retry.`)
          return
        }

        const payload: unknown = await response.json()
        if (typeof payload === 'object' && payload !== null && 'status' in payload && payload.status === 'ok') {
          finish('online', 'The API responded with a healthy status.')
        } else {
          finish('error', 'The API returned an unexpected health response.')
        }
      } catch (error) {
        if (controller.signal.aborted) {
          finish('error', 'The API took longer than 5 seconds to respond.')
        } else if (error instanceof SyntaxError) {
          finish('error', 'The API returned an invalid JSON response.')
        } else {
          finish('error', 'Could not reach the API. Confirm the local service is running and retry.')
        }
      } finally {
        window.clearTimeout(timer)
      }
    }

    void run()
    return () => {
      active = false
      window.clearTimeout(timer)
      controller.abort()
    }
  }, [attempt])

  function checkAgain() {
    setCheck({ state: 'checking' })
    setAttempt(current => current + 1)
  }

  const checking = check.state === 'checking'

  return (
    <>
      <header className="site-header">
        <div className="shell header-content">
          <div className="brand">
            <span className="brand-mark" aria-hidden="true" />
            Clinic Billing Manager
          </div>
          <span className="workspace-label">Development workbench</span>
        </div>
      </header>

      <main className="shell">
        <h1>Service health</h1>
        <p className="intro">Check the connection between this workbench and the local billing API.</p>

        <section className="service-card" aria-labelledby="api-heading">
          <div className="service-header">
            <h2 id="api-heading">Billing API</h2>
            <span className={`status ${check.state}`}>{stateLabels[check.state]}</span>
          </div>

          <p role="status" aria-live="polite" aria-atomic="true" className="detail">
            {checking ? 'Waiting for the API to respond…' : check.detail}
          </p>

          <dl className="metrics">
            <div>
              <dt>Endpoint</dt>
              <dd><code>GET {healthEndpoint}</code></dd>
            </div>
            <div>
              <dt>Last checked</dt>
              <dd>{checking ? '—' : <time dateTime={check.completedAt.toISOString()}>{check.completedAt.toLocaleTimeString()}</time>}</dd>
            </div>
            <div>
              <dt>Response time</dt>
              <dd>{checking ? '—' : `${check.durationMs} ms`}</dd>
            </div>
          </dl>

          <button type="button" onClick={checkAgain} disabled={checking}>
            {checking ? 'Checking…' : check.state === 'error' ? 'Retry check' : 'Check again'}
          </button>
        </section>
      </main>
    </>
  )
}
