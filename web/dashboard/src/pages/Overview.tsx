import { admin } from '../api/auth'
import { api } from '../api/client'
import type { OverviewDto } from '../api/types'
import { NodeList } from '../components/NodeList'
import { OutcomeStrip, STRIP_LIMIT } from '../components/OutcomeStrip'
import { SessionsTable } from '../components/SessionsTable'
import { Empty, PageHeader, Polled, Section, buttonClass } from '../components/ui'
import { useAuth } from '../lib/auth'
import { countSessions } from '../lib/sessions'
import { usePolling } from '../lib/usePolling'
import { useOnboarding } from './GettingStarted'

const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? '' : 's'}`

export function Overview() {
  const { can } = useAuth()
  const nodes = usePolling(api.nodes, 5000)
  const figures = usePolling(admin.overview, 10_000)
  const sessions = usePolling(api.sessions, 3000)
  const counts = countSessions(sessions.data ?? [])
  const online = nodes.data?.filter((n) => n.status === 'Online').length ?? 0

  return (
    <>
      <PageHeader
        title="Overview"
        actions={
          can('sessions:create') && (
            <a className={buttonClass} href="#/new">
              New session
            </a>
          )
        }
      >
        {sessions.data && nodes.data && (
          <p className="tabular-nums">
            {counts.active > 0 ? `${plural(counts.active, 'session')} active` : 'No sessions active'}
            {counts.queued > 0 && `, ${counts.queued} waiting for a node`}. {online} of {plural(nodes.data.length, 'node')} online.
          </p>
        )}
      </PageHeader>

      <SetupHint />

      {figures.data && <Figures data={figures.data} />}

      <Polled state={sessions}>
        {(data) =>
          data.length === 0 ? (
            <Empty title="No sessions yet">
              Start a browser from New session, or{' '}
              <a className="link" href="#/start">
                connect a Selenium, Playwright or Appium test
              </a>
              .
            </Empty>
          ) : (
            <Section title={data.length === 1 ? 'Last session' : `Last ${Math.min(data.length, STRIP_LIMIT)} sessions`}>
              <OutcomeStrip sessions={data} />
            </Section>
          )
        }
      </Polled>

      <div className="grid gap-x-12 gap-y-10 min-[110rem]:grid-cols-[minmax(0,2fr)_minmax(0,1fr)]">
        {sessions.data && sessions.data.length > 0 && (
          <Section
            title="Recent sessions"
            aside={
              <a className="link" href="#/sessions">
                All sessions
              </a>
            }
          >
            <SessionsTable sessions={sessions.data.slice(0, 8)} />
          </Section>
        )}
        <Section title="Nodes">
          <Polled state={nodes}>{(data) => <NodeList nodes={data.filter((n) => n.status !== 'Revoked')} sessions={sessions.data ?? []} />}</Polled>
        </Section>
      </div>
    </>
  )
}

/** Leads new installations through the first steps, and disappears once they are done. */
function SetupHint() {
  const { can } = useAuth()
  const { steps } = useOnboarding()
  const open = steps?.filter((s) => !s.optional && !s.done).length ?? 0
  if (open === 0 || !can('sessions:create')) return null
  return (
    <div className="flex flex-wrap items-center justify-between gap-4 rounded bg-raised p-5">
      <p>
        <span className="font-semibold">Set up CrossLab.</span> {plural(open, 'step')} left until your tests can use it.
      </p>
      <a className={buttonClass} href="#/start">
        Continue
      </a>
    </div>
  )
}

/** Plain numbers in one row; each is a count the operator can act on. */
function Figures({ data }: { data: OverviewDto }) {
  const failureRate = data.finishedLast24Hours === 0 ? null : Math.round((data.failedLast24Hours / data.finishedLast24Hours) * 100)
  const items: [string, string, string?][] = [
    ['Running', `${data.runningSessions}`, data.startingSessions > 0 ? `${data.startingSessions} starting` : undefined],
    ['Queued', `${data.queuedSessions}`],
    ['Failed, 24 h', `${data.failedLast24Hours}`, failureRate === null ? undefined : `${failureRate}% of ${data.finishedLast24Hours}`],
    ['Median start', data.medianStartupSeconds === null ? '–' : `${data.medianStartupSeconds} s`],
    ['Nodes online', `${data.onlineNodes} of ${data.totalNodes}`, `${Math.round(data.reservedCpu)} of ${data.totalCpu} CPUs reserved`],
    ['Android free', `${data.devicesAvailable} of ${data.devicesTotal}`],
    ['Runs open', `${data.runningTestRuns}`],
  ]
  return (
    <dl className="grid grid-cols-2 gap-x-6 gap-y-4 border-y border-line py-4 sm:grid-cols-4 xl:grid-cols-7">
      {items.map(([label, value, note]) => (
        <div key={label}>
          <dt className="text-ink-soft">{label}</dt>
          <dd className="text-lg font-semibold tabular-nums">{value}</dd>
          {note && <dd className="text-[0.8125rem] text-ink-soft">{note}</dd>}
        </div>
      ))}
    </dl>
  )
}
