import { useEffect } from 'react'
import { ServiceHealth } from './ServiceHealth'
import { PaymentWorkbench } from './PaymentWorkbench'

export function App() {
  const health = window.location.pathname.replace(/\/$/, '') === '/health'
  useEffect(() => {
    document.title = (health ? 'Service health' : 'Payments') + ' · Clinic Billing Manager'
  }, [health])
  return (
    <>
      <a className="skip-link" href="#main-content">Skip to content</a>
      <header className="site-header">
        <div className="shell header-content">
          <span className="brand"><span className="brand-mark" aria-hidden="true" />Clinic Billing Manager</span>
          <nav aria-label="Workspace">
            <a href="/" aria-current={health ? undefined : 'page'}>Payments</a>
            <a href="/health" aria-current={health ? 'page' : undefined}>Service health</a>
          </nav>
        </div>
      </header>
      {health ? <ServiceHealth /> : <PaymentWorkbench />}
    </>
  )
}
