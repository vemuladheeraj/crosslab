import { useState } from 'react'
import { api } from '../api/client'
import type { NodeDto } from '../api/types'
import { isAndroidCapabilityTag, parseAndroidCapabilities, type CapabilityState } from '../lib/android'
import { formatMemory, formatRelative } from '../lib/format'
import { StatusBadge } from './StatusBadge'
import { ErrorBox, secondaryButtonClass } from './ui'

const androidTone: Record<CapabilityState, string> = {
  available: 'bg-emerald-50 text-emerald-700',
  unavailable: 'bg-slate-100 text-slate-600',
  unsupported: 'bg-rose-50 text-rose-700',
  unknown: 'bg-amber-50 text-amber-800',
}

function AndroidPill({ label, state }: { label: string; state: CapabilityState }) {
  return (
    <span className={`rounded px-1.5 py-0.5 text-[11px] font-medium ${androidTone[state]}`} title={`Android ${label}: ${state}`}>
      {label}: {state}
    </span>
  )
}

export function NodesTable({ nodes }: { nodes: NodeDto[] }) {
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
      <div className="rounded-xl border border-dashed border-slate-300 bg-white p-8 text-center">
        <p className="font-medium text-slate-800">No execution nodes yet</p>
        <p className="mt-1 text-sm text-slate-500">Start a node agent on this machine to register it:</p>
        <pre className="mx-auto mt-3 inline-block rounded-lg bg-slate-900 px-4 py-2 text-left text-xs text-slate-100">
          dotnet run --project src/NodeAgent/CrossLab.NodeAgent
        </pre>
      </div>
    )
  }

  return (
    <div className="space-y-3">
      {error && <ErrorBox>{error}</ErrorBox>}
      <div className="overflow-x-auto rounded-xl border border-slate-200 bg-white shadow-sm">
        <table className="min-w-full divide-y divide-slate-200 text-sm">
          <thead className="bg-slate-50 text-left text-xs font-medium uppercase tracking-wide text-slate-500">
            <tr>
              <th className="px-4 py-3">Node</th>
              <th className="px-4 py-3">Status</th>
              <th className="px-4 py-3">Platform</th>
              <th className="px-4 py-3">Resources</th>
              <th className="px-4 py-3">Capabilities</th>
              <th className="px-4 py-3">Last heartbeat</th>
              <th className="px-4 py-3">Actions</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-slate-100">
            {nodes.map((node) => (
              <tr key={node.id} className="hover:bg-slate-50">
                <td className="px-4 py-3">
                  <div className="font-medium text-slate-900">{node.name}</div>
                  <div className="font-mono text-xs text-slate-400">{node.id}</div>
                </td>
                <td className="px-4 py-3">
                  <StatusBadge status={node.status} />
                </td>
                <td className="px-4 py-3 text-slate-700">
                  <div>{node.operatingSystem}</div>
                  <div className="text-xs text-slate-500">
                    {node.architecture} · agent {node.agentVersion}
                  </div>
                </td>
                <td className="px-4 py-3 whitespace-nowrap text-slate-700">
                  {node.cpuCount} CPU · {formatMemory(node.memoryMb)}
                </td>
                <td className="px-4 py-3">
                  <div className="flex flex-wrap gap-1">
                    {node.capabilities
                      .filter((c) => !isAndroidCapabilityTag(c))
                      .map((c) => (
                        <span key={c} className="rounded bg-sky-50 px-1.5 py-0.5 font-mono text-xs text-sky-700">
                          {c}
                        </span>
                      ))}
                  </div>
                  {(() => {
                    const android = parseAndroidCapabilities(node.capabilities)
                    if (!android) return null
                    return (
                      <div className="mt-1.5 flex flex-wrap gap-1">
                        <span
                          className={`rounded px-1.5 py-0.5 text-[11px] font-medium ${
                            android.ready ? 'bg-emerald-50 text-emerald-700 ring-1 ring-inset ring-emerald-600/20' : 'bg-slate-100 text-slate-600'
                          }`}
                        >
                          {android.ready ? 'Android ready' : 'Android not ready'}
                        </span>
                        <AndroidPill label="runtime" state={android.runtimeAvailable ? 'available' : 'unavailable'} />
                        <AndroidPill label="emulator" state={android.emulator} />
                        <AndroidPill label="images" state={android.systemImages} />
                        <AndroidPill label="virt" state={android.virtualization} />
                        {android.appium && (
                          <>
                            <span
                              className={`rounded px-1.5 py-0.5 text-[11px] font-medium ${
                                android.appium.running
                                  ? 'bg-emerald-50 text-emerald-700'
                                  : androidTone[android.appium.server]
                              }`}
                              title={`Appium server: ${android.appium.running ? 'running' : android.appium.server}`}
                            >
                              appium: {android.appium.running ? 'running' : android.appium.server}
                            </span>
                            <AndroidPill label="uiautomator2" state={android.appium.uiautomator2} />
                          </>
                        )}
                      </div>
                    )
                  })()}
                </td>
                <td className="px-4 py-3 whitespace-nowrap text-slate-600" title={node.lastHeartbeatAt}>
                  {formatRelative(node.lastHeartbeatAt)}
                </td>
                <td className="px-4 py-3 whitespace-nowrap">
                  {(node.status === 'Online' || node.status === 'Draining') && (
                    <button
                      type="button"
                      className={secondaryButtonClass}
                      disabled={busyId === node.id}
                      onClick={() => toggleDrain(node)}
                    >
                      {node.status === 'Draining' ? 'Resume' : 'Drain'}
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
