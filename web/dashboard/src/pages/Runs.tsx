import { useState, type FormEvent, type ReactNode } from 'react'
import { api } from '../api/client'
import { ResultBar } from '../components/ResultBar'
import { StatusBadge } from '../components/StatusBadge'
import { Empty, ErrorBox, PageHeader, Polled, buttonClass, fieldClass, secondaryButtonClass } from '../components/ui'
import { formatRelative } from '../lib/format'
import { formatDuration } from '../lib/sessions'
import { useAuth } from '../lib/auth'
import { usePolling } from '../lib/usePolling'

export function Runs() {
  const { can } = useAuth()
  const runs = usePolling(api.runs, 4000)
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
        Sessions grouped by build, branch or test pass.
      </PageHeader>

      {creating && <NewRunForm onCancel={() => setCreating(false)} />}

      <Polled state={runs}>
        {(data) =>
          data.length === 0 ? (
            <Empty title="No test runs yet">Group sessions into a test run to track CI and QA history.</Empty>
          ) : (
            <table className="data-table">
              <thead>
                <tr>
                  <th>Run</th>
                  <th className="hidden sm:table-cell">Status</th>
                  <th>Sessions</th>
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
                      <div className="w-28 sm:w-36">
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
          )
        }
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
