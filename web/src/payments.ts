export type Invoice = { invoiceReference: string; totalCents: number; outstandingCents: number }
export type Payment = {
  providerReference: string
  invoiceReference: string | null
  amountCents: number
  status: 'unmatched' | 'applied'
  outstandingCents: number | null
}

const currency = new Intl.NumberFormat('en-CA', { style: 'currency', currency: 'CAD' })
export const money = (cents: number) => currency.format(cents / 100)

export function amountInCents(input: string): number | null {
  const parts = /^(\d+)(?:\.(\d{1,2}))?$/.exec(input.trim())
  if (!parts) return null
  const cents = Number(parts[1]) * 100 + Number((parts[2] ?? '').padEnd(2, '0'))
  return cents > 0 && cents <= 2147483647 ? cents : null
}

const errorMessages: Record<string, string> = {
  invalid_request: 'Check the payment details and try again.',
  reference_conflict: 'This provider reference already exists with different import details. Check the original payment.',
  already_matched: 'This payment has already been applied. Refresh the records to see its invoice.',
  invoice_not_found: 'The selected invoice could not be found. Refresh the records and choose an invoice.',
  amount_exceeds_balance: 'The payment exceeds the outstanding balance on that invoice.',
  payment_not_found: 'This payment could not be found. Refresh the records.',
  payment_busy: 'Another payment update is in progress. Retry with the same details.',
  database_unavailable: 'The billing database is unavailable. Check service health and retry.',
}

export async function loadRecords(signal: AbortSignal) {
  async function list<T>(path: string): Promise<T[]> {
    const response = await fetch(path, { signal, cache: 'no-store' })
    if (!response.ok) throw new Error('Records unavailable')
    const payload: unknown = await response.json()
    if (!Array.isArray(payload)) throw new Error('Invalid records')
    return payload
  }
  const [invoices, payments] = await Promise.all([list<Invoice>('/api/invoices'), list<Payment>('/api/payments')])
  return { invoices, payments }
}

export async function savePayment(path: string, body: object) {
  const response = await fetch(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
    signal: AbortSignal.timeout(15000),
  })
  if (!response.ok) {
    const payload = await response.json().catch(() => null)
    return { ok: false as const, message: errorMessages[payload?.code] ??
      (response.status >= 500 ? 'The service could not confirm the result. Refresh the records before retrying with the same details.' : 'The service rejected these details. Check the fields and try again.') }
  }
  const payment: Payment = await response.json()
  if (!payment || typeof payment.providerReference !== 'string' || !['unmatched', 'applied'].includes(payment.status)) {
    throw new Error('Invalid payment receipt')
  }
  return { ok: true as const, status: response.status, payment }
}
