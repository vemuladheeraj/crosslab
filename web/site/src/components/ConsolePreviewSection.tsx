import { AnimatePresence, motion } from 'framer-motion'
import { Camera, FileText, Video, Square } from 'lucide-react'
import { useState } from 'react'
import { EASE_LAB, Reveal, SectionEyebrow } from './Motion'

type ConsoleTab = 'overview' | 'android' | 'archive'

type Outcome = 'passed' | 'failed' | 'open' | 'cancelled'

const SAMPLE_OUTCOMES: { id: string; name: string; state: string; outcome: Outcome; duration: string }[] = [
  { id: 's01', name: 'chrome v159 · checkout smoke', state: 'Completed', outcome: 'passed', duration: '42s' },
  { id: 's02', name: 'firefox v161 · login redirect', state: 'Completed', outcome: 'passed', duration: '38s' },
  { id: 's03', name: 'edge v159 · billing layout', state: 'Completed', outcome: 'passed', duration: '51s' },
  { id: 's04', name: 'playwright-chromium v1.66 · trace', state: 'Completed', outcome: 'passed', duration: '19s' },
  { id: 's05', name: 'android · com.crosslab.demo', state: 'Completed', outcome: 'passed', duration: '1m 14s' },
  { id: 's06', name: 'chrome (prev pinned) · egress check', state: 'Completed', outcome: 'passed', duration: '28s' },
  { id: 's07', name: 'firefox v161 · form validation', state: 'TimedOut', outcome: 'failed', duration: '2m 00s' },
  { id: 's08', name: 'chrome v159 · manual QA', state: 'Completed', outcome: 'passed', duration: '6m 08s' },
  { id: 's09', name: 'playwright-webkit v1.66 · search', state: 'Completed', outcome: 'passed', duration: '24s' },
  { id: 's10', name: 'edge v159 · export csv', state: 'Completed', outcome: 'passed', duration: '33s' },
  { id: 's11', name: 'chrome (prev pinned) · cart coupon', state: 'Cancelled', outcome: 'cancelled', duration: '9s' },
  { id: 's12', name: 'android · apk install', state: 'Completed', outcome: 'passed', duration: '54s' },
  { id: 's13', name: 'chrome v159 · dashboard auth', state: 'Completed', outcome: 'passed', duration: '31s' },
  { id: 's14', name: 'playwright-firefox v1.66 · webhook', state: 'Completed', outcome: 'passed', duration: '46s' },
  { id: 's15', name: 'playwright-chromium v1.66 · nav', state: 'Completed', outcome: 'passed', duration: '18s' },
  { id: 's16', name: 'chrome (prev pinned) · pdf viewer', state: 'ExecutionFailed', outcome: 'failed', duration: '1m 12s' },
  { id: 's17', name: 'android · screenrecord', state: 'Completed', outcome: 'passed', duration: '1m 02s' },
  { id: 's18', name: 'edge v159 · header contrast', state: 'Completed', outcome: 'passed', duration: '29s' },
  { id: 's19', name: 'chrome v159 · table pagination', state: 'Completed', outcome: 'passed', duration: '36s' },
  { id: 's20', name: 'playwright-webkit v1.66 · api', state: 'Running', outcome: 'open', duration: '12s' },
  { id: 's21', name: 'android · uiAutomator2', state: 'Running', outcome: 'open', duration: '27s' },
  { id: 's22', name: 'chrome v159 · dark mode check', state: 'Completed', outcome: 'passed', duration: '34s' },
  { id: 's23', name: 'firefox v161 · cookie banner', state: 'Completed', outcome: 'passed', duration: '41s' },
  { id: 's24', name: 'chrome (prev pinned) · smoke', state: 'Completed', outcome: 'passed', duration: '26s' },
  { id: 's25', name: 'playwright-firefox v1.66 · trace', state: 'Completed', outcome: 'passed', duration: '22s' },
  { id: 's26', name: 'edge v159 · responsive drawer', state: 'Completed', outcome: 'passed', duration: '39s' },
  { id: 's27', name: 'chrome v159 · billing refund', state: 'Completed', outcome: 'passed', duration: '48s' },
  { id: 's28', name: 'android · logcat redact', state: 'Completed', outcome: 'passed', duration: '57s' },
]

const OUTCOME_STYLE: Record<Outcome, { height: string; bg: string; label: string }> = {
  passed: { height: '38%', bg: '#87837a', label: 'completed' },
  failed: { height: '100%', bg: '#b3302a', label: 'failed' },
  cancelled: { height: '20%', bg: '#beb9ad', label: 'cancelled' },
  open: { height: '68%', bg: '#2a6392', label: 'in progress' },
}

