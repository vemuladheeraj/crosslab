import { AnimatePresence, motion } from 'framer-motion'
import { Pause, Play, RotateCcw } from 'lucide-react'
import { useEffect, useState } from 'react'
import { FAILURE_STAGES, LIFECYCLE_STAGES, type LifecycleStage } from '../data/crosslab'
import { EASE_LAB, Reveal, SectionEyebrow } from './Motion'

export function LifecycleSection() {
  const [selectedId, setSelectedId] = useState<string>('Running')
  const [playing, setPlaying] = useState<boolean>(false)

  const allStages = [...LIFECYCLE_STAGES, ...FAILURE_STAGES]
  const current: LifecycleStage =
    allStages.find((s) => s.id === selectedId) ?? LIFECYCLE_STAGES[0]

  const normalIndex = LIFECYCLE_STAGES.findIndex((s) => s.id === selectedId)

  useEffect(() => {
    if (!playing) return
    const timer = window.setInterval(() => {
      setSelectedId((prev) => {
        const idx = LIFECYCLE_STAGES.findIndex((s) => s.id === prev)
        if (idx === -1 || idx === LIFECYCLE_STAGES.length - 1) {
          setPlaying(false)
          return LIFECYCLE_STAGES[LIFECYCLE_STAGES.length - 1].id
        }
        return LIFECYCLE_STAGES[idx + 1].id
      })
    }, 1600)
    return () => window.clearInterval(timer)
  }, [playing])

  const handleTogglePlay = () => {
    if (playing) {
      setPlaying(false)
      return
    }
    if (normalIndex === -1 || normalIndex === LIFECYCLE_STAGES.length - 1) {
      setSelectedId(LIFECYCLE_STAGES[0].id)
    }
    setPlaying(true)
  }

  return (
    <section
      id="lifecycle"
      className="border-b border-[#e2dfd7] bg-[#f3f1ec] py-20 text-[#191815] lg:py-24"
    >
      <div className="mx-auto max-w-7xl px-5 sm:px-8">
        <Reveal>
          <SectionEyebrow index="03" label="Deterministic Session Lifecycle" tone="light" />
          <div className="flex flex-col justify-between gap-6 sm:flex-row sm:items-end">
            <div>
              <h2 className="max-w-lg text-[2rem] leading-[1.12] font-semibold tracking-[-0.025em] sm:text-[2.4rem]">
                Every container and emulator ends cleanly.
              </h2>
              <p className="mt-4 max-w-[58ch] text-[0.98rem] leading-[1.65] text-[#5b574e]">
                Sessions move through an explicit state machine persisted in PostgreSQL. Step
                through the happy path or trigger a failure branch to see what happens to evidence
                and cleanup.
              </p>
            </div>

            <div className="flex items-center gap-2">
              <button
                type="button"
                onClick={handleTogglePlay}
                className="inline-flex h-10 items-center gap-2 rounded-[3px] bg-[#191815] px-4 text-[0.84rem] font-medium text-[#f5f2eb] transition-colors hover:bg-[#2c2a24]"
              >
                {playing ? <Pause className="h-3.5 w-3.5" /> : <Play className="h-3.5 w-3.5" />}
                {playing ? 'Pause' : 'Step through'}
              </button>
              <button
                type="button"
                onClick={() => {
                  setPlaying(false)
                  setSelectedId(LIFECYCLE_STAGES[0].id)
                }}
                aria-label="Reset lifecycle"
                className="inline-flex h-10 w-10 items-center justify-center rounded-[3px] border border-[#c5bfb2] bg-white text-[#191815] transition-colors hover:bg-[#faf9f6]"
              >
                <RotateCcw className="h-4 w-4" />
              </button>
            </div>
          </div>
        </Reveal>

        <Reveal delay={0.1} className="mt-10 rounded-[6px] border border-[#d6d1c6] bg-white p-5 sm:p-8">
          {/* Primary state track */}
          <div className="mb-2 flex justify-end font-mono text-[0.68rem] text-[#7c776d] sm:hidden">
            Swipe states horizontally →
          </div>
          <div className="overflow-x-auto pb-2">
            <div className="flex min-w-[780px] items-center gap-1.5">
              {LIFECYCLE_STAGES.map((stage, idx) => {
                const active = stage.id === selectedId
                const reached = normalIndex !== -1 && idx <= normalIndex
                return (
                  <div key={stage.id} className="flex flex-1 items-center gap-1.5">
                    <button
                      type="button"
                      title={stage.label}
                      onClick={() => {
                        setPlaying(false)
                        setSelectedId(stage.id)
                      }}
                      className={`relative flex w-full flex-col items-start rounded-[3px] border px-2.5 py-2.5 text-left transition-colors ${
                        active
                          ? 'border-[#191815] bg-[#191815] text-[#f5f2eb]'
                          : reached
                            ? 'border-[#d6b364] bg-[#faf3e3] text-[#191815]'
                            : 'border-[#e2dfd7] bg-[#faf9f6] text-[#5b574e] hover:border-[#b7b1a4] hover:text-[#191815]'
                      }`}
                    >
                      <span
                        className={`font-mono text-[0.62rem] tabular-nums ${
                          active ? 'text-[#e3ad3f]' : 'text-[#878278]'
                        }`}
                      >
                        0{idx + 1}
                      </span>
                      <span className="mt-0.5 truncate font-mono text-[0.71rem] font-medium">
                        {stage.label === 'CollectingEvidence' ? 'Collecting…' : stage.label}
                      </span>
                    </button>
                    {idx < LIFECYCLE_STAGES.length - 1 && (
                      <span className="h-px w-2 shrink-0 bg-[#cfc9bc]" aria-hidden="true" />
                    )}
                  </div>
                )
              })}
            </div>
          </div>

          {/* Failure branches */}
          <div className="mt-5 flex flex-wrap items-center gap-2 border-t border-[#ece9e2] pt-5">
            <span className="mr-1 font-mono text-[0.7rem] tracking-[0.06em] uppercase text-[#7c776d]">
              Terminal branches:
            </span>
            {FAILURE_STAGES.map((stage) => {
              const active = stage.id === selectedId
              return (
                <button
                  key={stage.id}
                  type="button"
                  onClick={() => {
                    setPlaying(false)
                    setSelectedId(stage.id)
                  }}
                  className={`rounded-[3px] border px-2.5 py-1 font-mono text-[0.72rem] transition-colors ${
                    active
                      ? 'border-[#b3302a] bg-[#b3302a] text-white'
                      : 'border-[#e0c4c2] bg-[#fcf6f5] text-[#8f2622] hover:border-[#b3302a]'
                  }`}
                >
                  {stage.label}
                </button>
              )
            })}
          </div>

          {/* Detail Readout */}
          <div className="mt-6 border-t border-[#ece9e2] pt-6">
            <AnimatePresence mode="wait">
              <motion.div
                key={current.id}
                initial={{ opacity: 0, y: 8 }}
                animate={{ opacity: 1, y: 0 }}
                exit={{ opacity: 0, y: -6 }}
                transition={{ duration: 0.2, ease: EASE_LAB }}
                className="grid gap-6 lg:grid-cols-[1.4fr_1fr]"
              >
                <div>
                  <div className="flex flex-wrap items-center gap-2.5 font-mono text-[0.74rem]">
                    <span
                      className={`inline-flex items-center gap-1.5 rounded-[2px] px-2 py-0.5 font-medium ${
                        current.kind === 'failure'
                          ? 'bg-[#fbeceb] text-[#b3302a]'
                          : current.id === 'Completed'
                            ? 'bg-[#e7f3ec] text-[#2b7a4b]'
                            : 'bg-[#faf3e3] text-[#8c610d]'
                      }`}
                    >
                      state: {current.label}
                    </span>
                    <span className="text-[#6d685e]">owner: {current.actor}</span>
                  </div>
                  <h3 className="mt-3 text-[1.25rem] font-semibold tracking-[-0.015em] text-[#191815]">
                    {current.title}
                  </h3>
                  <p className="mt-2 max-w-[60ch] text-[0.95rem] leading-[1.65] text-[#5b574e]">
                    {current.description}
                  </p>
                </div>

                <div className="grid grid-cols-2 gap-4 rounded-[4px] border border-[#e2dfd7] bg-[#faf9f6] p-4 font-mono text-[0.76rem]">
                  <div>
                    <div className="text-[0.68rem] uppercase text-[#7c776d]">cleanupState</div>
                    <div
                      className={`mt-1 font-medium ${
                        current.cleanup === 'Done' ? 'text-[#2b7a4b]' : 'text-[#94590a]'
                      }`}
                    >
                      {current.cleanup}
                    </div>
                  </div>
                  <div>
                    <div className="text-[0.68rem] uppercase text-[#7c776d]">branch</div>
                    <div className="mt-1 font-medium text-[#191815]">
                      {current.kind === 'failure' ? 'Error / stop' : 'Happy path'}
                    </div>
                  </div>
                  <div className="col-span-2 border-t border-[#e2dfd7] pt-3">
                    <div className="text-[0.68rem] uppercase text-[#7c776d]">captured evidence</div>
                    <div className="mt-1 text-[#454139]">
                      {current.artifact ?? 'None finalized at this stage'}
                    </div>
                  </div>
                </div>
              </motion.div>
            </AnimatePresence>
          </div>
        </Reveal>
      </div>
    </section>
  )
}
