import { useEffect, useRef, useState } from 'react'
import { apiFetch, SessionEnded } from './auth'

type Audit = {
  providerReference: string
  invoiceReference: string
  actorId: string
  actorDisplayName: string
  matchedAtUtc: string
  reason: string
}
type History = { status: 'attributed'; audit: Audit }
  | { status: 'legacy' | 'not_manually_matched'; audit: null }

function validHistory(value: unknown): value is History {
  if (!value || typeof value !== 'object' || !('status' in value) || !('audit' in value)) return false
  if (value.status === 'legacy' || value.status === 'not_manually_matched') return value.audit === null
  if (value.status !== 'attributed' || !value.audit || typeof value.audit !== 'object') return false
  const audit = value.audit as Partial<Audit>
  return ['providerReference', 'invoiceReference', 'actorId', 'actorDisplayName', 'matchedAtUtc', 'reason']
    .every(key => typeof audit[key as keyof Audit] === 'string')
    && Number.isFinite(Date.parse(audit.matchedAtUtc!))
}

export function MatchHistory({ providerReference, onClose }: { providerReference: string; onClose: () => void }) {
  const [history, setHistory] = useState<History | null>(null)
  const [failed, setFailed] = useState(false)
  const [retry, setRetry] = useState(0)
  const heading = useRef<HTMLHeadingElement>(null)

  useEffect(() => { heading.current?.focus() }, [])
  useEffect(() => {
    const controller = new AbortController()
    let active = true
    const timeout = window.setTimeout(() => controller.abort(), 10000)
    setHistory(null)
    setFailed(false)
    apiFetch(`/api/payments/${encodeURIComponent(providerReference)}/audit`, { signal: controller.signal })
      .then(async response => {
        if (!response.ok) throw new Error('History unavailable')
        const body: unknown = await response.json()
        if (!validHistory(body)) throw new Error('Invalid history')
        if (active) setHistory(body)
      })
      .catch(error => { if (active && !(error instanceof SessionEnded)) setFailed(true) })
      .finally(() => window.clearTimeout(timeout))
    return () => { active = false; controller.abort(); window.clearTimeout(timeout) }
  }, [providerReference, retry])

  return <section className="match-history" aria-labelledby="history-heading">
    <div className="history-top"><h3 id="history-heading" ref={heading} tabIndex={-1}>Match history: {providerReference}</h3>
      <button type="button" className="secondary small" onClick={onClose}>Close history</button></div>
    {!history && !failed && <p role="status">Loading match history…</p>}
    <p className="sr-only" aria-live="polite">{history ? 'Match history loaded.' : ''}</p>
    {failed && <><p role="alert">Could not load matching evidence. Try again.</p>
      <button type="button" className="secondary" onClick={() => {
        heading.current?.focus()
        setRetry(value => value + 1)
      }}>Retry history</button></>}
    {history?.status === 'legacy' && <p>This legacy match has no recorded staff identity or timestamp. Attribution was not recorded when it was made.</p>}
    {history?.status === 'not_manually_matched' && <p>No manual match has been recorded for this payment. Provider-directed allocations do not have a staff matching decision.</p>}
    {history?.status === 'attributed' && <dl className="audit-details">
      <div><dt>Matched by</dt><dd>{history.audit.actorDisplayName}</dd></div>
      <div><dt>Staff ID</dt><dd>{history.audit.actorId}</dd></div>
      <div><dt>Invoice</dt><dd>{history.audit.invoiceReference}</dd></div>
      <div><dt>Matched at (UTC)</dt><dd><time dateTime={history.audit.matchedAtUtc}>
        {new Date(history.audit.matchedAtUtc).toISOString().replace('T', ' ').replace('Z', ' UTC')}
      </time></dd></div>
      <div className="audit-reason"><dt>Reason</dt><dd>{history.audit.reason}</dd></div>
    </dl>}
  </section>
}
