import { api } from '../api/client'
import { NodeList } from '../components/NodeList'
import { OutcomeStrip, STRIP_LIMIT } from '../components/OutcomeStrip'
import { SessionsTable } from '../components/SessionsTable'
import { Empty, PageHeader, Polled, Section, buttonClass } from '../components/ui'
import { countSessions } from '../lib/sessions'
import { usePolling } from '../lib/usePolling'

const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? '' : 's'}`

export function Overview() {
  const nodes = usePolling(api.nodes, 5000)
  const sessions = usePolling(api.sessions, 3000)
  const counts = countSessions(sessions.data ?? [])
  const online = nodes.data?.filter((n) => n.status === 'Online').length ?? 0

  return (
    <>
      <PageHeader
        title="Overview"
        actions={
          <a className={buttonClass} href="#/new">
            New session
          </a>
        }
      >
        {sessions.data && nodes.data && (
          <p className="tabular-nums">
            {counts.active > 0 ? `${plural(counts.active, 'session')} active` : 'No sessions active'}
            {counts.queued > 0 && `, ${counts.queued} waiting for a node`}. {online} of {plural(nodes.data.length, 'node')} online.
          </p>
        )}
      </PageHeader>

      <Polled state={sessions}>
        {(data) =>
          data.length === 0 ? (
            <Empty title="No sessions yet">
              Start a browser from New session, or point a Selenium or Playwright test at this server.
            </Empty>
          ) : (
            <Section title={data.length === 1 ? 'Last session' : `Last ${Math.min(data.length, STRIP_LIMIT)} sessions`}>
              <OutcomeStrip sessions={data} />
            </Section>
          )
        }
      </Polled>

      <div className="grid gap-x-12 gap-y-10 xl:grid-cols-[minmax(0,3fr)_minmax(0,2fr)]">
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
          <Polled state={nodes}>{(data) => <NodeList nodes={data} sessions={sessions.data ?? []} />}</Polled>
        </Section>
      </div>
    </>
  )
}
