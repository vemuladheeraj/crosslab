import { useEffect, useState } from 'react'
import { api } from './api/client'
import type { CreateSessionResponse } from './api/types'
import { StatusBadge } from './components/StatusBadge'
import { AuthProvider, useAuth } from './lib/auth'
import { parseRoute } from './lib/sessions'
import { usePolling } from './lib/usePolling'
import { ApiExplorer } from './pages/ApiExplorer'
import { ApiKeys } from './pages/ApiKeys'
import { Diagnostics } from './pages/Diagnostics'
import { Environments } from './pages/Environments'
import { Devices, Nodes, Reservations } from './pages/Fleet'
import { GettingStarted } from './pages/GettingStarted'
import { NewSession } from './pages/NewSession'
import { Overview } from './pages/Overview'
import { Projects } from './pages/Projects'
import { Artifacts, Audit } from './pages/Records'
import { RunDetail } from './pages/RunDetail'
import { Runs } from './pages/Runs'
import { RunCompare } from './pages/RunCompare'
import { SessionDetail } from './pages/SessionDetail'
import { Sessions } from './pages/Sessions'
import { Organizations, Settings } from './pages/Settings'
import { SignIn } from './pages/SignIn'
import { Team } from './pages/Team'
import { Templates } from './pages/Templates'

interface NavLink {
  href: string
  label: string
  pages: string[]
  /** Shown only with this permission. */
  needs?: string
}

const groups: { label?: string; links: NavLink[] }[] = [
  {
    links: [
      { href: '#/', label: 'Overview', pages: ['overview'] },
      { href: '#/sessions', label: 'Sessions', pages: ['sessions', 'session', 'new'] },
      { href: '#/runs', label: 'Test runs', pages: ['runs', 'run', 'compare'] },
      { href: '#/artifacts', label: 'Artifacts', pages: ['artifacts'] },
      { href: '#/templates', label: 'Templates', pages: ['templates'], needs: 'sessions:view' },
    ],
  },
  {
    label: 'Fleet',
    links: [
      { href: '#/browsers', label: 'Browsers', pages: ['environments'] },
      { href: '#/devices', label: 'Android devices', pages: ['devices'] },
      { href: '#/nodes', label: 'Nodes', pages: ['nodes'], needs: 'nodes:view' },
      { href: '#/reservations', label: 'Reservations', pages: ['reservations'], needs: 'reservations:view' },
      { href: '#/diagnostics', label: 'Diagnostics', pages: ['diagnostics'], needs: 'nodes:view' },
    ],
  },
  {
    label: 'Connect',
    links: [
      { href: '#/start', label: 'Getting started', pages: ['start'] },
      { href: '#/keys', label: 'API keys', pages: ['keys'] },
      { href: '#/api', label: 'API reference', pages: ['api'] },
    ],
  },
  {
    label: 'Organization',
    links: [
      { href: '#/projects', label: 'Projects', pages: ['projects'], needs: 'projects:view' },
      { href: '#/team', label: 'Team members', pages: ['team'], needs: 'members:view' },
      { href: '#/audit', label: 'Audit log', pages: ['audit'], needs: 'audit:view' },
      { href: '#/organizations', label: 'Organizations', pages: ['organizations'] },
      { href: '#/settings', label: 'Settings', pages: ['settings'] },
    ],
  },
]

export function App() {
  return (
    <AuthProvider>
      <Gate />
    </AuthProvider>
  )
}

function Gate() {
  const { signedIn, error } = useAuth()
  if (signedIn === undefined) {
    return (
      <p className="p-10 text-ink-soft" role="status">
        {error ? `Could not reach the control plane: ${error}` : 'Loading…'}
      </p>
    )
  }
  return signedIn ? <Shell /> : <SignIn />
}

