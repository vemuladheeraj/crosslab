import { useState, type FormEvent } from 'react'
import { api } from '../api/client'
import { admin } from '../api/auth'
import type { NodeDto } from '../api/types'
import { NodeList } from '../components/NodeList'
import { StatusBadge } from '../components/StatusBadge'
import { Empty, ErrorBox, PageHeader, Polled, Section, buttonClass, fieldClass, secondaryButtonClass } from '../components/ui'
import { useAuth } from '../lib/auth'
import { formatDateTime, formatMemory, formatRelative } from '../lib/format'
import { usePolling } from '../lib/usePolling'
import { useAction, useResource } from '../lib/useResource'

/** Nodes with health, resources and, for managers, pairing and lifecycle actions. */
export function Nodes() {
  const { can } = useAuth()
  const nodes = usePolling(api.nodes, 5000)
  const sessions = usePolling(api.sessions, 5000)
  const action = useAction()
  const [code, setCode] = useState<{ code: string; expiresAt: string }>()
  const manage = can('nodes:manage')

  return (
    <>
      <PageHeader
        title="Nodes"
        actions={
          manage && (
            <button type="button" className={buttonClass} disabled={action.busy} onClick={() => void action.run(async () => setCode(await admin.pairingCode()))}>
              Pair a node
            </button>
          )
        }
      >
        Machines that run browsers and emulators. Drained nodes finish their sessions and take no new ones; nodes in maintenance take none.
      </PageHeader>
      {action.error && <ErrorBox>{action.error}</ErrorBox>}
      {code && (
        <div className="rounded border border-line px-4 py-3">
          <p>
            Start the agent on the new machine with these settings (environment variables or appsettings). The code works once, until {formatDateTime(code.expiresAt)}; the node then gets its own secret.
          </p>
          <pre className="mt-2 overflow-x-auto rounded bg-raised px-3 py-2 font-mono text-[0.8125rem]">
            {`Agent__ControlPlaneUrl=${window.location.origin}/\nAgent__RegistrationToken=${code.code}`}
          </pre>
        </div>
      )}
      <Polled state={nodes}>
        {(data) => (
          <>
            <NodeHealth nodes={data} manage={manage} busy={action.busy} onAction={(n, a) => {
              const confirmText = a === 'revoke' ? `Revoke ${n.name}? It stops at once and must be paired again.` : a === 'rotate' ? `Give ${n.name} a new secret at its next heartbeat?` : undefined
              if (confirmText && !window.confirm(confirmText)) return
              void action.run(() => admin.nodeAction(n.id, a))
            }} />
            <Section title="Capabilities">
              <NodeList nodes={data.filter((n) => n.status !== 'Revoked')} sessions={sessions.data ?? []} />
            </Section>
          </>
        )}
      </Polled>
    </>
  )
}

