import { AnimatePresence, motion } from 'framer-motion'
import { Database, Lock, Monitor, ShieldCheck, Server, TerminalSquare } from 'lucide-react'
import { useState } from 'react'
import {
  ARCH_NODES,
  GATEWAY_FLOWS,
  type ArchNodeInfo,
  type GatewayFlowId,
} from '../data/crosslab'
import { EASE_LAB, Reveal, SectionEyebrow } from './Motion'

const FLOW_ORDER: GatewayFlowId[] = ['selenium', 'playwright', 'novnc', 'android']

export function ArchitectureSection() {
  const [flowId, setFlowId] = useState<GatewayFlowId>('selenium')
  const [selectedNode, setSelectedNode] = useState<ArchNodeInfo['id']>('control')

  const flow = GATEWAY_FLOWS[flowId]
  const node = ARCH_NODES[selectedNode]

  const nodeClass = (id: ArchNodeInfo['id']) =>
    `group relative w-full rounded-[4px] border p-4 text-left transition-colors ${
      selectedNode === id
        ? 'border-[#e3ad3f] bg-[#1f1c16] text-[#f5f2eb]'
        : 'border-[#2d2923] bg-[#14120f] text-[#ded9cf] hover:border-[#534b3f] hover:bg-[#191612]'
    }`

  return (
    <section
      id="architecture"
      className="blueprint-dark border-b border-[#2d2923] bg-[#0d0c0a] py-20 text-[#f0ece4] lg:py-24"
    >
      <div className="mx-auto max-w-7xl px-5 sm:px-8">
        <Reveal>
          <SectionEyebrow index="02" label="Two-Hop Gateway Architecture" tone="dark" />
          <div className="flex flex-col justify-between gap-6 lg:flex-row lg:items-end">
            <div>
              <h2 className="max-w-xl text-[2rem] leading-[1.12] font-semibold tracking-[-0.025em] text-[#f5f2eb] sm:text-[2.45rem]">
                Clients never touch a container, VNC, or ADB port.
              </h2>
              <p className="mt-4 max-w-[60ch] text-[0.98rem] leading-[1.65] text-[#a9a295]">
                Every WebDriver, Playwright, and live-view packet passes through the control plane
                first, then crosses to the node gateway under a per-session secret that is wiped the
                moment the session ends (ADR 0003).
              </p>
            </div>

            <div className="flex flex-wrap gap-1 rounded-[3px] border border-[#2d2923] bg-[#14120f] p-1">
              {FLOW_ORDER.map((id) => {
                const active = flowId === id
                return (
                  <button
                    key={id}
                    type="button"
                    onClick={() => setFlowId(id)}
                    className={`relative rounded-[2px] px-3 py-1.5 font-mono text-[0.74rem] transition-colors ${
                      active ? 'text-[#0d0c0a]' : 'text-[#a9a295] hover:text-[#f0ece4]'
                    }`}
                  >
                    {active && (
                      <motion.span
                        layoutId="gateway-flow-tab"
                        transition={{ duration: 0.22, ease: EASE_LAB }}
                        className="absolute inset-0 rounded-[2px]"
                        style={{ backgroundColor: GATEWAY_FLOWS[id].accent }}
                      />
                    )}
                    <span className="relative z-10">{GATEWAY_FLOWS[id].label}</span>
                  </button>
                )
              })}
            </div>
          </div>
        </Reveal>

        {/* Interactive Two-Hop Diagram */}
        <Reveal delay={0.1} className="mt-12 rounded-[6px] border border-[#2d2923] bg-[#0a0907] p-5 sm:p-8">
          <div className="mb-6 flex flex-wrap items-center justify-between gap-3 border-b border-[#1f1c17] pb-4 font-mono text-[0.74rem]">
            <div className="flex items-center gap-2 text-[#e7e2d8]">
              <span
                className="live-dot h-2 w-2 rounded-full"
                style={{ backgroundColor: flow.accent }}
                aria-hidden="true"
              />
              <span>{flow.protocol}</span>
            </div>
            <div className="text-[#8f887b]">Click any component to inspect its role</div>
          </div>

          <div className="grid items-center gap-4 lg:grid-cols-[1fr_72px_1fr_72px_1fr_72px_1fr] lg:gap-0">
            {/* Client */}
            <button type="button" onClick={() => setSelectedNode('client')} className={nodeClass('client')}>
              <div className="mb-2 flex items-center justify-between">
                <TerminalSquare className="h-4 w-4 text-[#a9a295]" />
                <span className="font-mono text-[0.65rem] text-[#787166]">EDGE</span>
              </div>
              <div className="text-[0.9rem] font-semibold">Test Client</div>
              <div className="mt-1 font-mono text-[0.72rem] text-[#a9a295]">
                {flowId === 'novnc' ? 'Dashboard browser' : 'CI / SDK / curl'}
              </div>
            </button>

            <PacketConnector label="HOP 1" accent={flow.accent} />

            {/* Control plane */}
            <button type="button" onClick={() => setSelectedNode('control')} className={nodeClass('control')}>
              <div className="mb-2 flex items-center justify-between">
                <Server className="h-4 w-4" style={{ color: flow.accent }} />
                <span className="font-mono text-[0.65rem] text-[#787166]">API</span>
              </div>
              <div className="text-[0.9rem] font-semibold">Control Plane</div>
              <div className="mt-1 font-mono text-[0.72rem] text-[#a9a295]">
                YARP · Auth · Tickets
              </div>
            </button>

            <PacketConnector label="HOP 2" accent={flow.accent} delay={0.65} />

            {/* Node gateway */}
            <button type="button" onClick={() => setSelectedNode('gateway')} className={nodeClass('gateway')}>
              <div className="mb-2 flex items-center justify-between">
                <ShieldCheck className="h-4 w-4" style={{ color: flow.accent }} />
                <span className="font-mono text-[0.65rem] text-[#787166]">NODE</span>
              </div>
              <div className="text-[0.9rem] font-semibold">Node Gateway</div>
              <div className="mt-1 font-mono text-[0.72rem] text-[#a9a295]">
                Session key guard
              </div>
            </button>

            <PacketConnector label="LOCAL" accent={flow.accent} delay={1.3} />

            {/* Target runtime */}
            <button type="button" onClick={() => setSelectedNode('runtime')} className={nodeClass('runtime')}>
              <div className="mb-2 flex items-center justify-between">
                <Monitor className="h-4 w-4 text-[#a9a295]" />
                <span className="font-mono text-[0.65rem] text-[#787166]">ISOLATED</span>
              </div>
              <div className="text-[0.9rem] font-semibold">{flow.targetLabel}</div>
              <div className="mt-1 font-mono text-[0.72rem] text-[#a9a295]">{flow.targetDetail}</div>
            </button>
          </div>

          {/* Auth headers strip */}
          <div className="mt-6 grid gap-3 border-t border-[#1f1c17] pt-5 sm:grid-cols-2 lg:grid-cols-[1fr_1fr_1.4fr]">
            <button
              type="button"
              onClick={() => setSelectedNode('postgres')}
              className={`flex items-center gap-3 rounded-[4px] border px-3.5 py-2.5 text-left transition-colors ${
                selectedNode === 'postgres'
                  ? 'border-[#e3ad3f] bg-[#1f1c16]'
                  : 'border-[#25211b] bg-[#12100d] hover:border-[#4c453a]'
              }`}
            >
              <Database className="h-4 w-4 shrink-0 text-[#82b3da]" />
              <div className="min-w-0">
                <div className="text-[0.8rem] font-medium text-[#f0ece4]">PostgreSQL 17</div>
                <div className="truncate font-mono text-[0.7rem] text-[#8f887b]">
                  Nodes, sessions, artifacts
                </div>
              </div>
            </button>

            <button
              type="button"
              onClick={() => setSelectedNode('agent')}
              className={`flex items-center gap-3 rounded-[4px] border px-3.5 py-2.5 text-left transition-colors ${
                selectedNode === 'agent'
                  ? 'border-[#e3ad3f] bg-[#1f1c16]'
                  : 'border-[#25211b] bg-[#12100d] hover:border-[#4c453a]'
              }`}
            >
              <Lock className="h-4 w-4 shrink-0 text-[#e3ad3f]" />
              <div className="min-w-0">
                <div className="text-[0.8rem] font-medium text-[#f0ece4]">Node Agent Sync</div>
                <div className="truncate font-mono text-[0.7rem] text-[#8f887b]">
                  POST /sessions/sync (Bearer)
                </div>
              </div>
            </button>

            <div className="grid grid-cols-1 gap-3 rounded-[4px] border border-[#25211b] bg-[#12100d] px-3.5 py-2.5 font-mono text-[0.7rem] sm:grid-cols-2">
              <div className="min-w-0">
                <div className="text-[#787166]">HOP 1 AUTH</div>
                <div className="mt-0.5 break-words text-[#e7e2d8]">{flow.clientAuth}</div>
              </div>
              <div className="min-w-0">
                <div className="text-[#787166]">HOP 2 AUTH</div>
                <div className="mt-0.5 break-words" style={{ color: flow.accent }}>
                  {flow.hop2Header}
                </div>
              </div>
            </div>
          </div>

          {/* Detail Inspector */}
          <div className="mt-6 grid gap-6 border-t border-[#1f1c17] pt-6 lg:grid-cols-2">
            <AnimatePresence mode="wait">
              <motion.div
                key={node.id}
                initial={{ opacity: 0, y: 6 }}
                animate={{ opacity: 1, y: 0 }}
                exit={{ opacity: 0, y: -6 }}
                transition={{ duration: 0.2, ease: EASE_LAB }}
              >
                <div className="font-mono text-[0.7rem] tracking-[0.08em] uppercase text-[#e3ad3f]">
                  {node.project}
                </div>
                <h3 className="mt-1 text-[1.1rem] font-semibold text-[#f5f2eb]">{node.title}</h3>
                <p className="mt-2 text-[0.9rem] leading-[1.6] text-[#a9a295]">{node.summary}</p>
                <ul className="mt-3 space-y-1.5 text-[0.85rem] text-[#d5cfc4]">
                  {node.details.map((d) => (
                    <li key={d} className="flex items-start gap-2.5">
                      <span className="mt-2 h-1 w-1 shrink-0 rounded-full bg-[#e3ad3f]" />
                      <span>{d}</span>
                    </li>
                  ))}
                </ul>
              </motion.div>
            </AnimatePresence>

            <div className="rounded-[4px] border border-[#25211b] bg-[#110f0c] p-5">
              <div className="font-mono text-[0.7rem] tracking-[0.08em] uppercase text-[#9e9688]">
                Active guardrails · {flow.label}
              </div>
              <ul className="mt-3 space-y-2.5 text-[0.85rem] leading-[1.55] text-[#ded9cf]">
                {flow.guards.map((g) => (
                  <li key={g} className="flex items-start gap-2.5">
                    <span
                      className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full"
                      style={{ backgroundColor: flow.accent }}
                    />
                    <span>{g}</span>
                  </li>
                ))}
              </ul>
            </div>
          </div>
        </Reveal>
      </div>
    </section>
  )
}

