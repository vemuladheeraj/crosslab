import { AnimatePresence, motion } from 'framer-motion'
import { ChevronDown } from 'lucide-react'
import { useState } from 'react'
import { API_ENDPOINTS, SDK_SNIPPETS, type SdkId } from '../data/crosslab'
import { CodeBlock } from './CodeBlock'
import { EASE_LAB, Reveal, SectionEyebrow } from './Motion'

const METHOD_COLOR: Record<string, string> = {
  GET: 'bg-[#e7f3ec] text-[#2b7a4b]',
  POST: 'bg-[#faf3e3] text-[#8c610d]',
  WS: 'bg-[#eef4f8] text-[#1f4d73]',
  ANY: 'bg-[#efece6] text-[#454139]',
}

export function SdkSection() {
  const [activeId, setActiveId] = useState<SdkId>('csharp-selenium')
  const [showApiTable, setShowApiTable] = useState(true)

  const active = SDK_SNIPPETS.find((s) => s.id === activeId) ?? SDK_SNIPPETS[0]

  return (
    <section
      id="sdks"
      className="blueprint-light border-b border-[#e2dfd7] bg-[#faf9f6] py-20 text-[#191815] lg:py-24"
    >
      <div className="mx-auto max-w-7xl px-5 sm:px-8">
        <Reveal>
          <SectionEyebrow index="05" label="Drop-In SDKs & API" tone="light" />
          <div className="grid gap-10 lg:grid-cols-[minmax(0,0.85fr)_minmax(0,1.15fr)] lg:gap-12">
            <div className="min-w-0">
              <h2 className="text-[2rem] leading-[1.12] font-semibold tracking-[-0.025em] sm:text-[2.4rem]">
                Keep your test suite. Only swap the endpoint URL.
              </h2>
              <p className="mt-4 text-[0.98rem] leading-[1.65] text-[#5b574e]">
                CrossLab speaks standard W3C WebDriver, Playwright WebSocket, and Appium
                UiAutomator2 protocols. Create a session over REST, point your existing driver at
                the returned URL, and stop when done.
              </p>

              {/* Vertical selector tabs */}
              <div className="mt-8 space-y-1.5" role="tablist" aria-label="SDK examples">
                {SDK_SNIPPETS.map((snippet) => {
                  const isActive = snippet.id === activeId
                  return (
                    <button
                      key={snippet.id}
                      type="button"
                      role="tab"
                      aria-selected={isActive}
                      onClick={() => setActiveId(snippet.id)}
                      className={`relative flex w-full items-center justify-between gap-3 rounded-[3px] border px-4 py-3 text-left transition-colors ${
                        isActive
                          ? 'border-[#191815] bg-white text-[#191815]'
                          : 'border-[#e2dfd7] bg-transparent text-[#5b574e] hover:border-[#bfb9ac] hover:bg-white/60 hover:text-[#191815]'
                      }`}
                    >
                      {isActive && (
                        <motion.span
                          layoutId="sdk-active-bar"
                          transition={{ duration: 0.22, ease: EASE_LAB }}
                          className="absolute inset-y-0 left-0 w-[3px] bg-[#e3ad3f]"
                        />
                      )}
                      <span className="shrink-0 text-[0.9rem] font-medium">{snippet.label}</span>
                      <span className="min-w-0 truncate font-mono text-[0.72rem] text-[#7c776d]">
                        {snippet.sourceFile.replace('docs/', '')}
                      </span>
                    </button>
                  )
                })}
              </div>

              <p className="mt-5 text-[0.875rem] leading-[1.6] text-[#5b574e]">
                {active.description}
              </p>
            </div>

            <div className="min-w-0">
              <AnimatePresence mode="wait">
                <motion.div
                  key={active.id}
                  initial={{ opacity: 0, y: 8 }}
                  animate={{ opacity: 1, y: 0 }}
                  exit={{ opacity: 0, y: -6 }}
                  transition={{ duration: 0.2, ease: EASE_LAB }}
                >
                  <CodeBlock
                    code={active.code}
                    language={active.language}
                    label={active.sourceFile}
                  />
                </motion.div>
              </AnimatePresence>
            </div>
          </div>
        </Reveal>

        {/* Compact REST API Reference */}
        <Reveal delay={0.1} className="mt-16 border-t border-[#e2dfd7] pt-10">
          <button
            type="button"
            onClick={() => setShowApiTable((v) => !v)}
            className="flex w-full items-center justify-between gap-4 text-left"
          >
            <div>
              <h3 className="text-[1.15rem] font-semibold tracking-[-0.015em]">
                Core REST &amp; WebSocket routes (v1)
              </h3>
              <p className="mt-0.5 text-[0.85rem] text-[#5b574e]">
                RFC 7807 problem details on error · OpenAPI spec at /openapi/v1.json in Development
              </p>
            </div>
            <ChevronDown
              className={`h-5 w-5 shrink-0 text-[#5b574e] transition-transform duration-200 ${
                showApiTable ? 'rotate-180' : ''
              }`}
            />
          </button>

          <AnimatePresence initial={false}>
            {showApiTable && (
              <motion.div
                initial={{ opacity: 0, height: 0 }}
                animate={{ opacity: 1, height: 'auto' }}
                exit={{ opacity: 0, height: 0 }}
                transition={{ duration: 0.26, ease: EASE_LAB }}
                className="overflow-hidden"
              >
                <div className="mt-6">
                  <div className="mb-2 flex justify-end font-mono text-[0.68rem] text-[#7c776d] sm:hidden">
                    Swipe table horizontally →
                  </div>
                  <div className="overflow-x-auto">
                    <table className="spec-table min-w-[640px]">
                    <thead>
                      <tr>
                        <th className="w-20">Method</th>
                        <th>Route</th>
                        <th>Purpose</th>
                      </tr>
                    </thead>
                    <tbody>
                      {API_ENDPOINTS.map((ep) => (
                        <tr key={`${ep.method}-${ep.route}`}>
                          <td>
                            <span
                              className={`inline-block rounded-[2px] px-2 py-0.5 font-mono text-[0.68rem] font-medium ${
                                METHOD_COLOR[ep.method] ?? 'bg-[#efece6] text-[#191815]'
                              }`}
                            >
                              {ep.method}
                            </span>
                          </td>
                          <td className="font-mono text-[0.8rem] text-[#191815]">{ep.route}</td>
                          <td className="text-[0.88rem] text-[#5b574e]">{ep.purpose}</td>
                        </tr>
                      ))}
                    </tbody>
                    </table>
                  </div>
                </div>
              </motion.div>
            )}
          </AnimatePresence>
        </Reveal>
      </div>
    </section>
  )
}
