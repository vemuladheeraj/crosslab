import { useState } from 'react'
import { api } from '../api/client'
import type { SessionDto } from '../api/types'
import { formatRelative } from '../lib/format'
import { canStop, formatDuration } from '../lib/sessions'
import { StatusBadge } from './StatusBadge'
import { Empty, ErrorBox, buttonClass, cardClass, secondaryButtonClass } from './ui'

export function SessionsTable({ sessions }: { sessions: SessionDto[] }) {
  const [error, setError] = useState<string>()

  if (sessions.length === 0) {
    return (
      <Empty title="No browser sessions yet">
        <a className={buttonClass} href="#/new">
          New session
        </a>
      </Empty>
    )
  }

  const stop = (id: string) => {
    setError(undefined)
    api.stopSession(id).catch((e: Error) => setError(e.message))
  }

  return (
    <div className="space-y-3">
      {error && <ErrorBox>{error}</ErrorBox>}
      <div className={`overflow-x-auto ${cardClass}`}>
        <table className="min-w-full divide-y divide-slate-200 text-sm">
          <thead className="bg-slate-50 text-left text-xs font-medium uppercase tracking-wide text-slate-500">
            <tr>
              <th className="px-4 py-3">Browser</th>
              <th className="px-4 py-3">Engine</th>
              <th className="px-4 py-3">Status</th>
              <th className="px-4 py-3">Mode</th>
              <th className="px-4 py-3">Node</th>
              <th className="px-4 py-3">Created</th>
              <th className="px-4 py-3">Duration</th>
              <th className="px-4 py-3">Actions</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-slate-100">
            {sessions.map((s) => (
              <tr key={s.id} className="hover:bg-slate-50">
                <td className="px-4 py-3">
                  <a className="font-medium text-sky-700 hover:underline" href={`#/sessions/${s.id}`}>
                    {s.testName ? `${s.testName} · ` : ''}
                    {s.browser} {s.browserVersion}
                  </a>
                  <div className="flex items-center gap-2 font-mono text-xs text-slate-400">
                    <span>{s.id.slice(0, 8)}</span>
                    {s.recordVideo && <span className="rounded bg-slate-100 px-1 font-sans text-[10px] text-slate-600">video</span>}
                  </div>
                </td>
                <td className="px-4 py-3 text-slate-700">{s.engine}</td>
                <td className="px-4 py-3">
                  <StatusBadge status={s.state} />
                </td>
                <td className="px-4 py-3 text-slate-700">{s.mode}</td>
                <td className="px-4 py-3 text-slate-700">{s.nodeName ?? '—'}</td>
                <td className="px-4 py-3 whitespace-nowrap text-slate-600" title={s.createdAt}>
                  {formatRelative(s.createdAt)}
                </td>
                <td className="px-4 py-3 whitespace-nowrap text-slate-600">{formatDuration(s.createdAt, s.endedAt)}</td>
                <td className="px-4 py-3">
                  {canStop(s.state) && (
                    <button type="button" className={secondaryButtonClass} onClick={() => stop(s.id)}>
                      Stop
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}