function Shell() {
  const { me, can, switchOrganization, signOut } = useAuth()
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
  // The organization is part of every page's data: remount pages when it changes.
  const tenant = me?.organizationId ?? 'none'

  return (
    <div className="min-h-screen lg:grid lg:grid-cols-[14rem_minmax(0,1fr)]">
      <aside className="bg-rail text-rail-ink lg:sticky lg:top-0 lg:flex lg:h-screen lg:flex-col lg:overflow-y-auto">
        <div className="flex items-center justify-between gap-3 px-4 pt-3 lg:px-5 lg:pt-5">
          <a href="#/" className="flex items-center gap-2.5 text-base font-semibold text-white">
            <img src="/logo.png" alt="" className="size-10" />
            CrossLab
          </a>
          <div className="lg:hidden">{status && status !== 'Healthy' && <RailStatus status={status} />}</div>
        </div>
        {me && me.organizations.length > 1 ? (
          <label className="mx-4 mt-3 block lg:mx-5 lg:mt-5">
            <span className="sr-only">Organization</span>
            <select
              className="w-full rounded border border-rail-raised bg-rail px-2 py-1.5 text-white"
              value={me.organizationId ?? ''}
              onChange={(e) => void switchOrganization(e.target.value)}
            >
              {me.organizations.map((o) => (
                <option key={o.organizationId} value={o.organizationId}>
                  {o.name}
                </option>
              ))}
            </select>
          </label>
        ) : (
          <p className="mx-4 mt-3 truncate text-white lg:mx-5 lg:mt-5">{me?.organizations[0]?.name}</p>
        )}
        <nav aria-label="Main" className="flex overflow-x-auto px-2 py-2 lg:mt-4 lg:flex-col lg:gap-0.5 lg:px-3 lg:py-0">
          {groups.map((group, index) => (
            <div key={group.label ?? index} className="flex lg:mb-3 lg:flex-col lg:gap-0.5">
              {group.label && <p className="hidden px-2.5 pt-1 pb-1 text-[0.75rem] tracking-wide uppercase lg:block">{group.label}</p>}
              {group.links
                .filter((l) => !l.needs || can(l.needs))
                .map((l) => {
                  const current = l.pages.includes(route.page)
                  return (
                    <a
                      key={l.href}
                      href={l.href}
                      aria-current={current ? 'page' : undefined}
                      className={`rounded px-2.5 py-2.5 whitespace-nowrap lg:py-1.5 ${current ? 'bg-rail-raised font-medium text-white' : 'hover:text-white'}`}
                    >
                      {l.label}
                    </a>
                  )
                })}
            </div>
          ))}
        </nav>
        <div className="mt-auto hidden space-y-1 px-5 pb-5 text-[0.8125rem] lg:block">
          {me && (
            <div className="mb-3">
              <div className="truncate text-white" title={me.user.email}>
                {me.user.displayName}
              </div>
              <div>{me.role}</div>
              <button type="button" className="mt-1 underline hover:text-white" onClick={() => void signOut()}>
                Sign out
              </button>
            </div>
          )}
          <div className="text-white">{status ? <RailStatus status={status} /> : 'Connecting…'}</div>
          {info.data && (
            <div>
              Version {info.data.version}, {info.data.environment.toLowerCase()}
            </div>
          )}
        </div>
      </aside>

      <main key={tenant} className="w-full max-w-[84rem] min-w-0 space-y-10 px-4 py-6 sm:px-8 lg:px-10 lg:py-9">
        {route.page === 'overview' && <Overview />}
        {route.page === 'environments' && <Environments />}
        {route.page === 'sessions' && <Sessions />}
        {route.page === 'runs' && <Runs />}
        {route.page === 'run' && <RunDetail key={route.id} id={route.id} />}
        {route.page === 'compare' && <RunCompare key={`${route.base} ${route.id}`} base={route.base} head={route.id} />}
        {route.page === 'templates' && <Templates onCreated={onCreated} />}
        {route.page === 'start' && <GettingStarted />}
        {route.page === 'diagnostics' && <Diagnostics />}
        {route.page === 'api' && <ApiExplorer />}
        {route.page === 'new' && <NewSession environmentId={route.environmentId} onCreated={onCreated} />}
        {route.page === 'session' && (
          <SessionDetail key={route.id} id={route.id} created={created?.session.id === route.id ? created : undefined} />
        )}
        {route.page === 'nodes' && <Nodes />}
        {route.page === 'devices' && <Devices />}
        {route.page === 'reservations' && <Reservations />}
        {route.page === 'artifacts' && <Artifacts />}
        {route.page === 'projects' && <Projects />}
        {route.page === 'team' && <Team />}
        {route.page === 'keys' && <ApiKeys />}
        {route.page === 'audit' && <Audit />}
        {route.page === 'settings' && <Settings />}
        {route.page === 'organizations' && <Organizations />}
        <p className="text-[0.8125rem] text-ink-soft lg:hidden">
          {me?.user.displayName}, {me?.role}.{' '}
          <button type="button" className="link" onClick={() => void signOut()}>
            Sign out
          </button>
        </p>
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
