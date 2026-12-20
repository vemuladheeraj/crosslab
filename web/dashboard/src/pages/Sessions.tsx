import { useCallback, useState } from 'react'
import { api } from '../api/client'
import { SessionsTable } from '../components/SessionsTable'
import { Polled, Section, buttonClass, cardClass } from '../components/ui'
import { usePolling } from '../lib/usePolling'

const selectClass = 'rounded-lg border border-slate-300 bg-white px-2.5 py-1.5 text-sm'

export function Sessions() {
  const [state, setState] = useState('')
  const [engine, setEngine] = useState('')
  const [browser, setBrowser] = useState('')

  const fetcher = useCallback(
    (signal: AbortSignal) =>
      api.sessions(signal, {
        state: state || undefined,
        engine: engine || undefined,
        browser: browser || undefined,
      }),
    [state, engine, browser],
  )
  const sessions = usePolling(fetcher, 2000)

  return (
    <Section
      title="Sessions"
      aside={
        <a className={buttonClass} href="#/new">
          New session
        </a>
      }
    >
      <div className={`mb-4 flex flex-wrap items-center gap-3 p-3 ${cardClass}`}>
        <select className={selectClass} value={engine} onChange={(e) => setEngine(e.target.value)} aria-label="Filter by engine">
          <option value="">All engines</option>
          <option value="Selenium">Selenium</option>
          <option value="Playwright">Playwright</option>
          <option value="Android">Android</option>
        </select>
        <select className={selectClass} value={browser} onChange={(e) => setBrowser(e.target.value)} aria-label="Filter by browser">
          <option value="">All browsers</option>
          <option value="chrome">Chrome</option>
          <option value="chromium">Chromium</option>
          <option value="firefox">Firefox</option>
          <option value="edge">Edge</option>
        </select>
        <select className={selectClass} value={state} onChange={(e) => setState(e.target.value)} aria-label="Filter by state">
          <option value="">All states</option>
          <option value="Queued">Queued</option>
          <option value="Starting">Starting</option>
          <option value="Ready">Ready</option>
          <option value="Running">Running</option>
          <option value="Completed">Completed</option>
          <option value="ExecutionFailed">ExecutionFailed</option>
          <option value="TimedOut">TimedOut</option>
          <option value="Cancelled">Cancelled</option>
        </select>
      </div>
      <Polled state={sessions}>{(data) => <SessionsTable sessions={data} />}</Polled>
    </Section>
  )
}
