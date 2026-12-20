import { useState, type FormEvent } from 'react'
import { api } from '../api/client'
import { StatusBadge } from '../components/StatusBadge'
import { Empty, ErrorBox, Polled, Section, buttonClass, cardClass } from '../components/ui'
import { formatRelative } from '../lib/format'
import { formatDuration } from '../lib/sessions'
import { usePolling } from '../lib/usePolling'

const fieldClass = 'mt-1 block w-full rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-sm'

export function Runs() {
  const runs = usePolling(api.runs, 4000)
  const [creating, setCreating] = useState(false)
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

  return (
    <Section
      title="Test runs"
      aside={
        <button type="button" className={buttonClass} onClick={() => setCreating((v) => !v)}>
          {creating ? 'Cancel' : 'New run'}
        </button>
      }
    >
      {creating && (
        <form onSubmit={submit} className={`mb-4 max-w-xl space-y-3 p-4 ${cardClass}`}>
          {error && <ErrorBox>{error}</ErrorBox>}
          <label className="block text-sm font-medium">
            Name
            <input className={fieldClass} required value={name} onChange={(e) => setName(e.target.value)} placeholder="Nightly regression" />
          </label>
          <div className="grid grid-cols-2 gap-3">
            <label className="block text-sm font-medium">
              Branch (optional)
              <input className={fieldClass} value={branch} onChange={(e) => setBranch(e.target.value)} placeholder="main" />
            </label>
            <label className="block text-sm font-medium">
              Commit SHA (optional)
              <input className={fieldClass} value={commitSha} onChange={(e) => setCommitSha(e.target.value)} placeholder="abc1234" />
            </label>
          </div>
          <button type="submit" className={buttonClass} disabled={busy}>
            {busy ? 'Creating…' : 'Create run'}
          </button>
        </form>
      )}

      <Polled state={runs}>
        {(data) =>
          data.length === 0 ? (
            <Empty title="No test runs yet">Group sessions into a test run to track CI and QA history.</Empty>
          ) : (
            <div className={`overflow-x-auto ${cardClass}`}>
              <table className="min-w-full divide-y divide-slate-200 text-sm">
                <thead className="bg-slate-50 text-left text-xs font-medium uppercase tracking-wide text-slate-500">
                  <tr>
                    <th className="px-4 py-3">Run</th>
                    <th className="px-4 py-3">Status</th>
                    <th className="px-4 py-3">Branch / Commit</th>
                    <th className="px-4 py-3">Sessions</th>
                    <th className="px-4 py-3">Started</th>
                    <th className="px-4 py-3">Duration</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-slate-100">
                  {data.map((r) => (
                    <tr key={r.id} className="hover:bg-slate-50">
                      <td className="px-4 py-3">
                        <a className="font-medium text-sky-700 hover:underline" href={`#/runs/${r.id}`}>
                          {r.name}
                        </a>
                        <div className="font-mono text-xs text-slate-400">{r.id.slice(0, 8)}</div>
                      </td>
                      <td className="px-4 py-3">
                        <StatusBadge status={r.status} />
                      </td>
                      <td className="px-4 py-3 text-slate-700">
                        {r.branch ?? '—'}
                        {r.commitSha && <span className="ml-2 font-mono text-xs text-slate-500">{r.commitSha.slice(0, 8)}</span>}
                      </td>
                      <td className="px-4 py-3 whitespace-nowrap text-slate-700">
                        {r.totalSessions} total · <span className="text-emerald-700">{r.completedSessions} ok</span> ·{' '}
                        <span className="text-rose-700">{r.failedSessions} failed</span>
                      </td>
                      <td className="px-4 py-3 whitespace-nowrap text-slate-600" title={r.startedAt}>
                        {formatRelative(r.startedAt)}
                      </td>
                      <td className="px-4 py-3 whitespace-nowrap text-slate-600">{formatDuration(r.startedAt, r.endedAt)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )
        }
      </Polled>
    </Section>
  )
}
