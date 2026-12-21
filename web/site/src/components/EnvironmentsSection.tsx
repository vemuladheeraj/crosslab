import { AnimatePresence, motion } from 'framer-motion'
import { Check, Layers, ShieldAlert } from 'lucide-react'
import { useState } from 'react'
import { ENVIRONMENTS, MULTI_VERSION_CONFIG_SNIPPET } from '../data/crosslab'
import { CodeBlock } from './CodeBlock'
import { EASE_LAB, Reveal, SectionEyebrow } from './Motion'

const ENGINE_FILTERS = ['All', 'Selenium', 'Playwright', 'Appium'] as const

const ENGINE_BADGES: Record<'Selenium' | 'Playwright' | 'Appium', string> = {
  Selenium: 'border-[#c8c1b4] bg-[#f3f1ec] text-[#454139]',
  Playwright: 'border-[#9ec0da] bg-[#eef4f8] text-[#1f4d73]',
  Appium: 'border-[#dfc082] bg-[#faf3e3] text-[#7a5006]',
}

const PRINCIPLES = [
  {
    title: 'Multiple pinned browser versions side by side',
    body: 'Sessions:Environments is a keyed dictionary of exact upstream image tags. Run current and previous versions of Chrome, Firefox, Edge, Chromium, or WebKit concurrently — :latest tags are rejected at startup.',
  },
  {
    title: 'Zero reinvented browsers or WebDriver',
    body: 'CrossLab wraps upstream Selenium standalone images, official Microsoft Playwright servers, Android Emulator, and Appium 4.1 behind one consistent contract.',
  },
  {
    title: 'Hardened per-session isolation & evidence',
    body: 'Each session runs in its own container and network with egress controls, then saves SHA-256 verified screenshots, console logs, container logs, MP4 video, or redacted Logcat before teardown.',
  },
]

