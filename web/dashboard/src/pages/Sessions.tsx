import { useCallback, useState } from 'react'
import { api } from '../api/client'
import { SessionsTable } from '../components/SessionsTable'
import { Empty, PageHeader, Polled, buttonClass, fieldClass } from '../components/ui'
import { useAuth } from '../lib/auth'
import { browserName, humanize } from '../lib/labels'
import { usePolling } from '../lib/usePolling'

const engines = ['Selenium', 'Playwright', 'Android']
const browsers = ['chrome', 'chromium', 'firefox', 'edge']
const states = [
  'Queued',
  'Starting',
  'Ready',
  'Running',
  'Completed',
  'AllocationFailed',
  'StartupFailed',
  'ExecutionFailed',
  'TimedOut',
  'Cancelled',
]

export function Sessions() {
  const { can } = useAuth()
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
  const filtered = Boolean(state || engine || browser)

  const clear = () => {
    setState('')
    setEngine('')
    setBrowser('')
  }

  return (
    <>
      <PageHeader
        title="Sessions"
        actions={
          can('sessions:create') && (
            <a className={buttonClass} href="#/new">
              New session
            </a>
          )
        }
      >
        Browsers and devices started on your nodes, newest first.
      </PageHeader>

      <div className="space-y-6">
        <div className="grid grid-cols-2 items-center gap-3 sm:flex">
          <Filter label="engine" all="All engines" options={engines} value={engine} onChange={setEngine} />
          <Filter label="browser" all="All browsers" options={browsers} name={browserName} value={browser} onChange={setBrowser} />
          <Filter label="status" all="Any status" options={states} name={humanize} value={state} onChange={setState} />
          {filtered && (
            <button type="button" className="link justify-self-start sm:ml-1" onClick={clear}>
              Clear filters
            </button>
          )}
        </div>
        <Polled state={sessions}>
          {(data) =>
            data.length > 0 ? (
              <SessionsTable sessions={data} />
            ) : filtered ? (
              <Empty title="No sessions match these filters" />
            ) : (
              <Empty title="No sessions yet">
                Start a browser from New session, or point a Selenium or Playwright test at this server.
              </Empty>
            )
          }
        </Polled>
      </div>
    </>
  )
}

function Filter({
  label,
  all,
  options,
  name = (option) => option,
  value,
  onChange,
}: {
  label: string
  all: string
  options: string[]
  name?: (option: string) => string
  value: string
  onChange: (value: string) => void
}) {
  return (
    <div className="min-w-0 sm:w-44">
      <select className={fieldClass} value={value} onChange={(e) => onChange(e.target.value)} aria-label={`Filter by ${label}`}>
        <option value="">{all}</option>
        {options.map((o) => (
          <option key={o} value={o}>
            {name(o)}
          </option>
        ))}
      </select>
    </div>
  )
}
