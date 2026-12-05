import { useEffect, useRef, useState, type FormEvent } from 'react'
import { amountInCents, loadRecords, money, savePayment, type Invoice, type Payment } from './payments'
import { SessionEnded, type Staff } from './auth'
import { MatchHistory } from './MatchHistory'

type Records = { invoices: Invoice[]; payments: Payment[] }
type Feedback = { text: string; error?: boolean }

function InvoiceOptions({ invoices }: { invoices: Invoice[] }) {
  return invoices.map(invoice => (
    <option key={invoice.invoiceReference} value={invoice.invoiceReference}>
      {invoice.invoiceReference} · {money(invoice.outstandingCents)} due
    </option>
  ))
}

export function PaymentWorkbench({ staff, onSignOut }: { staff: Staff; onSignOut: () => void }) {
  const canWrite = staff.role === 'receptionist'
  const [records, setRecords] = useState<Records | null>(null)
  const [refresh, setRefresh] = useState(0)
  const [loading, setLoading] = useState(true)
  const [readError, setReadError] = useState(false)
  const [feedback, setFeedback] = useState<Feedback>({ text: '' })
  const [busy, setBusy] = useState(false)
  const saving = useRef(false)
  const [selectedPayment, setSelectedPayment] = useState<string | null>(null)
  const invoiceSelect = useRef<HTMLSelectElement>(null)
  const registerHeading = useRef<HTMLHeadingElement>(null)
  const [provider, setProvider] = useState('')
  const [amount, setAmount] = useState('')
  const [importInvoice, setImportInvoice] = useState('')
  const [historyPayment, setHistoryPayment] = useState<string | null>(null)
  const historyTrigger = useRef<HTMLButtonElement | null>(null)
  const mounted = useRef(true)
  const mutation = useRef<AbortController | null>(null)

  useEffect(() => () => { mounted.current = false; mutation.current?.abort() }, [])

  useEffect(() => {
    const controller = new AbortController()
    let active = true
    const timeout = window.setTimeout(() => controller.abort(), 10000)
    setLoading(true)
    setReadError(false)
    loadRecords(controller.signal)
      .then(next => { if (active) setRecords(next) })
      .catch(error => { if (active && !(error instanceof SessionEnded)) setReadError(true) })
      .finally(() => {
        window.clearTimeout(timeout)
        if (active) setLoading(false)
      })
    return () => {
      active = false
      controller.abort()
      window.clearTimeout(timeout)
    }
  }, [refresh])

  useEffect(() => {
    if (selectedPayment) invoiceSelect.current?.focus()
  }, [selectedPayment])

  function refreshRecords() {
    setLoading(true)
    setRefresh(previous => previous + 1)
  }

  function finishMatch() {
    setSelectedPayment(null)
    registerHeading.current?.focus()
  }

  async function submit(path: string, body: object, matching: boolean) {
    if (saving.current || !canWrite) return
    saving.current = true
    const controller = new AbortController()
    mutation.current = controller
    setBusy(true)
    setFeedback({ text: '' })
    try {
      const receipt = await savePayment(path, body, AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]))
      if (!mounted.current) return
      if (!receipt.ok) {
        setFeedback({ text: receipt.message, error: true })
        return
      }
      const { payment } = receipt
      const action = matching ? 'Matched' : receipt.status === 200 ? 'Already imported' : 'Imported'
      const detail = payment.invoiceReference && payment.outstandingCents !== null
        ? `${payment.invoiceReference} has ${money(payment.outstandingCents)} outstanding.`
        : 'Awaiting an invoice match.'
      setFeedback({ text: `${action} ${payment.providerReference}. ${detail}` })
      if (matching) finishMatch()
      setHistoryPayment(null)
      refreshRecords()
    } catch (error) {
      if (mounted.current && !(error instanceof SessionEnded)) {
        setFeedback({ text: 'The service could not confirm the result. Refresh the records before retrying with the same details.', error: true })
      }
    } finally {
      saving.current = false
      if (mounted.current) setBusy(false)
    }
  }

  function importPayment(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const amountCents = amountInCents(amount)
    if (amountCents === null) {
      setFeedback({ error: true, text: 'Enter a positive CAD amount up to $21,474,836.47, with up to two decimal places.' })
      return
    }
    void submit('/api/payments/import', { providerReference: provider.trim(), amountCents, invoiceReference: importInvoice || null }, false)
  }

  function matchPayment(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!selectedPayment) return
    const fields = new FormData(event.currentTarget)
    const reason = String(fields.get('reason') ?? '').trim()
    if (!reason) {
      setFeedback({ text: 'Enter a reason for matching this payment.', error: true })
      return
    }
    void submit(`/api/payments/${encodeURIComponent(selectedPayment)}/match`, { invoiceReference: fields.get('invoiceReference'), reason }, true)
  }

  const invoices = records?.invoices ?? []
  const payments = records?.payments ?? []
  const disabled = busy || loading || readError || !records
  const selected = payments.find(payment => payment.providerReference === selectedPayment && payment.status === 'unmatched')

  return (
    <main className="shell billing" id="main-content">
      <div className="staff-banner">
        <p><strong>{staff.displayName}</strong><span>{staff.username} · {canWrite ? 'Receptionist' : 'Reviewer'}</span></p>
        <button type="button" className="secondary small" onClick={onSignOut}>Sign out</button>
      </div>
      <div className="page-top">
        <div>
          <h1 tabIndex={-1}>Payments</h1>
          <p className="intro">Use fictional payment records and matching reasons to reconcile invoice balances in CAD.</p>
        </div>
        <button type="button" className="secondary" disabled={busy || loading} onClick={refreshRecords}>
          {loading ? 'Loading records…' : readError ? 'Retry loading records' : 'Refresh records'}
        </button>
      </div>

      {!canWrite && <p className="readonly-note">Read-only access: you can review invoices, payments and match history. A receptionist can import or match payments.</p>}

      <div className="feedback" role="status" aria-atomic="true">{!feedback.error && feedback.text}</div>
      <div className="feedback error" role="alert">{feedback.error && feedback.text}</div>
      {readError && <p className="feedback error" role="alert">Could not load the billing records. {records ? 'The figures below are from the last successful refresh.' : 'Check the local service and retry.'}</p>}

      <dl className="totals">
        <div><dt>Outstanding balance</dt><dd>{records ? money(invoices.reduce((sum, invoice) => sum + invoice.outstandingCents, 0)) : '—'}</dd></div>
        <div><dt>Open invoices</dt><dd>{records ? invoices.filter(invoice => invoice.outstandingCents > 0).length : '—'}</dd></div>
        <div><dt>Unmatched payments</dt><dd>{records ? payments.filter(payment => payment.status === 'unmatched').length : '—'}</dd></div>
      </dl>

      <div className={canWrite ? 'work-grid' : 'work-grid review-grid'}>
        {canWrite && <section className="panel import-panel" aria-labelledby="import-heading">
          <h2 id="import-heading">Import payment</h2>
          <form onSubmit={importPayment}>
            <fieldset disabled={disabled}>
              <label>Provider reference
                <input value={provider} onChange={e => setProvider(e.target.value)} required autoComplete="off" pattern="[A-Za-z0-9_\-]{1,64}" maxLength={64} title="1 to 64 letters, digits, hyphens or underscores" placeholder="e.g. PAY-001" />
              </label>
              <label>Amount (CAD)
                <input value={amount} onChange={e => setAmount(e.target.value)} required inputMode="decimal" placeholder="0.00" />
              </label>
              <label>Invoice (optional)
                <select value={importInvoice} onChange={e => setImportInvoice(e.target.value)}>
                  <option value="">Leave unmatched</option><InvoiceOptions invoices={invoices} />
                </select>
              </label>
              <button type="submit">Import payment</button>
            </fieldset>
          </form>
        </section>}

        <section className="panel" aria-labelledby="invoices-heading">
          <h2 id="invoices-heading">Invoice balances</h2>
          <table className="invoice-table" aria-labelledby="invoices-heading">
            <thead><tr><th scope="col">Invoice</th><th scope="col" className="number">Total</th><th scope="col" className="number">Outstanding</th></tr></thead>
            <tbody>{invoices.map(invoice => (
              <tr key={invoice.invoiceReference}>
                <th scope="row">{invoice.invoiceReference}</th>
                <td className="number" data-label="Total">{money(invoice.totalCents)}</td><td className="number" data-label="Outstanding">{money(invoice.outstandingCents)}</td>
              </tr>
            ))}</tbody>
          </table>
          {!invoices.length && <p className="empty">{records ? 'No invoices recorded.' : loading ? 'Loading invoices…' : 'Invoice balances unavailable.'}</p>}
        </section>
      </div>

      <section className="panel register" aria-labelledby="payments-heading">
        <h2 id="payments-heading" tabIndex={-1} ref={registerHeading}>Payment register</h2>
        {canWrite && selected && <form key={selected.providerReference} className="match-form" onSubmit={matchPayment} aria-labelledby="match-heading">
          <h3 id="match-heading">Match {selected.providerReference}</h3>
          <p>Select an invoice for the {money(selected.amountCents)} payment.</p>
          <fieldset disabled={disabled}>
            <label>Invoice to match
              <select name="invoiceReference" ref={invoiceSelect} defaultValue="" required>
                <option value="" disabled>Choose an invoice</option>
                <InvoiceOptions invoices={invoices.filter(invoice => invoice.outstandingCents >= selected.amountCents)} />
              </select>
            </label>
            <label>Reason for matching
              <input name="reason" required maxLength={240} />
            </label>
            <div className="actions"><button type="submit">Confirm match</button><button type="button" className="secondary" onClick={finishMatch}>Cancel</button></div>
          </fieldset>
        </form>}
        {historyPayment && <MatchHistory key={historyPayment} providerReference={historyPayment} onClose={() => {
          setHistoryPayment(null)
          historyTrigger.current?.focus()
        }} />}
        {payments.length > 0 ? <table className="payment-table" aria-labelledby="payments-heading">
          <thead><tr><th scope="col">Provider reference</th><th scope="col" className="number">Amount</th><th scope="col">Invoice</th><th scope="col">Status</th><th scope="col"><span className="sr-only">Action</span></th></tr></thead>
          <tbody>{payments.map(payment => (
            <tr key={payment.providerReference}>
              <th scope="row">{payment.providerReference}</th>
              <td className="number" data-label="Amount">{money(payment.amountCents)}</td>
              <td data-label="Invoice">{payment.invoiceReference ?? '—'}</td>
              <td data-label="Status"><span className={payment.status === 'unmatched' ? 'pill amber' : 'pill'}>{payment.status === 'unmatched' ? 'Unmatched' : 'Applied'}</span></td>
              <td className="row-action"><div className="row-buttons">
                {canWrite && payment.status === 'unmatched' && <button type="button" disabled={disabled} className="secondary small" onClick={() => { setHistoryPayment(null); setSelectedPayment(payment.providerReference) }} aria-label={`Match ${payment.providerReference}`}>Match</button>}
                <button type="button" disabled={busy || loading} className="secondary small" aria-label={`View match history ${payment.providerReference}`} onClick={event => {
                  historyTrigger.current = event.currentTarget
                  setSelectedPayment(null)
                  setHistoryPayment(payment.providerReference)
                }}>View match history</button>
              </div></td>
            </tr>
          ))}</tbody>
        </table> : <p className="empty">{records ? 'No payments imported yet.' : loading ? 'Loading payments…' : 'Payment register unavailable.'}</p>}
      </section>
    </main>
  )
}
