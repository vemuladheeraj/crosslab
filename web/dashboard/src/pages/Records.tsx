import { useCallback, useState } from 'react'
import { api } from '../api/client'
import { admin } from '../api/auth'
import type { ArtifactKind } from '../api/types'
import { Empty, ErrorBox, PageHeader, fieldClass } from '../components/ui'
import { formatBytes, formatDateTime } from '../lib/format'
import { artifactLabel } from '../lib/labels'
import { useResource } from '../lib/useResource'

const KINDS: ArtifactKind[] = ['Screenshot', 'Video', 'BrowserLog', 'NetworkLog', 'PlaywrightTrace', 'Logcat', 'UiHierarchy', 'Download', 'ContainerLog', 'Metadata']

/** Recent evidence across sessions the person can see. */
export function Artifacts() {
  const [kind, setKind] = useState('')
  const fetcher = useCallback((signal: AbortSignal) => admin.artifacts(kind || undefined)(signal), [kind])
  const artifacts = useResource(fetcher)
  return (
    <>
      <PageHeader title="Artifacts">Screenshots, recordings, logs and traces from recent sessions. They expire after the organization's retention period.</PageHeader>
      <label className="flex items-center gap-2">
        <span className="font-medium">Kind</span>
        <select className={fieldClass} value={kind} onChange={(e) => setKind(e.target.value)}>
          <option value="">All</option>
          {KINDS.map((k) => (
            <option key={k} value={k}>
              {artifactLabel(k)}
            </option>
          ))}
        </select>
      </label>
      {artifacts.error && <ErrorBox>{artifacts.error}</ErrorBox>}
      {artifacts.data?.length === 0 ? (
        <Empty title="No artifacts" />
      ) : (
        <table className="data-table">
          <thead>
            <tr>
              <th>File</th>
              <th className="hidden sm:table-cell">Session</th>
              <th className="hidden md:table-cell">Size</th>
              <th className="hidden sm:table-cell">Saved</th>
            </tr>
          </thead>
          <tbody>
            {artifacts.data?.map(({ artifact, sessionId, environmentId, testName }) => (
              <tr key={artifact.id}>
                <td className="w-full">
                  <a className="link font-medium break-all" href={api.artifactUrl(sessionId, artifact.id)} download={artifact.fileName}>
                    {artifact.fileName}
                  </a>
                  <div className="text-ink-soft">{artifactLabel(artifact.kind)}</div>
                </td>
                <td className="hidden sm:table-cell">
                  <a className="link" href={`#/sessions/${sessionId}`}>
                    {testName ?? environmentId}
                  </a>
                </td>
                <td className="hidden whitespace-nowrap tabular-nums md:table-cell">{formatBytes(artifact.sizeBytes)}</td>
                <td className="hidden whitespace-nowrap sm:table-cell">{formatDateTime(artifact.createdAt)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  )
}

/** The organization's audit trail. */
export function Audit() {
  const [action, setAction] = useState('')
  const fetcher = useCallback((signal: AbortSignal) => admin.audit(action || undefined)(signal), [action])
  const events = useResource(fetcher)
  return (
    <>
      <PageHeader title="Audit log">Who changed what, newest first. Kept for a year by default.</PageHeader>
      <label className="flex items-center gap-2">
        <span className="font-medium">Action</span>
        <input className={`${fieldClass} w-56`} placeholder="e.g. session.stop" value={action} onChange={(e) => setAction(e.target.value.trim())} />
      </label>
      {events.error && <ErrorBox>{events.error}</ErrorBox>}
      {events.data?.length === 0 ? (
        <Empty title="Nothing recorded" />
      ) : (
        <table className="data-table">
          <thead>
            <tr>
              <th>When</th>
              <th>Who</th>
              <th>Action</th>
              <th className="hidden md:table-cell">Detail</th>
              <th className="hidden lg:table-cell">Address</th>
            </tr>
          </thead>
          <tbody>
            {events.data?.map((e) => (
              <tr key={e.id}>
                <td className="whitespace-nowrap">{formatDateTime(e.at)}</td>
                <td className="whitespace-nowrap">
                  {e.actor}
                  {e.viaApiKey && <span className="text-ink-soft"> (key)</span>}
                </td>
                <td className="font-mono text-[0.8125rem] whitespace-nowrap">{e.action}</td>
                <td className="hidden w-full break-words md:table-cell">
                  {[e.targetType && `${e.targetType} ${e.targetId ?? ''}`, e.detail].filter(Boolean).join(': ')}
                </td>
                <td className="hidden whitespace-nowrap lg:table-cell">{e.ipAddress}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  )
}
