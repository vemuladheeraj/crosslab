import { useCallback, useState, type FormEvent, type ReactNode } from 'react'
import { api } from '../api/client'
import type { TestRunDto } from '../api/types'
import { ResultBar, TestCounts } from '../components/ResultBar'
import { StatusBadge } from '../components/StatusBadge'
import { Empty, ErrorBox, PageHeader, Polled, buttonClass, fieldClass, secondaryButtonClass } from '../components/ui'
import { formatRelative } from '../lib/format'
import { formatDuration } from '../lib/sessions'
import { useAuth } from '../lib/auth'
import { usePolling } from '../lib/usePolling'

const PAGE = 50

export function Runs() {
  const { can } = useAuth()
  const [status, setStatus] = useState('')
  const [branch, setBranch] = useState('')
  const [search, setSearch] = useState('')
  const filtered = Boolean(status || branch || search)
  const fetcher = useCallback((signal: AbortSignal) => api.runs(signal, { status, branch: branch.trim(), search: search.trim() }), [status, branch, search])
  const runs = usePolling(fetcher, 4000)
  // Older runs, for the filters they were loaded with.
  const [older, setOlder] = useState<{ key: string; runs: TestRunDto[]; end: boolean }>()
  const key = JSON.stringify([status, branch, search])
  const more = older?.key === key ? older : undefined
  const loadMore = async (last: TestRunDto) => {
    const page = await api.runs(undefined, { status, branch: branch.trim(), search: search.trim(), before: last.startedAt })
    setOlder({ key, runs: [...(more?.runs ?? []), ...page], end: page.length < PAGE })
  }
  const [creating, setCreating] = useState(false)

  return (
    <>
      <PageHeader
        title="Runs"
        actions={
          !creating && can('runs:write') && (
            <button type="button" className={buttonClass} onClick={() => setCreating(true)}>
              New run
            </button>
          )
        }
      >
        One execution of a test suite each, with its sessions and results.
      </PageHeader>

      {creating && <NewRunForm onCancel={() => setCreating(false)} />}

      <div className="flex flex-wrap items-center gap-3">
        <input className={`${fieldClass} w-56`} type="search" aria-label="Search name, commit or tag" placeholder="Name, commit or tag" value={search} onChange={(e) => setSearch(e.target.value)} />
        <input className={`${fieldClass} w-40`} aria-label="Branch" placeholder="Branch" value={branch} onChange={(e) => setBranch(e.target.value)} />
        <select className={`${fieldClass} w-40`} aria-label="Status" value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">Any status</option>
          {['Running', 'Completed', 'Failed', 'Aborted'].map((s) => (
            <option key={s}>{s}</option>
          ))}
        </select>
      </div>

      <Polled state={runs}>
        {(newest) => {
          const data = [...newest, ...(more?.runs.filter((o) => !newest.some((n) => n.id === o.id)) ?? [])]
          return data.length === 0 ? (
            filtered ? (
              <Empty title="No run matches these filters" />
            ) : (
              <Empty title="No test runs yet">
                A run groups the sessions and results of one execution of your tests. Create one here, with{' '}
                <code className="font-mono text-xs">crosslab runs create nightly</code>, or from your CI job.
              </Empty>
            )
          ) : (
            <>
            <table className="data-table">
              <thead>
                <tr>
                  <th>Run</th>
                  <th className="hidden sm:table-cell">Status</th>
                  <th>Tests</th>
                  <th className="hidden xl:table-cell">Sessions</th>
                  <th className="hidden lg:table-cell">Branch</th>
                  <th className="hidden md:table-cell">Started</th>
                  <th className="hidden md:table-cell">Duration</th>
                </tr>
              </thead>
              <tbody>
                {data.map((r) => (
                  <tr key={r.id}>
                    <td className="w-full">
                      <a className="font-medium hover:underline" href={`#/runs/${r.id}`}>
                        {r.name}
                      </a>
                      {r.summary && <div className="text-ink-soft">{r.summary}</div>}
                    </td>
                    <td className="hidden sm:table-cell">
                      <StatusBadge status={r.status} />
                    </td>
                    <td>
                      <TestCounts counts={r.results} />
                    </td>
                    <td className="hidden xl:table-cell">
                      <div className="w-36">
                        <ResultBar run={r} />
                      </div>
                    </td>
                    <td className="hidden lg:table-cell">
                      {r.branch ?? <span className="text-ink-soft">None</span>}
                      {r.commitSha && <div className="font-mono text-xs text-ink-soft">{r.commitSha.slice(0, 8)}</div>}
                    </td>
                    <td className="hidden whitespace-nowrap md:table-cell" title={new Date(r.startedAt).toLocaleString()}>
                      {formatRelative(r.startedAt)}
                    </td>
                    <td className="hidden whitespace-nowrap md:table-cell">{formatDuration(r.startedAt, r.endedAt)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {newest.length >= PAGE && !more?.end && (
              <button type="button" className={secondaryButtonClass} onClick={() => void loadMore(data[data.length - 1]!)}>
                Show older runs
              </button>
            )}
            </>
          )
        }}
      </Polled>
    </>
  )
}

function NewRunForm({ onCancel }: { onCancel: () => void }) {
  const [name, setName] = useState('')
  const [branch, setBranch] = useState('')
  const [commitSha, setCommitSha] = useState('')
  const [error, setError] = useState<string>()
  const [busy, setBusy] = useState(false)

  const submit = (event: FormEvent) => {
    event.preventDefault()
    setBusy(true)
    setError(undefined)
    api
      .createRun({
        name: name.trim(),
        branch: branch.trim() || undefined,
        commitSha: commitSha.trim() || undefined,
      })
      .then((run) => {
        window.location.hash = `#/runs/${run.id}`
      })
      .catch((e: Error) => {
        setError(e.message)
        setBusy(false)
      })
  }

  const optional = <span className="font-normal text-ink-soft">(optional)</span>

  return (
    <form onSubmit={submit} className="space-y-4 rounded bg-raised p-5">
      {error && <ErrorBox>{error}</ErrorBox>}
      <div className="grid gap-4 md:grid-cols-[2fr_1fr_1fr]">
        <RunField label="Run name">
          <input className={fieldClass} required autoFocus value={name} onChange={(e) => setName(e.target.value)} placeholder="Nightly regression" />
        </RunField>
        <RunField label={<>Branch {optional}</>}>
          <input className={fieldClass} value={branch} onChange={(e) => setBranch(e.target.value)} placeholder="main" />
        </RunField>
        <RunField label={<>Commit {optional}</>}>
          <input className={fieldClass} value={commitSha} onChange={(e) => setCommitSha(e.target.value)} placeholder="abc1234" />
        </RunField>
      </div>
      <div className="flex gap-2">
        <button type="submit" className={buttonClass} disabled={busy}>
          {busy ? 'Creating…' : 'Create run'}
        </button>
        <button type="button" className={secondaryButtonClass} onClick={onCancel}>
          Cancel
        </button>
      </div>
    </form>
  )
}

function RunField({ label, children }: { label: ReactNode; children: ReactNode }) {
  return (
    <label className="block space-y-1.5">
      <span className="font-medium">{label}</span>
      {children}
    </label>
  )
}
