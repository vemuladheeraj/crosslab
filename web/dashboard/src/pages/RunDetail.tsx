import { useCallback, useState, type ReactNode } from 'react'
import { api } from '../api/client'
import type { TestReportDto, TestRunDto } from '../api/types'
import { ResultBar, TestCounts } from '../components/ResultBar'
import { RunResults } from '../components/RunResults'
import { SessionsTable } from '../components/SessionsTable'
import { StatusBadge } from '../components/StatusBadge'
import { Empty, ErrorBox, Facts, PageHeader, Polled, Section, buttonClass } from '../components/ui'
import { formatDateTime } from '../lib/format'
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
      {({ run, sessions, reports }) => (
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
            <div className="min-w-0 space-y-10">
            <RunResults run={run} version={reports?.length ?? 0} />
            <Section title="Sessions">
              {sessions.length > 0 ? (
                <div className="overflow-x-auto">
                  <SessionsTable sessions={sessions} />
                </div>
              ) : (
                <Empty title="No sessions in this run yet">
                  Start one with <code className="font-mono text-xs">crosslab sessions create chrome --run {id}</code>, or pick this run under Labels on
                  New session.
                </Empty>
              )}
            </Section>
            </div>
            <Section title="Details">
              <Facts items={facts(run, reports ?? [])} />
            </Section>
          </div>
        </>
      )}
    </Polled>
  )
}

function facts(run: TestRunDto, reports: TestReportDto[]): [string, ReactNode][] {
  const items: [string, ReactNode][] = [
    ['Tests', <TestCounts key="tests" counts={run.results} />],
    ['Sessions', <ResultBar key="result" run={run} />],
    ['Started', new Date(run.startedAt).toLocaleString()],
    ['Duration', formatDuration(run.startedAt, run.endedAt)],
    ['Branch', run.branch ?? 'None'],
    ['Commit', run.commitSha ? <code key="commit" className="font-mono text-xs break-all">{run.commitSha}</code> : 'None'],
  ]
  if (run.externalId) items.push(['External ID', run.externalId])
  if (run.tags.length > 0) items.push(['Tags', run.tags.join(', ')])
  for (const r of reports) items.push([r.fileName ?? r.format, `${r.counts.total} tests, imported ${formatDateTime(r.importedAt)}`])
  items.push(['Run ID', <code key="id" className="font-mono text-xs break-all">{run.id}</code>])
  return items
}