function NodeHealth({ nodes, manage, busy, onAction }: {
  nodes: NodeDto[]
  manage: boolean
  busy: boolean
  onAction: (node: NodeDto, action: 'drain' | 'undrain' | 'maintenance' | 'rotate' | 'revoke') => void
}) {
  if (nodes.length === 0) return <Empty title="No nodes yet">Pair a node to run sessions.</Empty>
  return (
    <table className="data-table">
      <thead>
        <tr>
          <th>Node</th>
          <th>Status</th>
          <th className="hidden md:table-cell">CPU</th>
          <th className="hidden md:table-cell">Memory</th>
          <th className="hidden lg:table-cell">Disk free</th>
          <th className="hidden sm:table-cell">Sessions</th>
          <th className="hidden sm:table-cell">Heartbeat</th>
          {manage && <th>Actions</th>}
        </tr>
      </thead>
      <tbody>
        {nodes.map((n) => (
          <tr key={n.id} className={n.status === 'Revoked' ? 'text-ink-soft' : undefined}>
            <td className="w-full">
              <div className="font-medium">{n.name}</div>
              <div className="text-ink-soft">
                {n.operatingSystem} {n.architecture.toLowerCase()}, agent {n.agentVersion}
                {n.isShared && ', shared'}
                {n.rotationPending && ', new secret pending'}
              </div>
              {n.capabilities.includes('problem:tls-required') ? (
                <div className="text-bad">Gets no sessions: its gateway must use https</div>
              ) : (
                n.transport === 'Http' && <div className="text-ink-soft">Session traffic to this node is not encrypted</div>
              )}
            </td>
            <td>
              <StatusBadge status={n.status} />
            </td>
            <td className="hidden whitespace-nowrap tabular-nums md:table-cell">
              {n.cpuPercent != null ? `${Math.round(n.cpuPercent)}%` : '–'} of {n.cpuCount}
            </td>
            <td className="hidden whitespace-nowrap tabular-nums md:table-cell">
              {n.memoryUsedMb != null ? `${formatMemory(n.memoryUsedMb)} of ` : ''}
              {formatMemory(n.memoryMb)}
            </td>
            <td className="hidden whitespace-nowrap tabular-nums lg:table-cell">{n.diskFreeMb != null ? formatMemory(n.diskFreeMb) : '–'}</td>
            <td className="hidden tabular-nums sm:table-cell">
              {n.activeSessions ?? 0}
              {n.maxSessions != null && ` of ${n.maxSessions}`}
            </td>
            <td className="hidden whitespace-nowrap sm:table-cell">{formatRelative(n.lastHeartbeatAt)}</td>
            {manage && (
              <td className="whitespace-nowrap">
                {n.status !== 'Revoked' && (
                  <select
                    className={fieldClass}
                    aria-label={`Change ${n.name}`}
                    value=""
                    disabled={busy}
                    onChange={(e) => onAction(n, e.target.value as 'drain')}
                  >
                    <option value="">Change…</option>
                    {n.status === 'Online' && <option value="drain">Drain</option>}
                    {n.status === 'Online' && <option value="maintenance">Maintenance</option>}
                    {(n.status === 'Draining' || n.status === 'Maintenance') && <option value="undrain">Resume</option>}
                    <option value="rotate">Rotate secret</option>
                    <option value="revoke">Revoke</option>
                  </select>
                )}
              </td>
            )}
          </tr>
        ))}
      </tbody>
    </table>
  )
}

