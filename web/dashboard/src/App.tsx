import { api } from './api/client'
import { NodesTable } from './components/NodesTable'
import { StatCard } from './components/StatCard'
import { StatusBadge } from './components/StatusBadge'
import { usePolling } from './lib/usePolling'

const POLL_MS = 5000

export function App() {
  const info = usePolling(api.systemInfo, 30_000)
  const health = usePolling(api.readiness, POLL_MS)
  const nodes = usePolling(api.nodes, POLL_MS)

  const all = nodes.data ?? []
  const online = all.filter((n) => n.status === 'Online').length
  const platformStatus = health.error ? 'Unreachable' : (health.data?.status ?? '…')

  return (
    <div className="min-h-screen">
      <header className="border-b border-slate-200 bg-white">
        <div className="mx-auto flex max-w-7xl items-center justify-between px-6 py-4">
          <div className="flex items-center gap-3">
            <img src="/favicon.svg" alt="" className="size-8" />
            <div>
              <h1 className="text-lg font-semibold">CrossLab</h1>
              <p className="text-xs text-slate-500">Self-hosted browser &amp; device testing</p>
            </div>
          </div>
          <div className="text-right text-xs text-slate-500">
            {info.data ? (
              <>
                v{info.data.version} · {info.data.environment}
              </>
            ) : (
              'connecting…'
            )}
          </div>
        </div>
      </header>

      <main className="mx-auto max-w-7xl space-y-8 px-6 py-8">
        <section className="grid gap-4 sm:grid-cols-3">
          <StatCard
            label="Control plane"
            value={<StatusBadge status={platformStatus} />}
            hint={health.data?.checks.database ? `database ${health.data.checks.database.status.toLowerCase()}` : health.error}
          />
          <StatCard label="Nodes online" value={`${online} / ${all.length}`} hint="Machines running the node agent" />
          <StatCard label="Active sessions" value="0" hint="Browser and device sessions arrive in Phase 2" />
        </section>

        <section className="space-y-3">
          <div className="flex items-baseline justify-between">
            <h2 className="text-base font-semibold">Execution nodes</h2>
            <span className="text-xs text-slate-500">refreshes every {POLL_MS / 1000}s</span>
          </div>
          {nodes.error && !nodes.data ? (
            <div className="rounded-xl border border-rose-200 bg-rose-50 p-4 text-sm text-rose-800">
              Could not load nodes: {nodes.error}. Is the API running on port 5080?
            </div>
          ) : nodes.loading ? (
            <div className="h-24 animate-pulse rounded-xl bg-slate-200/60" />
          ) : (
            <NodesTable nodes={all} />
          )}
        </section>
      </main>
    </div>
  )
}