function PacketConnector({
  label,
  accent,
  delay = 0,
}: {
  label: string
  accent: string
  delay?: number
}) {
  return (
    <div className="flex flex-col items-center justify-center py-1 lg:py-0" aria-hidden="true">
      <div className="mb-1.5 hidden font-mono text-[0.6rem] tracking-[0.1em] text-[#787166] lg:block">
        {label}
      </div>
      {/* Vertical pulse on mobile */}
      <div className="relative h-6 w-[2px] overflow-hidden bg-[#2f2a23] lg:hidden">
        <motion.div
          className="absolute left-0 top-0 h-3 w-full"
          style={{ backgroundColor: accent }}
          initial={{ y: '-100%' }}
          animate={{ y: '300%' }}
          transition={{
            duration: 1.8,
            delay,
            repeat: Infinity,
            ease: 'linear',
          }}
        />
      </div>
      {/* Horizontal pulse on desktop */}
      <div className="relative hidden h-[2px] w-full overflow-hidden bg-[#2f2a23] lg:block">
        <motion.div
          className="absolute left-0 top-0 h-full w-5"
          style={{ backgroundColor: accent }}
          initial={{ x: '-100%' }}
          animate={{ x: '420%' }}
          transition={{
            duration: 2.1,
            delay,
            repeat: Infinity,
            ease: 'linear',
          }}
        />
      </div>
    </div>
  )
}
