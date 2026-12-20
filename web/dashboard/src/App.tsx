import { useEffect, useState } from 'react'
import { api } from './api/client'
import type { CreateSessionResponse } from './api/types'
import { StatusBadge } from './components/StatusBadge'
import { parseRoute } from './lib/sessions'
import { usePolling } from './lib/usePolling'
import { Environments } from './pages/Environments'
import { NewSession } from './pages/NewSession'
import { Overview } from './pages/Overview'
import { RunDetail } from './pages/RunDetail'
import { Runs } from './pages/Runs'
import { SessionDetail } from './pages/SessionDetail'
import { Sessions } from './pages/Sessions'

const links = [
  { href: '#/', label: 'Overview', pages: ['overview'] },
  { href: '#/sessions', label: 'Sessions', pages: ['sessions', 'session', 'new'] },
  { href: '#/runs', label: 'Runs', pages: ['runs', 'run'] },
  { href: '#/environments', label: 'Environments', pages: ['environments'] },
]

export function App() {
  const info = usePolling(api.systemInfo, 30_000)
  const health = usePolling(api.readiness, 5000)
  const [route, setRoute] = useState(() => parseRoute(window.location.hash))
  // Kept in memory only: the access token is never written to browser storage.
  const [created, setCreated] = useState<CreateSessionResponse>()

  useEffect(() => {
    const update = () => {
      setRoute(parseRoute(window.location.hash))
      window.scrollTo(0, 0)
    }
    window.addEventListener('hashchange', update)
    return () => window.removeEventListener('hashchange', update)
  }, [])

  const onCreated = (response: CreateSessionResponse) => {
    setCreated(response)
    window.location.hash = `#/sessions/${response.session.id}`
  }

  const status = health.error ? 'Unreachable' : health.data?.status

  return (
    <div className="min-h-screen lg:grid lg:grid-cols-[14rem_minmax(0,1fr)]">
      <aside className="bg-rail text-rail-ink lg:sticky lg:top-0 lg:flex lg:h-screen lg:flex-col">
        <div className="flex items-center justify-between gap-3 px-4 pt-3 lg:px-5 lg:pt-5">
          <a href="#/" className="flex items-center gap-2.5 text-base font-semibold text-white">
            <img src="/logo.png" alt="" className="size-10" />
            CrossLab
          </a>
          <div className="lg:hidden">{status && status !== 'Healthy' && <RailStatus status={status} />}</div>
        </div>
        <nav aria-label="Main" className="flex overflow-x-auto px-2 py-2 lg:mt-6 lg:flex-col lg:gap-0.5 lg:px-3 lg:py-0">
          {links.map((l) => {
            const current = l.pages.includes(route.page)
            return (
              <a
                key={l.href}
                href={l.href}
                aria-current={current ? 'page' : undefined}
                className={`rounded px-2.5 py-2.5 whitespace-nowrap lg:py-2 ${current ? 'bg-rail-raised font-medium text-white' : 'hover:text-white'}`}
              >
                {l.label}
              </a>
            )
          })}
        </nav>
        <div className="mt-auto hidden space-y-1 px-5 pb-5 text-[0.8125rem] lg:block">
          <div className="text-white">{status ? <RailStatus status={status} /> : 'Connecting…'}</div>
          {info.data && (
            <div>
              Version {info.data.version}, {info.data.environment.toLowerCase()}
            </div>
          )}
        </div>
      </aside>

      <main className="w-full max-w-[84rem] min-w-0 space-y-10 px-4 py-6 sm:px-8 lg:px-10 lg:py-9">
        {route.page === 'overview' && <Overview />}
        {route.page === 'environments' && <Environments />}
        {route.page === 'sessions' && <Sessions />}
        {route.page === 'runs' && <Runs />}
        {route.page === 'run' && <RunDetail key={route.id} id={route.id} />}
        {route.page === 'new' && <NewSession environmentId={route.environmentId} onCreated={onCreated} />}
        {route.page === 'session' && (
          <SessionDetail key={route.id} id={route.id} created={created?.session.id === route.id ? created : undefined} />
        )}
      </main>
    </div>
  )
}

/** The rail is dark in both themes, so the badge needs the dark status colours there. */
function RailStatus({ status }: { status: string }) {
  return (
    <span className="rail-status">
      <StatusBadge status={status} />
    </span>
  )
}
