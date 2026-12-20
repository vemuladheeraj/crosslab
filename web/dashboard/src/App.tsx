import { useEffect, useState } from 'react'
import { api } from './api/client'
import type { CreateSessionResponse } from './api/types'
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
  { href: '#/environments', label: 'Environments', pages: ['environments'] },
  { href: '#/sessions', label: 'Sessions', pages: ['sessions', 'session', 'new'] },
  { href: '#/runs', label: 'Runs', pages: ['runs', 'run'] },
]

export function App() {
  const info = usePolling(api.systemInfo, 30_000)
  const [route, setRoute] = useState(() => parseRoute(window.location.hash))
  // Kept in memory only: the access token is never written to browser storage.
  const [created, setCreated] = useState<CreateSessionResponse>()

  useEffect(() => {
    const update = () => setRoute(parseRoute(window.location.hash))
    window.addEventListener('hashchange', update)
    return () => window.removeEventListener('hashchange', update)
  }, [])

  const onCreated = (response: CreateSessionResponse) => {
    setCreated(response)
    window.location.hash = `#/sessions/${response.session.id}`
  }

  return (
    <div className="min-h-screen">
      <header className="border-b border-slate-200 bg-white">
        <div className="mx-auto flex max-w-7xl flex-wrap items-center justify-between gap-3 px-6 py-4">
          <div className="flex items-center gap-3">
            <img src="/favicon.svg" alt="" className="size-8" />
            <div>
              <h1 className="text-lg font-semibold">CrossLab</h1>
              <p className="text-xs text-slate-500">Self-hosted browser &amp; device testing</p>
            </div>
          </div>
          <nav className="flex gap-1">
            {links.map((l) => (
              <a
                key={l.href}
                href={l.href}
                className={`rounded-lg px-3 py-1.5 text-sm font-medium ${l.pages.includes(route.page) ? 'bg-slate-900 text-white' : 'text-slate-600 hover:bg-slate-100'}`}
              >
                {l.label}
              </a>
            ))}
          </nav>
          <div className="text-right text-xs text-slate-500">
            {info.data ? `v${info.data.version} · ${info.data.environment}` : info.error ? 'disconnected' : 'connecting…'}
          </div>
        </div>
      </header>

      <main className="mx-auto max-w-7xl space-y-8 px-6 py-8">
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