/** Android emulator images on the nodes and who is using them. */
export function Devices() {
  const { can } = useAuth()
  const devices = usePolling(admin.devices, 5000)
  return (
    <>
      <PageHeader title="Android devices" actions={can('sessions:create') && !!devices.data?.length && <a className={buttonClass} href="#/new/android">New Android session</a>}>
        Emulator images (AVDs) the nodes offer. Physical devices are not supported.
      </PageHeader>
      <Polled state={devices}>
        {(data) =>
          data.length === 0 ? (
            <Empty title="No Android images">A node with the Android runtime ready reports its AVDs here.</Empty>
          ) : (
            <table className="data-table">
              <thead>
                <tr>
                  <th>Image</th>
                  <th>State</th>
                  <th className="hidden sm:table-cell">Node</th>
                  <th className="hidden md:table-cell">Appium</th>
                  <th>In use by</th>
                </tr>
              </thead>
              <tbody>
                {data.map((d) => (
                  <tr key={`${d.nodeId}/${d.avdName}`}>
                    <td className="w-full font-medium">{d.avdName}</td>
                    <td>
                      <StatusBadge status={d.state} />
                      {d.reservedUntil && <div className="text-ink-soft">until {formatDateTime(d.reservedUntil)}</div>}
                    </td>
                    <td className="hidden sm:table-cell">
                      {d.nodeName} <span className="text-ink-soft">({d.nodeStatus.toLowerCase()})</span>
                    </td>
                    <td className="hidden md:table-cell">{d.appiumAvailable ? 'Running' : 'Not running'}</td>
                    <td>{d.sessionId ? <a className="link" href={`#/sessions/${d.sessionId}`}>Session</a> : '–'}</td>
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

export function Reservations() {
  const { can, me } = useAuth()
  const reservations = useResource(admin.reservations)
  const nodes = useResource(api.nodes)
  const devices = useResource(admin.devices)
  const projects = useResource(admin.projects)
  const action = useAction()
  const now = new Date()
  const hour = new Date(Math.ceil(now.getTime() / 3_600_000) * 3_600_000)
  const local = (d: Date) => new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16)
  const [form, setForm] = useState({ nodeId: '', avdName: '', projectId: '', startsAt: local(hour), endsAt: local(new Date(hour.getTime() + 3_600_000)), note: '' })

  const reserve = (event: FormEvent) => {
    event.preventDefault()
    void action.run(
      () =>
        admin.reserve({
          nodeId: form.nodeId,
          avdName: form.avdName || null,
          projectId: form.projectId || null,
          startsAt: new Date(form.startsAt).toISOString(),
          endsAt: new Date(form.endsAt).toISOString(),
          note: form.note || null,
        }),
      reservations.reload,
    )
  }

  const nodeName = (id: string) => nodes.data?.find((n) => n.id === id)?.name ?? 'Shared node'
  const avds = devices.data?.filter((d) => d.nodeId === form.nodeId) ?? []

  return (
    <>
      <PageHeader title="Reservations">
        A reservation holds a node or one of its Android images for a project. Others cannot start sessions on it meanwhile.
      </PageHeader>
      {(reservations.error || action.error) && <ErrorBox>{reservations.error ?? action.error}</ErrorBox>}
      {reservations.data?.length === 0 ? (
        <Empty title="No reservations" />
      ) : (
        <table className="data-table">
          <thead>
            <tr>
              <th>What</th>
              <th>When</th>
              <th className="hidden sm:table-cell">Status</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            {reservations.data?.map((r) => (
              <tr key={r.id}>
                <td className="w-full">
                  <div className="font-medium">{r.avdName ? `${r.avdName} on ${nodeName(r.nodeId)}` : nodeName(r.nodeId)}</div>
                  <div className="text-ink-soft">
                    {projects.data?.find((p) => p.id === r.projectId)?.name}
                    {r.note && `: ${r.note}`}
                  </div>
                </td>
                <td className="whitespace-nowrap">
                  {formatDateTime(r.startsAt)} to {formatDateTime(r.endsAt)}
                </td>
                <td className="hidden sm:table-cell">{r.status}</td>
                <td>
                  {(r.status === 'Active' || r.status === 'Upcoming') && (r.createdBy === me?.user.id || can('reservations:manage')) && (
                    <button type="button" className={secondaryButtonClass} disabled={action.busy} onClick={() => void action.run(() => admin.cancelReservation(r.id), reservations.reload)}>
                      Cancel
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {can('reservations:create') && (
        <Section title="Reserve">
          <form className="flex flex-wrap items-end gap-3" onSubmit={reserve}>
            <label className="space-y-1">
              <span className="block font-medium">Node</span>
              <select className={fieldClass} required value={form.nodeId} onChange={(e) => setForm({ ...form, nodeId: e.target.value, avdName: '' })}>
                <option value="">Choose…</option>
                {nodes.data?.filter((n) => n.status !== 'Revoked').map((n) => (
                  <option key={n.id} value={n.id}>
                    {n.name}
                  </option>
                ))}
              </select>
            </label>
            <label className="space-y-1">
              <span className="block font-medium">Android image</span>
              <select className={fieldClass} value={form.avdName} onChange={(e) => setForm({ ...form, avdName: e.target.value })}>
                <option value="">Whole node</option>
                {avds.map((d) => (
                  <option key={d.avdName}>{d.avdName}</option>
                ))}
              </select>
            </label>
            <label className="space-y-1">
              <span className="block font-medium">Project</span>
              <select className={fieldClass} value={form.projectId} onChange={(e) => setForm({ ...form, projectId: e.target.value })}>
                <option value="">Default</option>
                {projects.data?.filter((p) => !p.archivedAt).map((p) => (
                  <option key={p.id} value={p.id}>
                    {p.name}
                  </option>
                ))}
              </select>
            </label>
            <label className="space-y-1">
              <span className="block font-medium">From</span>
              <input className={fieldClass} type="datetime-local" required value={form.startsAt} onChange={(e) => setForm({ ...form, startsAt: e.target.value })} />
            </label>
            <label className="space-y-1">
              <span className="block font-medium">Until</span>
              <input className={fieldClass} type="datetime-local" required value={form.endsAt} onChange={(e) => setForm({ ...form, endsAt: e.target.value })} />
            </label>
            <label className="space-y-1">
              <span className="block font-medium">Note</span>
              <input className={`${fieldClass} w-48`} maxLength={200} value={form.note} onChange={(e) => setForm({ ...form, note: e.target.value })} />
            </label>
            <button className={buttonClass} disabled={action.busy}>
              Reserve
            </button>
          </form>
        </Section>
      )}
    </>
  )
}
