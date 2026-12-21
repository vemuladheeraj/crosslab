import { useState } from 'react'
import { api } from '../api/client'
import type { SessionDto } from '../api/types'
import { formatRelative } from '../lib/format'
import { sessionControls, formatDuration, sessionName, sessionTitle } from '../lib/sessions'
import { StatusBadge } from './StatusBadge'
import { ErrorBox } from './ui'

export function SessionsTable({ sessions }: { sessions: SessionDto[] }) {
  const [error, setError] = useState<string>()

  const stop = (id: string) => {
    setError(undefined)
    api.stopSession(id).catch((e: Error) => setError(e.message))
  }

  return (
    <div className="space-y-3">
      {error && <ErrorBox>{error}</ErrorBox>}
      <table className="data-table">
        <thead>
          <tr>
            <th>Session</th>
            <th>Status</th>
            <th className="hidden md:table-cell">Mode</th>
            <th className="hidden 2xl:table-cell">Node</th>
            <th className="hidden sm:table-cell">Started</th>
            <th className="hidden sm:table-cell">Duration</th>
            <th className="hidden sm:table-cell">
              <span className="sr-only">Actions</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {sessions.map((s) => (
            <tr key={s.id}>
              <td className="w-full">
                <a className="font-medium hover:underline" href={`#/sessions/${s.id}`}>
                  {sessionName(s)}
                </a>
                <div className="text-ink-soft">
                  {[s.testName && sessionTitle(s), s.engine, s.recordVideo && 'recorded'].filter(Boolean).join(', ')}
                  <span className="sm:hidden">, {formatRelative(s.createdAt)}</span>
                </div>
              </td>
              <td>
                <StatusBadge status={s.state} />
              </td>
              <td className="hidden md:table-cell">{s.mode}</td>
              <td className="hidden whitespace-nowrap 2xl:table-cell">{s.nodeName ?? 'Not assigned'}</td>
              <td className="hidden whitespace-nowrap sm:table-cell" title={new Date(s.createdAt).toLocaleString()}>
                {formatRelative(s.createdAt)}
              </td>
              <td className="hidden whitespace-nowrap sm:table-cell">{formatDuration(s.createdAt, s.endedAt)}</td>
              <td className="hidden text-right sm:table-cell">
                {sessionControls(s).stop && (
                  <button type="button" className="link font-medium" onClick={() => stop(s.id)}>
                    Stop<span className="sr-only"> {sessionName(s)}</span>
                  </button>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
