import { motion } from 'framer-motion'
import { ArrowRight, ArrowUpRight, Check, Copy } from 'lucide-react'
import { useState } from 'react'
import { QUICK_START_COMMANDS, REPO_URL } from '../data/crosslab'
import { EASE_LAB } from './Motion'

const HERO_TABS = ['compose', 'dev', 'e2e'] as const

const TELEMETRY_ROWS = [
  { label: 'SELENIUM GRID', value: 'Chrome · Firefox · Edge (pinned tags)', dot: '#67b98a' },
  { label: 'PLAYWRIGHT', value: 'Chromium · Firefox · WebKit · v1.66', dot: '#82b3da' },
  { label: 'ANDROID APPIUM', value: 'WHPX / KVM · UiAutomator2 10.8.5', dot: '#e3ad3f' },
]

export function Hero() {
  const [tab, setTab] = useState<(typeof HERO_TABS)[number]>('compose')
  const [copied, setCopied] = useState(false)

  const active = QUICK_START_COMMANDS[tab]
  const copyText = active.lines.join('\n')

  const handleCopy = async () => {
    try {
      await navigator.clipboard.writeText(copyText)
      setCopied(true)
      window.setTimeout(() => setCopied(false), 1800)
    } catch {
      setCopied(false)
    }
  }

  return (
    <section
      id="top"
      className="blueprint-dark relative overflow-hidden border-b border-[#2d2923] bg-[#0d0c0a] text-[#f0ece4]"
    >
      {/* Restrained edge vignette so the blueprint grid fades softly */}
      <div
        className="pointer-events-none absolute inset-0 bg-[radial-gradient(circle_at_72%_42%,rgba(227,173,63,0.09),transparent_52%)]"
        aria-hidden="true"
      />

      <div className="relative mx-auto max-w-7xl px-5 pt-16 pb-20 sm:px-8 lg:pt-22 lg:pb-24">
        <div className="grid items-center gap-12 lg:grid-cols-[minmax(0,1.12fr)_minmax(0,0.88fr)] lg:gap-16">
          <div className="min-w-0">
            <motion.div
              initial={{ opacity: 0, y: 10 }}
              animate={{ opacity: 1, y: 0 }}
              transition={{ duration: 0.42, ease: EASE_LAB }}
              className="mb-6 inline-flex flex-wrap items-center gap-x-2.5 gap-y-1 rounded-[2px] border border-[#2d2923] bg-[#14120f] px-3 py-1.5 font-mono text-[0.72rem] text-[#c7c0b3] sm:text-[0.75rem]"
            >
              <span className="live-dot h-2 w-2 shrink-0 rounded-full bg-[#67b98a]" aria-hidden="true" />
              <span>Apache 2.0</span>
              <span className="text-[#464037]">/</span>
              <span>.NET 10 + React</span>
              <span className="text-[#464037]">/</span>
              <span className="text-[#e3ad3f]">Phase 4 validated</span>
            </motion.div>

            <motion.h1
              initial={{ opacity: 0, y: 14 }}
              animate={{ opacity: 1, y: 0 }}
              transition={{ duration: 0.5, delay: 0.06, ease: EASE_LAB }}
              className="max-w-xl text-[2.15rem] leading-[1.08] font-semibold tracking-[-0.03em] text-[#f5f2eb] sm:text-[3.25rem] lg:text-[3.75rem]"
            >
              Self-hosted browser and device testing.
            </motion.h1>

            <motion.p
              initial={{ opacity: 0, y: 14 }}
              animate={{ opacity: 1, y: 0 }}
              transition={{ duration: 0.5, delay: 0.14, ease: EASE_LAB }}
              className="mt-6 max-w-[56ch] text-[1.0625rem] leading-[1.6] text-[#b4ad9f]"
            >
              Run isolated, pinned versions of Chrome, Firefox, Edge, Chromium, WebKit, and native
              Android Appium side by side on infrastructure you own. One control plane, one
              dashboard, and one API — no <code className="font-mono text-[0.95em] text-[#e3ad3f]">:latest</code> drift.
            </motion.p>

            <motion.div
              initial={{ opacity: 0, y: 12 }}
              animate={{ opacity: 1, y: 0 }}
              transition={{ duration: 0.48, delay: 0.22, ease: EASE_LAB }}
              className="mt-8 flex flex-wrap items-center gap-3"
            >
              <a
                href="#quickstart"
                className="inline-flex h-11 items-center gap-2 rounded-[3px] bg-[#e3ad3f] px-5 text-[0.9rem] font-semibold text-[#0d0c0a] transition-colors hover:bg-[#f0bf58]"
              >
                Start with Docker
                <ArrowRight className="h-4 w-4" />
              </a>
              <a
                href={REPO_URL}
                target="_blank"
                rel="noreferrer"
                className="inline-flex h-11 items-center gap-2 rounded-[3px] border border-[#3d372f] bg-[#14120f] px-5 text-[0.9rem] font-medium text-[#f0ece4] transition-colors hover:border-[#665d50] hover:bg-[#1a1814]"
              >
                Browse source
                <ArrowUpRight className="h-4 w-4 text-[#a9a295]" />
              </a>
            </motion.div>

            {/* Copyable terminal block directly in hero */}
            <motion.div
              initial={{ opacity: 0, y: 14 }}
              animate={{ opacity: 1, y: 0 }}
              transition={{ duration: 0.5, delay: 0.3, ease: EASE_LAB }}
              className="mt-10 overflow-hidden rounded-[4px] border border-[#2d2923] bg-[#090807]"
            >
              <div className="flex items-center justify-between gap-2 border-b border-[#23201b] bg-[#12100d] px-3 py-2">
                <div className="flex min-w-0 items-center gap-1 overflow-x-auto">
                  {HERO_TABS.map((id) => {
                    const isActive = tab === id
                    return (
                      <button
                        key={id}
                        type="button"
                        onClick={() => setTab(id)}
                        className={`relative shrink-0 rounded-[2px] px-2.5 py-1 font-mono text-[0.72rem] whitespace-nowrap transition-colors sm:text-[0.75rem] ${
                          isActive ? 'text-[#f0ece4]' : 'text-[#8c8578] hover:text-[#cbc4b8]'
                        }`}
                      >
                        {QUICK_START_COMMANDS[id].label}
                        {isActive && (
                          <motion.span
                            layoutId="hero-cmd-tab"
                            transition={{ duration: 0.22, ease: EASE_LAB }}
                            className="absolute inset-x-1 -bottom-2 h-[2px] bg-[#e3ad3f]"
                          />
                        )}
                      </button>
                    )
                  })}
                </div>
                <button
                  type="button"
                  onClick={handleCopy}
                  className="inline-flex shrink-0 items-center gap-1.5 rounded-[2px] border border-[#2d2923] px-2 py-1 font-mono text-[0.7rem] text-[#b8b1a4] transition-colors hover:border-[#4b4439] hover:text-[#f0ece4]"
                >
                  {copied ? (
                    <>
                      <Check className="h-3.5 w-3.5 text-[#67b98a]" />
                      Copied
                    </>
                  ) : (
                    <>
                      <Copy className="h-3.5 w-3.5" />
                      Copy
                    </>
                  )}
                </button>
              </div>
              <pre className="code-scroll overflow-x-auto px-4 py-3.5 font-mono text-[0.8125rem] leading-[1.68] text-[#e7e2d8]">
                {active.lines.map((line, i) => (
                  <div key={line + i} className="flex gap-3">
                    <span className="select-none text-[#5c5549]">$</span>
                    <span>{line}</span>
                  </div>
                ))}
              </pre>
            </motion.div>
          </div>

          {/* Right stage: seamless original CrossLab logo emblem + live runtime specs */}
          <motion.div
            initial={{ opacity: 0, scale: 0.97 }}
            animate={{ opacity: 1, scale: 1 }}
            transition={{ duration: 0.65, delay: 0.12, ease: EASE_LAB }}
            className="relative min-w-0"
          >
            <div className="relative overflow-hidden rounded-[6px] border border-[#26221c] bg-[#000000]">
              {/* Subtle corner registration marks */}
              <span className="pointer-events-none absolute top-3 left-3 font-mono text-[0.65rem] tracking-[0.12em] text-[#5c5549]">
                SYS // CROSSLAB
              </span>
              <span className="pointer-events-none absolute top-3 right-3 font-mono text-[0.65rem] tracking-[0.12em] text-[#5c5549]">
                V1.0 SPEC
              </span>

              <div className="logo-glint relative mx-auto overflow-hidden px-4 pt-9 pb-5 sm:px-8">
                <motion.img
                  src="./assets/crosslab-logo-full.png"
                  alt="CrossLab — self-hosted device and browser testing"
                  className="logo-feathered mx-auto block w-full max-w-[440px] object-contain"
                  animate={{ y: [0, -5, 0] }}
                  transition={{ duration: 6.5, repeat: Infinity, ease: 'easeInOut' }}
                />
              </div>

              <div className="divide-y divide-[#1e1b16] border-t border-[#1e1b16] bg-[#0b0a08]">
                {TELEMETRY_ROWS.map((row) => (
                  <div
                    key={row.label}
                    className="flex flex-wrap items-center justify-between gap-2 px-4 py-2.5 font-mono text-[0.72rem]"
                  >
                    <span className="inline-flex items-center gap-2 text-[#a9a295]">
                      <span
                        className="h-1.5 w-1.5 rounded-full"
                        style={{ backgroundColor: row.dot }}
                        aria-hidden="true"
                      />
                      {row.label}
                    </span>
                    <span className="text-[#e7e2d8]">{row.value}</span>
                  </div>
                ))}
              </div>
            </div>
          </motion.div>
        </div>

        {/* Grounded architectural fact strip — factual specs from repo, not vanity metrics */}
        <motion.div
          initial={{ opacity: 0, y: 12 }}
          animate={{ opacity: 1, y: 0 }}
          transition={{ duration: 0.48, delay: 0.36, ease: EASE_LAB }}
          className="mt-16 grid grid-cols-2 gap-x-8 gap-y-6 border-t border-[#26221c] pt-8 lg:grid-cols-4"
        >
          {[
            { value: '6 + AVD', label: 'Default targets', detail: 'Chrome, Firefox, Edge, Chromium, WebKit & Android' },
            { value: 'Pinned', label: 'Multi-version matrix', detail: 'Run multiple versions side by side; :latest rejected' },
            { value: '2-hop', label: 'YARP session gateway', detail: 'Zero exposed Selenium, VNC, or ADB ports' },
            { value: '8-step', label: 'Ordered teardown', detail: 'Evidence captured before cleanup finishes' },
          ].map((fact) => (
            <div key={fact.label}>
              <div className="font-mono text-[1.25rem] font-medium tracking-[-0.02em] text-[#e3ad3f] tabular-nums">
                {fact.value}
              </div>
              <div className="mt-1 text-[0.875rem] font-medium text-[#f0ece4]">{fact.label}</div>
              <div className="mt-0.5 text-[0.8rem] leading-[1.45] text-[#8f887b]">{fact.detail}</div>
            </div>
          ))}
        </motion.div>
      </div>
    </section>
  )
}
