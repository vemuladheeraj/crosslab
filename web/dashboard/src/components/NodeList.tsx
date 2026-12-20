import { useState, type ReactNode } from 'react'
import { api } from '../api/client'
import type { NodeDto, SessionDto } from '../api/types'
import { parseAndroidCapabilities, type AndroidCapabilitySummary } from '../lib/android'
import { formatMemory, formatRelative } from '../lib/format'
import { groupCapabilities } from '../lib/labels'
import { reservedCpu } from '../lib/sessions'
import { StatusBadge } from './StatusBadge'
import { Empty, ErrorBox, secondaryButtonClass } from './ui'

export function NodeList({ nodes, sessions }: { nodes: NodeDto[]; sessions: SessionDto[] }) {
  const [busyId, setBusyId] = useState<string>()
  const [error, setError] = useState<string>()

  const toggleDrain = (node: NodeDto) => {
    setBusyId(node.id)
    setError(undefined)
    const action = node.status === 'Draining' ? api.undrainNode(node.id) : api.drainNode(node.id)
    action
      .catch((e: Error) => setError(e.message))
      .finally(() => setBusyId(undefined))
  }

  if (nodes.length === 0) {
    return (
      <Empty title="No execution nodes yet">
        <p>Start a node agent on this machine to register it:</p>
        <pre className="mt-3 overflow-x-auto rounded bg-raised px-3 py-2 font-mono text-[0.8125rem] text-ink">
          dotnet run --project src/NodeAgent/CrossLab.NodeAgent
        </pre>
      </Empty>
    )
  }

  return (
    <div className="space-y-3">
      {error && <ErrorBox>{error}</ErrorBox>}
      <ul className="divide-y divide-line border-y border-line">
        {nodes.map((node) => {
          const android = parseAndroidCapabilities(node.capabilities)
          const reserved = reservedCpu(sessions, node.id)
          return (
            <li key={node.id} className="space-y-4 py-5">
              <div className="flex items-start justify-between gap-3">
                <div className="min-w-0">
                  <div className="flex flex-wrap items-baseline gap-x-4">
                    <h3 className="text-base font-medium break-words" title={node.id}>
                      {node.name}
                    </h3>
                    <StatusBadge status={node.status} />
                  </div>
                  <p className="text-ink-soft">
                    {node.operatingSystem}, {node.architecture.toLowerCase()}, agent {node.agentVersion}. Last seen{' '}
                    {formatRelative(node.lastHeartbeatAt)}.
                  </p>
                </div>
                {(node.status === 'Online' || node.status === 'Draining') && (
                  <button
                    type="button"
                    className={secondaryButtonClass}
                    disabled={busyId === node.id}
                    title={node.status === 'Draining' ? 'Accept new sessions again' : 'Finish current sessions and accept no new ones'}
                    onClick={() => toggleDrain(node)}
                  >
                    {node.status === 'Draining' ? 'Resume' : 'Drain'}
                  </button>
                )}
              </div>

              <div>
                <div className="flex justify-between gap-3 tabular-nums">
                  <span>
                    {reserved} of {node.cpuCount} CPUs reserved
                  </span>
                  <span className="text-ink-soft">{formatMemory(node.memoryMb)} memory</span>
                </div>
                <div className="mt-1.5 h-1.5 overflow-hidden rounded-[2px] bg-line" aria-hidden>
                  <div className="h-full bg-ink" style={{ width: `${Math.min(100, (reserved / node.cpuCount) * 100)}%` }} />
                </div>
              </div>

              <dl className="grid grid-cols-[6rem_minmax(0,1fr)] gap-x-3 gap-y-1">
                {groupCapabilities(node.capabilities).map((g) => (
                  <Row key={g.label} label={g.label}>
                    {g.values.join(', ')}
                  </Row>
                ))}
                {android && (
                  <Row label="Android">
                    {android.ready ? 'Ready' : 'Not ready'}
                    <span className="block text-ink-soft">{androidDetails(android)}</span>
                  </Row>
                )}
                {android?.appium && (
                  <Row label="Appium">
                    {android.appium.running ? 'Server running' : `Server ${android.appium.server}`}
                    <span className="block text-ink-soft">UiAutomator2 {android.appium.uiautomator2}</span>
                  </Row>
                )}
              </dl>
            </li>
          )
        })}
      </ul>
    </div>
  )
}

const androidDetails = (a: AndroidCapabilitySummary) =>
  [
    `Runtime ${a.runtimeAvailable ? 'available' : 'unavailable'}`,
    `emulator ${a.emulator}`,
    `system images ${a.systemImages}`,
    `virtualization ${a.virtualization}`,
  ].join(', ')

function Row({ label, children }: { label: string; children: ReactNode }) {
  return (
    <>
      <dt className="text-ink-soft">{label}</dt>
      <dd className="min-w-0">{children}</dd>
    </>
  )
}
