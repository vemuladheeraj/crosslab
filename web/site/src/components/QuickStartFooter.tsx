import { motion } from 'framer-motion'
import { ArrowUpRight } from 'lucide-react'
import { useState } from 'react'
import { DOC_LINKS, QUICK_START_COMMANDS, REPO_URL } from '../data/crosslab'
import { CodeBlock } from './CodeBlock'
import { EASE_LAB, Reveal, SectionEyebrow } from './Motion'

const TABS = ['compose', 'dev', 'e2e'] as const

const FOOTER_GROUPS = [
  {
    heading: 'Documentation',
    links: [
      { label: 'Getting started', href: DOC_LINKS.gettingStarted },
      { label: 'Architecture', href: DOC_LINKS.architecture },
      { label: 'REST & WS API', href: DOC_LINKS.api },
      { label: 'Project status', href: DOC_LINKS.status },
    ],
  },
  {
    heading: 'Runtimes',
    links: [
      { label: 'Selenium (C#)', href: DOC_LINKS.seleniumCsharp },
      { label: 'Playwright (TS)', href: DOC_LINKS.playwright },
      { label: 'Android & Appium', href: DOC_LINKS.android },
      { label: 'Roadmap', href: DOC_LINKS.roadmap },
    ],
  },
  {
    heading: 'Repository',
    links: [
      { label: 'GitHub source', href: REPO_URL },
      { label: 'Security policy', href: DOC_LINKS.security },
      { label: 'Contributing', href: DOC_LINKS.contributing },
      { label: 'Apache 2.0 License', href: DOC_LINKS.license },
    ],
  },
]

export function QuickStartFooter() {
  const [tab, setTab] = useState<(typeof TABS)[number]>('compose')
  const current = QUICK_START_COMMANDS[tab]

  return (
    <div id="quickstart" className="blueprint-dark bg-[#0d0c0a] text-[#f0ece4]">
      <section className="mx-auto max-w-7xl px-5 py-20 sm:px-8 lg:py-24">
        <Reveal>
          <SectionEyebrow index="07" label="Quick Start" tone="dark" />
          <div className="grid gap-10 lg:grid-cols-[minmax(0,0.9fr)_minmax(0,1.1fr)] lg:items-start lg:gap-14">
            <div className="min-w-0">
              <h2 className="text-[2rem] leading-[1.1] font-semibold tracking-[-0.025em] text-[#f5f2eb] sm:text-[2.6rem]">
                Run your own lab in under five minutes.
              </h2>
              <p className="mt-4 max-w-[46ch] text-[0.98rem] leading-[1.65] text-[#a9a295]">
                No SaaS signup, no seat licenses, and no outbound telemetry. Clone the repository,
                configure your secrets in <code className="font-mono text-[#e3ad3f]">.env</code>,
                and launch the stack locally.
              </p>

              <div className="mt-8 space-y-4 border-t border-[#26221c] pt-6 text-[0.875rem] text-[#c9c3b6]">
                <div className="flex gap-3">
                  <span className="font-mono text-[#e3ad3f]">01</span>
                  <span>Edit <code className="font-mono text-[#f0ece4]">.env</code> with non-default secrets (and check <a className="underline decoration-[#5b5346] underline-offset-3 hover:text-white" href={DOC_LINKS.security} target="_blank" rel="noreferrer">SECURITY.md</a> for Docker socket notes).</span>
                </div>
                <div className="flex gap-3">
                  <span className="font-mono text-[#e3ad3f]">02</span>
                  <span>Open <code className="font-mono text-[#f0ece4]">http://localhost:8080</code> and launch pinned Chrome, Firefox, Edge, Chromium, or WebKit sessions.</span>
                </div>
                <div className="flex gap-3">
                  <span className="font-mono text-[#e3ad3f]">03</span>
                  <span>Review screenshots, logs, video recordings, and cleanup state from one console.</span>
                </div>
              </div>
            </div>

            <div className="min-w-0">
              <div className="mb-3 flex flex-wrap gap-1 rounded-[3px] border border-[#2d2923] bg-[#14120f] p-1">
                {TABS.map((id) => {
                  const active = tab === id
                  return (
                    <button
                      key={id}
                      type="button"
                      onClick={() => setTab(id)}
                      className={`relative rounded-[2px] px-3 py-1.5 font-mono text-[0.75rem] transition-colors ${
                        active ? 'text-[#0d0c0a]' : 'text-[#a9a295] hover:text-[#f0ece4]'
                      }`}
                    >
                      {active && (
                        <motion.span
                          layoutId="qs-tab"
                          transition={{ duration: 0.2, ease: EASE_LAB }}
                          className="absolute inset-0 rounded-[2px] bg-[#e3ad3f]"
                        />
                      )}
                      <span className="relative z-10">{QUICK_START_COMMANDS[id].label}</span>
                    </button>
                  )
                })}
              </div>

              <CodeBlock
                code={current.lines.join('\n')}
                language="powershell"
                label={`${current.label} · PowerShell / Bash`}
              />
              <p className="mt-3 text-[0.82rem] text-[#8f887b]">{current.note}</p>
            </div>
          </div>
        </Reveal>
      </section>

      <footer className="border-t border-[#23201b] bg-[#090807]">
        <div className="mx-auto max-w-7xl px-5 py-14 sm:px-8">
          <div className="grid gap-10 md:grid-cols-[1.35fr_repeat(3,1fr)]">
            <div>
              <a href="#top" className="inline-flex items-center gap-2.5 text-[#f5f2eb]">
                <img src="./assets/crosslab-mark.png" alt="CrossLab" className="h-9 w-9 rounded-[4px]" />
                <span className="text-[1rem] font-semibold tracking-[-0.01em]">CrossLab</span>
              </a>
              <p className="mt-4 max-w-[32ch] text-[0.85rem] leading-[1.6] text-[#8f887b]">
                Open-source, self-hosted browser and Android device testing built on .NET 10,
                PostgreSQL, React, and Docker.
              </p>
              <a
                href={REPO_URL}
                target="_blank"
                rel="noreferrer"
                className="mt-5 inline-flex items-center gap-1.5 font-mono text-[0.75rem] text-[#e3ad3f] transition-colors hover:text-[#f0bf58]"
              >
                github.com/vemuladheeraj/crosslab
                <ArrowUpRight className="h-3.5 w-3.5" />
              </a>
            </div>

            {FOOTER_GROUPS.map((group) => (
              <div key={group.heading}>
                <h3 className="font-mono text-[0.72rem] tracking-[0.08em] uppercase text-[#a9a295]">
                  {group.heading}
                </h3>
                <ul className="mt-4 space-y-2.5 text-[0.85rem]">
                  {group.links.map((link) => (
                    <li key={link.label}>
                      <a
                        href={link.href}
                        target="_blank"
                        rel="noreferrer"
                        className="text-[#8f887b] transition-colors hover:text-[#f0ece4]"
                      >
                        {link.label}
                      </a>
                    </li>
                  ))}
                </ul>
              </div>
            ))}
          </div>

          <div className="mt-12 flex flex-wrap items-center justify-between gap-4 border-t border-[#1e1b16] pt-6 font-mono text-[0.72rem] text-[#787166]">
            <span>Licensed under the Apache License 2.0</span>
            <span>CrossLab Control Plane · Node Agent · Dashboard</span>
          </div>
        </div>
      </footer>
    </div>
  )
}
