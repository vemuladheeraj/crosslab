import { motion } from 'framer-motion'
import { AlertCircle } from 'lucide-react'
import { useState } from 'react'
import { LIMITATIONS, PROJECT_MODULES, ROADMAP_PHASES, type ProjectNode } from '../data/crosslab'
import { EASE_LAB, Reveal, SectionEyebrow } from './Motion'

const STATUS_BADGE: Record<'done' | 'implemented' | 'planned' | 'idea', string> = {
  done: 'bg-[#e7f3ec] text-[#2b7a4b] border-[#b7dcc6]',
  implemented: 'bg-[#eef4f8] text-[#1f4d73] border-[#bfd4e6]',
  planned: 'bg-[#faf3e3] text-[#8c610d] border-[#e2c68a]',
  idea: 'bg-[#efece6] text-[#5b574e] border-[#d3cec3]',
}

export function RoadmapSection() {
  const [hoveredId, setHoveredId] = useState<string | null>('application')

  const activeModule = PROJECT_MODULES.find((m) => m.id === hoveredId) ?? PROJECT_MODULES[2]

  const isHighlighted = (mod: ProjectNode) => {
    if (!hoveredId) return true
    if (mod.id === hoveredId) return true
    return activeModule.deps.includes(mod.id)
  }

  return (
    <section
      id="roadmap"
      className="border-b border-[#e2dfd7] bg-[#f3f1ec] py-20 text-[#191815] lg:py-24"
    >
      <div className="mx-auto max-w-7xl px-5 sm:px-8">
        <Reveal>
          <SectionEyebrow index="06" label="Engineering & Roadmap" tone="light" />
          <div className="grid gap-12 lg:grid-cols-[minmax(0,1fr)_minmax(0,1fr)] lg:gap-16">
            {/* Modular Monolith Dependency Explorer */}
            <div className="min-w-0">
              <h2 className="text-[1.85rem] leading-[1.15] font-semibold tracking-[-0.025em] sm:text-[2.15rem]">
                Strict modular monolith boundaries.
              </h2>
              <p className="mt-3 text-[0.95rem] leading-[1.6] text-[#5b574e]">
                Enforced across .NET 10 projects in CrossLab.slnx. Hover or select a project to
                highlight what it is allowed to reference.
              </p>

              <div className="mt-7 grid gap-2 sm:grid-cols-2">
                {PROJECT_MODULES.map((mod) => {
                  const isActive = hoveredId === mod.id
                  const isDep = activeModule.deps.includes(mod.id)
                  const lit = isHighlighted(mod)

                  return (
                    <button
                      key={mod.id}
                      type="button"
                      onMouseEnter={() => setHoveredId(mod.id)}
                      onFocus={() => setHoveredId(mod.id)}
                      onClick={() => setHoveredId(mod.id)}
                      className={`rounded-[4px] border p-3.5 text-left transition-all duration-150 ${
                        isActive
                          ? 'border-[#191815] bg-[#191815] text-[#f5f2eb]'
                          : isDep
                            ? 'border-[#d6b364] bg-[#faf3e3] text-[#191815]'
                            : lit
                              ? 'border-[#d8d3c8] bg-white text-[#191815]'
                              : 'border-[#e4e0d8] bg-white/55 text-[#8a8478]'
                      }`}
                    >
                      <div className="flex items-center justify-between gap-2">
                        <span className="font-mono text-[0.76rem] font-medium">{mod.name}</span>
                        <span
                          className={`font-mono text-[0.65rem] uppercase ${
                            isActive
                              ? 'text-[#e3ad3f]'
                              : isDep
                                ? 'text-[#8c610d]'
                                : 'text-[#9b9589]'
                          }`}
                        >
                          {isActive ? 'selected' : isDep ? 'dep' : mod.layer}
                        </span>
                      </div>
                      <p
                        className={`mt-1.5 text-[0.78rem] leading-[1.45] ${
                          isActive ? 'text-[#c9c3b6]' : 'text-[#5b574e]'
                        }`}
                      >
                        {mod.role}
                      </p>
                    </button>
                  )
                })}
              </div>

              <p className="mt-4 font-mono text-[0.72rem] text-[#6d685e]">
                Selected: {activeModule.name} →{' '}
                {activeModule.deps.length > 0
                  ? activeModule.deps
                      .map((id) => PROJECT_MODULES.find((m) => m.id === id)?.name)
                      .join(', ')
                  : '∅ (no project dependencies)'}
              </p>
            </div>

            {/* Roadmap timeline */}
            <div className="min-w-0">
              <h3 className="text-[1.45rem] font-semibold tracking-[-0.02em]">Delivery roadmap</h3>
              <p className="mt-2 text-[0.92rem] text-[#5b574e]">
                Actual phase progress from docs/roadmap.md — Phase 4 live-validated on Windows WHPX
                and WSL2 Ubuntu 24.04 KVM.
              </p>

              <ol className="mt-7 divide-y divide-[#dedad0] border-y border-[#dedad0]">
                {ROADMAP_PHASES.map((p, idx) => (
                  <motion.li
                    key={p.phase}
                    initial={{ opacity: 0, y: 10 }}
                    whileInView={{ opacity: 1, y: 0 }}
                    viewport={{ once: true, amount: 0.2 }}
                    transition={{ duration: 0.36, delay: idx * 0.04, ease: EASE_LAB }}
                    className="grid gap-2 py-4 sm:grid-cols-[5.5rem_1fr] sm:gap-4"
                  >
                    <div className="font-mono text-[0.75rem] font-medium text-[#6d685e]">
                      {p.phase}
                    </div>
                    <div>
                      <div className="flex flex-wrap items-center gap-2.5">
                        <span className="text-[0.95rem] font-semibold text-[#191815]">
                          {p.title}
                        </span>
                        <span
                          className={`inline-flex items-center rounded-[2px] border px-2 py-0.5 font-mono text-[0.68rem] ${STATUS_BADGE[p.status]}`}
                        >
                          {p.badge}
                        </span>
                      </div>
                      <p className="mt-1 text-[0.86rem] leading-[1.55] text-[#5b574e]">{p.scope}</p>
                    </div>
                  </motion.li>
                ))}
              </ol>
            </div>
          </div>
        </Reveal>

        {/* Honest limitations — builds real engineering credibility */}
        <Reveal delay={0.12} className="mt-16 rounded-[6px] border border-[#d6d1c6] bg-white p-6 sm:p-8">
          <div className="mb-6 flex items-start gap-3">
            <AlertCircle className="mt-0.5 h-5 w-5 shrink-0 text-[#94590a]" />
            <div>
              <h3 className="text-[1.1rem] font-semibold text-[#191815]">
                Candid scope &amp; current limitations
              </h3>
              <p className="mt-1 text-[0.88rem] text-[#5b574e]">
                Straight from docs/status.md so you know exactly what fits today before adopting
                CrossLab in CI.
              </p>
            </div>
          </div>
          <div className="grid gap-x-8 gap-y-5 sm:grid-cols-2 lg:grid-cols-3">
            {LIMITATIONS.map((lim) => (
              <div key={lim.title} className="border-t border-[#ece9e2] pt-3.5">
                <h4 className="text-[0.88rem] font-semibold text-[#191815]">{lim.title}</h4>
                <p className="mt-1 text-[0.83rem] leading-[1.55] text-[#5b574e]">{lim.detail}</p>
              </div>
            ))}
          </div>
        </Reveal>
      </div>
    </section>
  )
}
