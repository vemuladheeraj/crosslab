import { useCallback, useState, type ReactNode } from 'react'
import { api } from '../api/client'
import type { TestRunDto } from '../api/types'
import { ResultBar } from '../components/ResultBar'
import { SessionsTable } from '../components/SessionsTable'
import { StatusBadge } from '../components/StatusBadge'
import { Empty, ErrorBox, Facts, PageHeader, Polled, Section, buttonClass } from '../components/ui'
import { formatDuration } from '../lib/sessions'
import { useAuth } from '../lib/auth'
import { usePolling } from '../lib/usePolling'

export function RunDetail({ id }: { id: string }) {
  const { can } = useAuth()
  const detail = usePolling(useCallback((signal: AbortSignal) => api.run(id, signal), [id]), 2500)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()

  const complete = () => {
    setBusy(true)
    setError(undefined)
    api
      .completeRun(id)
      .catch((e: Error) => setError(e.message))
      .finally(() => setBusy(false))
  }

  return (
    <Polled state={detail}>
      {({ run, sessions }) => (
        <>
          <PageHeader
            title={run.name}
            back={{ href: '#/runs', label: 'All runs' }}
            status={<StatusBadge status={run.status} />}
            actions={
              run.status === 'Running' && can('runs:write') && (
                <button type="button" className={buttonClass} disabled={busy} onClick={complete}>
                  {busy ? 'Completing…' : 'Complete run'}
                </button>
              )
            }
          >
            {run.summary}
          </PageHeader>

          {error && <ErrorBox>{error}</ErrorBox>}

          <div className="grid gap-x-12 gap-y-10 xl:grid-cols-[minmax(0,1fr)_20rem]">
            <Section title="Sessions">
              {sessions.length > 0 ? (
                <SessionsTable sessions={sessions} />
              ) : (
                <Empty title="No sessions in this run yet">Pick this run under Labels when you start a new session.</Empty>
              )}
            </Section>
            <Section title="Details">
              <Facts items={facts(run)} />
            </Section>
          </div>
        </>
      )}
    </Polled>
  )
}

function facts(run: TestRunDto): [string, ReactNode][] {
  const items: [string, ReactNode][] = [
    ['Result', <ResultBar key="result" run={run} />],
    ['Started', new Date(run.startedAt).toLocaleString()],
    ['Duration', formatDuration(run.startedAt, run.endedAt)],
    ['Branch', run.branch ?? 'None'],
    ['Commit', run.commitSha ? <code key="commit" className="font-mono text-xs break-all">{run.commitSha}</code> : 'None'],
  ]
  if (run.externalId) items.push(['External ID', run.externalId])
  if (run.tags.length > 0) items.push(['Tags', run.tags.join(', ')])
  items.push(['Run ID', <code key="id" className="font-mono text-xs break-all">{run.id}</code>])
  return items
}