export function EnvironmentsSection() {
  const [filter, setFilter] = useState<(typeof ENGINE_FILTERS)[number]>('All')
  const [view, setView] = useState<'catalog' | 'matrix'>('catalog')
  const [copiedId, setCopiedId] = useState<string | null>(null)

  const visible =
    filter === 'All' ? ENVIRONMENTS : ENVIRONMENTS.filter((e) => e.engine === filter)

  const copyPayload = async (id: string) => {
    const payload =
      id === 'android'
        ? JSON.stringify({ environmentId: 'android', mode: 'Automated', avdName: 'crosslab_tv_val' }, null, 2)
        : JSON.stringify(
            { environmentId: id, mode: id.startsWith('playwright') ? 'Automated' : 'Manual' },
            null,
            2,
          )
    try {
      await navigator.clipboard.writeText(payload)
      setCopiedId(id)
      window.setTimeout(() => setCopiedId(null), 1500)
    } catch {
      setCopiedId(null)
    }
  }

  return (
    <section
      id="runtimes"
      className="blueprint-light border-b border-[#e2dfd7] bg-[#faf9f6] py-20 text-[#191815] lg:py-24"
    >
      <div className="mx-auto max-w-7xl px-5 sm:px-8">
        <div className="grid gap-12 lg:grid-cols-[minmax(0,0.95fr)_minmax(0,1.05fr)] lg:gap-16">
          <Reveal>
            <SectionEyebrow index="01" label="Why CrossLab" tone="light" />
            <h2 className="max-w-md text-[2rem] leading-[1.12] font-semibold tracking-[-0.025em] text-[#191815] sm:text-[2.4rem]">
              Don’t reinvent browsers, emulators, or WebDriver.
            </h2>
            <p className="mt-5 max-w-[48ch] text-[1rem] leading-[1.65] text-[#5b574e]">
              Teams running self-hosted tests usually end up gluing together Selenium Grid hacks,
              ad-hoc Playwright scripts, and fragile emulator scripts. CrossLab replaces that glue
              with one control plane, one scheduler, and one audit trail.
            </p>
          </Reveal>

          <Reveal delay={0.08} className="divide-y divide-[#e2dfd7] border-y border-[#e2dfd7]">
            {PRINCIPLES.map((item, idx) => (
              <div key={item.title} className="grid gap-2 py-5 sm:grid-cols-[2.5rem_1fr] sm:gap-4">
                <span className="font-mono text-[0.75rem] text-[#8c610d] tabular-nums">
                  0{idx + 1}
                </span>
                <div>
                  <h3 className="text-[0.975rem] font-semibold text-[#191815]">{item.title}</h3>
                  <p className="mt-1 text-[0.925rem] leading-[1.6] text-[#5b574e]">{item.body}</p>
                </div>
              </div>
            ))}
          </Reveal>
        </div>

        {/* Real Environment Catalog table straight from CrossLab.Api/appsettings.json */}
        <Reveal delay={0.12} className="mt-20">
          <div className="mb-6 flex flex-col justify-between gap-4 border-b border-[#e2dfd7] pb-5 sm:flex-row sm:items-end">
            <div>
              <div className="flex items-center gap-2 font-mono text-[0.72rem] tracking-[0.08em] uppercase text-[#5b574e]">
                <Layers className="h-3.5 w-3.5 text-[#8c610d]" />
                <span>Sessions:Environments catalog</span>
              </div>
              <h3 className="mt-1.5 text-[1.35rem] font-semibold tracking-[-0.015em] text-[#191815]">
                Different browsers — and different versions of each
              </h3>
              <p className="mt-1 text-[0.9rem] text-[#5b574e]">
                Add any keyed environment ID with a pinned image tag to test multiple releases concurrently.
              </p>
            </div>

            <div className="flex flex-wrap items-center gap-2">
              <div className="flex items-center gap-1 rounded-[3px] border border-[#dad6cc] bg-[#f3f1ec] p-1">
                {(
                  [
                    { id: 'catalog', label: 'Default catalog' },
                    { id: 'matrix', label: 'Multi-version JSON' },
                  ] as const
                ).map((item) => {
                  const active = view === item.id
                  return (
                    <button
                      key={item.id}
                      type="button"
                      onClick={() => setView(item.id)}
                      className={`relative rounded-[2px] px-3 py-1.5 font-mono text-[0.75rem] transition-colors ${
                        active ? 'text-[#f5f2eb]' : 'text-[#5b574e] hover:text-[#191815]'
                      }`}
                    >
                      {active && (
                        <motion.span
                          layoutId="env-view-pill"
                          transition={{ duration: 0.2, ease: EASE_LAB }}
                          className="absolute inset-0 rounded-[2px] bg-[#191815]"
                        />
                      )}
                      <span className="relative z-10">{item.label}</span>
                    </button>
                  )
                })}
              </div>

              {view === 'catalog' && (
                <div className="flex flex-wrap items-center gap-1 rounded-[3px] border border-[#dad6cc] bg-[#f3f1ec] p-1">
                  {ENGINE_FILTERS.map((item) => {
                    const active = filter === item
                    return (
                      <button
                        key={item}
                        type="button"
                        onClick={() => setFilter(item)}
                        className={`relative rounded-[2px] px-3 py-1.5 font-mono text-[0.75rem] transition-colors ${
                          active ? 'text-[#191815]' : 'text-[#5b574e] hover:text-[#191815]'
                        }`}
                      >
                        {active && (
                          <motion.span
                            layoutId="env-filter-pill"
                            transition={{ duration: 0.2, ease: EASE_LAB }}
                            className="absolute inset-0 rounded-[2px] border border-[#ccc7ba] bg-white"
                          />
                        )}
                        <span className="relative z-10">{item}</span>
                      </button>
                    )
                  })}
                </div>
              )}
            </div>
          </div>

          <AnimatePresence mode="wait">
            {view === 'matrix' ? (
              <motion.div
                key="matrix"
                initial={{ opacity: 0, y: 8 }}
                animate={{ opacity: 1, y: 0 }}
                exit={{ opacity: 0, y: -6 }}
                transition={{ duration: 0.22, ease: EASE_LAB }}
                className="space-y-4"
              >
                <CodeBlock
                  code={MULTI_VERSION_CONFIG_SNIPPET}
                  language="json"
                  label="appsettings.json · multi-version browser matrix"
                />
                <div className="flex items-start gap-2.5 rounded-[4px] border border-[#e2c68a] bg-[#faf3e3] px-4 py-3 text-[0.85rem] text-[#5e400a]">
                  <ShieldAlert className="mt-0.5 h-4 w-4 shrink-0 text-[#8c610d]" />
                  <span>
                    <strong>Pinned tags enforced:</strong> images tagged{' '}
                    <code className="font-mono text-[0.82rem]">:latest</code> are rejected at API
                    startup, and node agents only run tags matching{' '}
                    <code className="font-mono text-[0.82rem]">AllowedImagePrefixes</code>{' '}
                    (<code className="font-mono text-[0.82rem]">selenium/standalone-</code>,{' '}
                    <code className="font-mono text-[0.82rem]">selenium/video:</code>,{' '}
                    <code className="font-mono text-[0.82rem]">mcr.microsoft.com/playwright:</code>).
                    Add <code className="font-mono text-[0.82rem]">MaxConcurrentSessions</code> per
                    entry to cap heavy browser versions.
                  </span>
                </div>
              </motion.div>
            ) : (
              <motion.div
                key="catalog"
                initial={{ opacity: 0, y: 6 }}
                animate={{ opacity: 1, y: 0 }}
                exit={{ opacity: 0, y: -4 }}
                transition={{ duration: 0.2, ease: EASE_LAB }}
              >
                <div className="mb-2 flex justify-end font-mono text-[0.68rem] text-[#7c776d] sm:hidden">
                  Swipe table horizontally →
                </div>
                <div className="overflow-x-auto">
                  <table className="spec-table min-w-[760px]">
                    <thead>
                      <tr>
                        <th>Environment</th>
                        <th>Engine</th>
                        <th>Endpoint</th>
                        <th>Default quota</th>
                        <th>Pinned image / host</th>
                        <th className="text-right">Payload</th>
                      </tr>
                    </thead>
                    <tbody>
                      <AnimatePresence mode="popLayout" initial={false}>
                        {visible.map((env) => (
                          <motion.tr
                            key={env.id}
                            layout
                            initial={{ opacity: 0, y: 6 }}
                            animate={{ opacity: 1, y: 0 }}
                            exit={{ opacity: 0, y: -4 }}
                            transition={{ duration: 0.22, ease: EASE_LAB }}
                          >
                            <td>
                              <div className="font-medium text-[#191815]">{env.displayName}</div>
                              <div className="mt-0.5 font-mono text-[0.75rem] text-[#5b574e]">
                                {env.id} · v{env.version}
                              </div>
                            </td>
                            <td>
                              <span
                                className={`inline-flex items-center rounded-[2px] border px-2 py-0.5 font-mono text-[0.72rem] ${ENGINE_BADGES[env.engine]}`}
                              >
                                {env.engine}
                              </span>
                              <div className="mt-1 text-[0.75rem] text-[#5b574e]">{env.modes}</div>
                            </td>
                            <td className="font-mono text-[0.78rem] text-[#191815]">{env.endpoint}</td>
                            <td className="font-mono text-[0.78rem] text-[#454139]">
                              {env.cpu} CPU · {(env.memoryMb / 1024).toFixed(0)} GB
                            </td>
                            <td className="max-w-[290px] font-mono text-[0.72rem] leading-[1.45] break-all text-[#5b574e]">
                              {env.image}
                            </td>
                            <td className="text-right">
                              <button
                                type="button"
                                onClick={() => copyPayload(env.id)}
                                className="inline-flex h-8 items-center gap-1.5 rounded-[2px] border border-[#cfc9bc] bg-white px-2.5 font-mono text-[0.72rem] text-[#191815] transition-colors hover:border-[#8c610d] hover:bg-[#faf3e3]"
                              >
                                {copiedId === env.id ? (
                                  <>
                                    <Check className="h-3.5 w-3.5 text-[#2b7a4b]" />
                                    JSON
                                  </>
                                ) : (
                                  'Copy JSON'
                                )}
                              </button>
                            </td>
                          </motion.tr>
                        ))}
                      </AnimatePresence>
                    </tbody>
                  </table>
                </div>

                {/* Compact callout beneath table emphasizing multi-version flexibility */}
                <div className="mt-5 flex flex-wrap items-center justify-between gap-3 rounded-[4px] border border-[#d8d3c8] bg-[#f3f1ec] px-4 py-3 text-[0.84rem] text-[#454139]">
                  <span>
                    <strong className="font-medium text-[#191815]">Need multiple versions of the same browser?</strong>{' '}
                    Register entries like <code className="font-mono text-[0.78rem]">chrome-159</code> and a pinned previous release side by side — <code className="font-mono text-[0.78rem]">:latest</code> is rejected at startup.
                  </span>
                  <button
                    type="button"
                    onClick={() => setView('matrix')}
                    className="font-mono text-[0.75rem] font-medium text-[#8c610d] underline decoration-[#c9a35a] underline-offset-3 transition-colors hover:text-[#191815]"
                  >
                    View config example →
                  </button>
                </div>
              </motion.div>
            )}
          </AnimatePresence>
          <p className="mt-4 font-mono text-[0.74rem] text-[#6d685e]">
            Source: src/ControlPlane/CrossLab.Api/appsettings.json &amp; docs/browser-runtime.md
          </p>
        </Reveal>
      </div>
    </section>
  )
}
