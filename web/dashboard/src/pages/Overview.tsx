import { api } from '../api/client'
import { NodesTable } from '../components/NodesTable'
import { StatCard } from '../components/StatCard'
import { StatusBadge } from '../components/StatusBadge'
import { Polled, Section } from '../components/ui'
import { countSessions } from '../lib/sessions'
import { usePolling } from '../lib/usePolling'

export function Overview() {
  const health = usePolling(api.readiness, 5000)
  const nodes = usePolling(api.nodes, 5000)
  const sessions = usePolling(api.sessions, 3000)

  const all = nodes.data ?? []
  const counts = countSessions(sessions.data ?? [])
  const platformStatus = health.error ? 'Unreachable' : (health.data?.status ?? '…')
  const value = (n: number) => (sessions.data ? n : '…')

  return (
    <>
      <section className="grid gap-4 sm:grid-cols-3 lg:grid-cols-5">
        <StatCard
          label="Control plane"
          value={<StatusBadge status={platformStatus} />}
          hint={health.data?.checks.database ? `database ${health.data.checks.database.status.toLowerCase()}` : health.error}
        />
        <StatCard
          label="Nodes online"
          value={`${all.filter((n) => n.status === 'Online').length} / ${all.length}`}
          hint="Machines running the node agent"
        />
        <StatCard label="Active sessions" value={value(counts.active)} hint="Browsers in use or starting" />
        <StatCard label="Queued sessions" value={value(counts.queued)} hint="Waiting for a node" />
        <StatCard label="Failed sessions" value={value(counts.failed)} hint="In the latest 200 sessions" />
      </section>

      <Section title="Execution nodes">
        <Polled state={nodes}>{(data) => <NodesTable nodes={data} />}</Polled>
      </Section>
    </>
  )
}