const INITIAL_ARTIFACTS = [
  { name: 'android-initial.png', kind: 'Screenshot', size: '184 KB', sha: '9e4a1f…8c02' },
  { name: 'logcat.txt', kind: 'Logcat', size: '42 KB', sha: '3b12c7…e419' },
]

const SCREENSHOTS = [
  { src: './assets/dashboard-overview.png', caption: 'The overview with sessions, nodes and capacity' },
  { src: './assets/dashboard-session.png', caption: 'A Chrome session in the live view' },
  { src: './assets/dashboard-run.png', caption: 'A test run with imported results' },
]

export function ConsolePreviewSection() {
  const [tab, setTab] = useState<ConsoleTab>('overview')
  const [hovered, setHovered] = useState<(typeof SAMPLE_OUTCOMES)[number] | null>(null)
  const [nodeDraining, setNodeDraining] = useState(false)
  const [recording, setRecording] = useState(false)
  const [artifacts, setArtifacts] = useState(INITIAL_ARTIFACTS)

  const addArtifact = (kind: string, name: string, size: string) => {
    const hash = Math.floor(Math.random() * 0xffffff)
      .toString(16)
      .padStart(6, '0')
    setArtifacts((prev) => [{ name, kind, size, sha: `${hash}…d9a1` }, ...prev.slice(0, 4)])
  }

  return (
    <section
      id="console"
      className="border-b border-[#2d2923] bg-[#14120f] py-20 text-[#f0ece4] lg:py-24"
    >
      <div className="mx-auto max-w-7xl px-5 sm:px-8">
        <Reveal>
          <SectionEyebrow index="04" label="Dashboard & Real Build Archive" tone="dark" />
          <div className="flex flex-col justify-between gap-6 lg:flex-row lg:items-end">
            <div>
              <h2 className="max-w-xl text-[2rem] leading-[1.12] font-semibold tracking-[-0.025em] text-[#f5f2eb] sm:text-[2.4rem]">
                Built for calm, high-signal QA operations.
              </h2>
              <p className="mt-4 max-w-[58ch] text-[0.98rem] leading-[1.65] text-[#a9a295]">
                No flashy marketing dashboards inside the app either. The React control plane uses
                height-encoded outcome bars, CPU reservation meters, node drain switches, and
                SHA-256 verified artifact tables.
              </p>
            </div>

            <div className="flex flex-wrap gap-1 rounded-[3px] border border-[#2d2923] bg-[#0b0a08] p-1">
              {[
                { id: 'overview', label: 'Overview' },
                { id: 'android', label: 'Android Session' },
                { id: 'archive', label: 'Screenshots' },
              ].map((item) => {
                const active = tab === item.id
                return (
                  <button
                    key={item.id}
                    type="button"
                    onClick={() => setTab(item.id as ConsoleTab)}
                    className={`relative rounded-[2px] px-3 py-1.5 font-mono text-[0.75rem] transition-colors ${
                      active ? 'text-[#0d0c0a]' : 'text-[#a9a295] hover:text-[#f0ece4]'
                    }`}
                  >
                    {active && (
                      <motion.span
                        layoutId="console-preview-tab"
                        transition={{ duration: 0.2, ease: EASE_LAB }}
                        className="absolute inset-0 rounded-[2px] bg-[#e3ad3f]"
                      />
                    )}
                    <span className="relative z-10">{item.label}</span>
                  </button>
                )
              })}
            </div>
          </div>
        </Reveal>

        <Reveal delay={0.1} className="mt-10">
          <div className="overflow-hidden rounded-[6px] border border-[#2d2923] bg-[#090807] shadow-[0_24px_70px_-30px_rgba(0,0,0,0.85)]">
            {/* Browser bar */}
            <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1.5 border-b border-[#25211b] bg-[#12100d] px-4 py-2.5">
              <div className="flex min-w-0 items-center gap-2">
                <span className="h-2.5 w-2.5 shrink-0 rounded-full bg-[#3d372f]" />
                <span className="h-2.5 w-2.5 shrink-0 rounded-full bg-[#3d372f]" />
                <span className="h-2.5 w-2.5 shrink-0 rounded-full bg-[#3d372f]" />
                <span className="ml-2 truncate font-mono text-[0.72rem] text-[#8f887b]">
                  {tab === 'archive'
                    ? 'CrossLab 0.2.0'
                    : 'http://localhost:8080/'}
                </span>
              </div>
              <span className="font-mono text-[0.65rem] uppercase tracking-[0.06em] text-[#787166] sm:text-[0.68rem]">
                {tab === 'archive' ? 'Real screenshots · sample data' : 'Interactive preview · sample data'}
              </span>
            </div>

            <AnimatePresence mode="wait">
              {tab === 'archive' ? (
                <motion.div
                  key="archive"
                  initial={{ opacity: 0 }}
                  animate={{ opacity: 1 }}
                  exit={{ opacity: 0 }}
                  transition={{ duration: 0.22 }}
                  className="bg-[#f5f4f2] p-4 sm:p-6"
                >
                  <div className="space-y-6">
                    {SCREENSHOTS.map((shot) => (
                      <figure key={shot.src}>
                        <img
                          src={shot.src}
                          alt={shot.caption}
                          width={1920}
                          height={1200}
                          className="mx-auto block h-auto w-full rounded-[4px] border border-[#d6d1c6]"
                        />
                        <figcaption className="mt-2 font-mono text-[0.74rem] text-[#5b574e]">{shot.caption}</figcaption>
                      </figure>
                    ))}
                  </div>
                </motion.div>
              ) : (
                <motion.div
                  key={tab}
                  initial={{ opacity: 0, y: 6 }}
                  animate={{ opacity: 1, y: 0 }}
                  exit={{ opacity: 0, y: -4 }}
                  transition={{ duration: 0.22, ease: EASE_LAB }}
                  className="grid min-h-[430px] bg-white text-[#1b1a17] md:grid-cols-[13.5rem_minmax(0,1fr)]"
                >
                  {/* Authentic obsidian rail from web/dashboard/src/App.tsx */}
                  <aside className="flex flex-col bg-[#0d0c0a] p-4 text-[#b5afa2]">
                    <div className="flex items-center gap-2.5 text-[0.95rem] font-semibold text-white">
                      <img src="./assets/crosslab-mark.png" alt="" className="h-8 w-8 rounded-[3px]" />
                      CrossLab
                    </div>
                    <nav className="mt-5 flex gap-1 overflow-x-auto md:flex-col">
                      {[
                        { id: 'overview', label: 'Overview' },
                        { id: 'android', label: 'Sessions' },
                        { id: 'runs', label: 'Runs', staticOnly: true },
                        { id: 'envs', label: 'Environments', staticOnly: true },
                      ].map((n) => {
                        const isActive = n.id === tab
                        return (
                          <button
                            key={n.id}
                            type="button"
                            disabled={n.staticOnly}
                            onClick={() => {
                              if (!n.staticOnly) setTab(n.id as ConsoleTab)
                            }}
                            className={`rounded px-2.5 py-2 text-left text-[0.84rem] whitespace-nowrap transition-colors ${
                              isActive
                                ? 'bg-[#26231d] font-medium text-white'
                                : n.staticOnly
                                  ? 'cursor-default text-[#6f695e]'
                                  : 'hover:text-white'
                            }`}
                          >
                            {n.label}
                          </button>
                        )
                      })}
                    </nav>
                    <div className="mt-auto hidden space-y-1 pt-6 text-[0.75rem] md:block">
                      <div className="inline-flex items-center gap-1.5 text-[#67b98a]">
                        <span className="h-2 w-2 rounded-full bg-[#67b98a]" />
                        Healthy
                      </div>
                      <div className="text-[#8f887b]">Version 0.2.0, production</div>
                    </div>
                  </aside>

                  {tab === 'overview' ? (
                    <div className="space-y-8 p-5 sm:p-8">
                      <div className="flex flex-wrap items-start justify-between gap-4 border-b border-[#e2e0db] pb-5">
                        <div>
                          <h3 className="text-[1.4rem] font-semibold tracking-[-0.02em]">Overview</h3>
                          <p className="mt-1 text-[0.85rem] text-[#5f5c54] tabular-nums">
                            2 sessions active. {nodeDraining ? '1' : '2'} of 2 nodes online.
                          </p>
                        </div>
                        <span className="inline-flex h-9 items-center rounded-[4px] bg-[#e3ad3f] px-3.5 text-[0.82rem] font-medium text-[#1b1a17]">
                          New session
                        </span>
                      </div>

                      {/* Real OutcomeStrip replica */}
                      <div>
                        <div className="mb-3 flex flex-wrap items-center justify-between gap-2 text-[0.82rem]">
                          <span className="font-semibold">Last {SAMPLE_OUTCOMES.length} sessions</span>
                          <span className="font-mono text-[0.72rem] text-[#7c776d]">
                            Hover or tap bars to inspect
                          </span>
                        </div>
                        <div
                          className="flex h-20 items-end gap-[2px] border-b border-[#bdb9b0] sm:gap-[3px]"
                          onMouseLeave={() => setHovered(null)}
                        >
                          {SAMPLE_OUTCOMES.map((s) => (
                            <button
                              key={s.id}
                              type="button"
                              aria-label={`${s.name}, ${s.state}, ${s.duration}`}
                              onMouseEnter={() => setHovered(s)}
                              onClick={() => setHovered(s)}
                              className={`flex h-full min-w-0 flex-1 cursor-pointer items-end border-0 bg-transparent p-0 transition-colors hover:bg-[#f5f4f2] ${
                                hovered?.id === s.id ? 'bg-[#f5f4f2]' : ''
                              }`}
                            >
                              <span
                                className="block w-full rounded-t-[2px]"
                                style={{
                                  height: OUTCOME_STYLE[s.outcome].height,
                                  backgroundColor: OUTCOME_STYLE[s.outcome].bg,
                                }}
                              />
                            </button>
                          ))}
                        </div>
                        <div className="mt-2.5 min-h-[1.25rem] text-[0.8rem] text-[#5f5c54]">
                          {hovered ? (
                            <span>
                              <strong className="font-medium text-[#1b1a17]">{hovered.name}</strong>,{' '}
                              {hovered.state.toLowerCase()} in {hovered.duration}
                            </span>
                          ) : (
                            <div className="flex flex-wrap gap-x-5 gap-y-1 tabular-nums">
                              <span>2 failed</span>
                              <span>2 in progress</span>
                              <span>23 completed</span>
                              <span>1 cancelled</span>
                            </div>
                          )}
                        </div>
                      </div>

                      {/* Real NodeList card with working Drain/Resume toggle */}
                      <div>
                        <h4 className="mb-3 text-[0.88rem] font-semibold">Nodes</h4>
                        <div className="divide-y divide-[#e2e0db] border-y border-[#e2e0db]">
                          <div className="space-y-3 py-4">
                            <div className="flex flex-wrap items-start justify-between gap-3">
                              <div>
                                <div className="flex items-center gap-3">
                                  <span className="font-medium">win-dev-01</span>
                                  <span
                                    className={`inline-flex items-center gap-1.5 font-mono text-[0.72rem] ${
                                      nodeDraining ? 'text-[#94590a]' : 'text-[#2b7a4b]'
                                    }`}
                                  >
                                    <span
                                      className="h-1.5 w-1.5 rounded-full"
                                      style={{
                                        backgroundColor: nodeDraining ? '#94590a' : '#2b7a4b',
                                      }}
                                    />
                                    {nodeDraining ? 'Draining' : 'Online'}
                                  </span>
                                </div>
                                <p className="mt-0.5 text-[0.8rem] text-[#5f5c54]">
                                  Windows 11, x64, agent 0.2.0 · Docker + WHPX + Appium 4.1.0
                                </p>
                              </div>
                              <button
                                type="button"
                                onClick={() => setNodeDraining((v) => !v)}
                                className="inline-flex h-8 items-center rounded-[4px] border border-[#bdb9b0] bg-white px-3 text-[0.8rem] font-medium text-[#1b1a17] transition-colors hover:bg-[#f5f4f2]"
                              >
                                {nodeDraining ? 'Resume' : 'Drain'}
                              </button>
                            </div>
                            <div>
                              <div className="flex justify-between text-[0.78rem] tabular-nums">
                                <span>{nodeDraining ? '2' : '4'} of 8 CPUs reserved</span>
                                <span className="text-[#5f5c54]">16.0 GB memory</span>
                              </div>
                              <div className="mt-1.5 h-1.5 overflow-hidden rounded-[2px] bg-[#e2e0db]">
                                <motion.div
                                  className="h-full bg-[#1b1a17]"
                                  animate={{ width: nodeDraining ? '25%' : '50%' }}
                                  transition={{ duration: 0.3, ease: EASE_LAB }}
                                />
                              </div>
                            </div>
                          </div>
                        </div>
                      </div>
                    </div>
                  ) : (
                    /* Android Session Evidence Panel replica */
                    <div className="space-y-6 p-5 sm:p-8">
                      <div className="flex flex-wrap items-start justify-between gap-4 border-b border-[#e2e0db] pb-4">
                        <div>
                          <div className="font-mono text-[0.72rem] text-[#5f5c54]">
                            sessions / android / crosslab_tv_val
                          </div>
                          <h3 className="mt-1 text-[1.35rem] font-semibold tracking-[-0.02em]">
                            com.crosslab.demo
                          </h3>
                          <p className="mt-1 text-[0.82rem] text-[#5f5c54]">
                            UiAutomator2 10.8.5 · Appium loopback 127.0.0.1:4723 · private systemPort
                          </p>
                        </div>
                        <span className="inline-flex items-center gap-1.5 rounded-[3px] bg-[#e7f3ec] px-2.5 py-1 font-mono text-[0.74rem] text-[#2b7a4b]">
                          <span className="live-dot h-1.5 w-1.5 rounded-full bg-[#2b7a4b]" />
                          Running
                        </span>
                      </div>

                      {/* Interactive evidence buttons */}
                      <div className="flex flex-wrap gap-2">
                        <button
                          type="button"
                          onClick={() =>
                            addArtifact('Screenshot', `screenshot-${artifacts.length + 1}.png`, '196 KB')
                          }
                          className="inline-flex h-9 items-center gap-2 rounded-[4px] border border-[#bdb9b0] bg-white px-3 text-[0.82rem] font-medium hover:bg-[#f5f4f2]"
                        >
                          <Camera className="h-3.5 w-3.5" />
                          Take screenshot
                        </button>
                        <button
                          type="button"
                          onClick={() =>
                            addArtifact('Logcat', `logcat-${artifacts.length + 1}.txt`, '58 KB')
                          }
                          className="inline-flex h-9 items-center gap-2 rounded-[4px] border border-[#bdb9b0] bg-white px-3 text-[0.82rem] font-medium hover:bg-[#f5f4f2]"
                        >
                          <FileText className="h-3.5 w-3.5" />
                          Capture Logcat
                        </button>
                        <button
                          type="button"
                          onClick={() => {
                            if (recording) {
                              setRecording(false)
                              addArtifact('Video', 'android-recording.mp4', '4.2 MB')
                            } else {
                              setRecording(true)
                            }
                          }}
                          className={`inline-flex h-9 items-center gap-2 rounded-[4px] px-3 text-[0.82rem] font-medium transition-colors ${
                            recording
                              ? 'bg-[#b3302a] text-white hover:bg-[#962621]'
                              : 'bg-[#e3ad3f] text-[#1b1a17] hover:bg-[#d39b29]'
                          }`}
                        >
                          {recording ? (
                            <>
                              <Square className="h-3 w-3 fill-current" />
                              Stop recording
                            </>
                          ) : (
                            <>
                              <Video className="h-3.5 w-3.5" />
                              Start recording
                            </>
                          )}
                        </button>
                      </div>

                      <div className="overflow-x-auto">
                        <table className="data-table w-full border-collapse text-[0.82rem] tabular-nums">
                          <thead>
                            <tr className="border-b border-[#bdb9b0] text-left font-mono text-[0.7rem] uppercase text-[#5f5c54]">
                              <th className="py-2 pr-4 font-normal">Artifact</th>
                              <th className="py-2 pr-4 font-normal">Kind</th>
                              <th className="py-2 pr-4 font-normal">Size</th>
                              <th className="py-2 font-normal">SHA-256</th>
                            </tr>
                          </thead>
                          <tbody>
                            <AnimatePresence initial={false}>
                              {artifacts.map((art) => (
                                <motion.tr
                                  key={`${art.name}-${art.sha}`}
                                  initial={{ opacity: 0, y: -4 }}
                                  animate={{ opacity: 1, y: 0 }}
                                  transition={{ duration: 0.18 }}
                                  className="border-b border-[#e2e0db]"
                                >
                                  <td className="py-2.5 pr-4 font-mono text-[0.78rem] text-[#1b1a17]">
                                    {art.name}
                                  </td>
                                  <td className="py-2.5 pr-4 text-[#5f5c54]">{art.kind}</td>
                                  <td className="py-2.5 pr-4 text-[#5f5c54]">{art.size}</td>
                                  <td className="py-2.5 font-mono text-[0.74rem] text-[#5f5c54]">
                                    {art.sha}
                                  </td>
                                </motion.tr>
                              ))}
                            </AnimatePresence>
                          </tbody>
                        </table>
                      </div>

                      <div className="rounded-[4px] border border-[#e2e0db] bg-[#f5f4f2] p-3 text-[0.78rem] text-[#5f5c54]">
                        Click the buttons above to simulate evidence capture. In CrossLab, the emulator&apos;s
                        screen is live, with touch and keyboard. No raw ADB or emulator gRPC ports are
                        exposed.
                      </div>
                    </div>
                  )}
                </motion.div>
              )}
            </AnimatePresence>
          </div>
        </Reveal>
      </div>
    </section>
  )
}
