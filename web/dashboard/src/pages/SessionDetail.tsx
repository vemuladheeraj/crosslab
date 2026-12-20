import { useCallback, useState } from 'react'
import { api } from '../api/client'
import type { CreateSessionResponse, SessionDto } from '../api/types'
import { BrowserViewer } from '../components/BrowserViewer'
import { StatusBadge } from '../components/StatusBadge'
import { ErrorBox, Polled, Section, buttonClass, cardClass, secondaryButtonClass } from '../components/ui'
import { formatMemory } from '../lib/format'
import { canStop, formatDuration, isEnded, isLive, isPending, sessionTitle } from '../lib/sessions'
import { usePolling } from '../lib/usePolling'

export function SessionDetail({ id, created }: { id: string; created?: CreateSessionResponse }) {
  const session = usePolling(useCallback((signal: AbortSignal) => api.session(id, signal), [id]), 1500)
  const events = usePolling(useCallback((signal: AbortSignal) => api.sessionEvents(id, signal), [id]), 2000)
  const artifacts = usePolling(useCallback((signal: AbortSignal) => api.artifacts(id, signal), [id]), 2000)

  return (
    <>
      <Polled state={session}>{(data) => <Header session={data} created={created} />}</Polled>

      <Section title="Evidence">
        <Polled state={artifacts}>
          {(data) =>
            data.length === 0 ? (
              <p className="text-sm text-slate-500">Nothing collected yet.</p>
            ) : (
              <ul className={`divide-y divide-slate-100 ${cardClass}`}>
                {data.map((a) => (
                  <li key={a.id} className="flex items-center justify-between gap-3 px-4 py-2 text-sm">
                    <span>
                      <span className="font-medium">{a.kind}</span>
                      <span className="ml-2 text-slate-500">
                        {a.fileName} · {(a.sizeBytes / 1024).toFixed(1)} KB
                      </span>
                    </span>
                    <a className="text-sky-700 hover:underline" href={api.artifactUrl(id, a.id)} download={a.fileName}>
                      Download
                    </a>
                  </li>
                ))}
              </ul>
            )
          }
        </Polled>
      </Section>

      <Section title="Events">
        <Polled state={events}>
          {(data) => (
            <ol className={`divide-y divide-slate-100 text-sm ${cardClass}`}>
              {data.map((e, i) => (
                <li key={i} className="grid grid-cols-[6rem_10rem_1fr] gap-3 px-4 py-2">
                  <time className="text-slate-500" dateTime={e.at}>
                    {new Date(e.at).toLocaleTimeString()}
                  </time>
                  <span className="font-medium">{e.type}</span>
                  <span className="text-slate-700">{e.message}</span>
                </li>
              ))}
            </ol>
          )}
        </Polled>
      </Section>
    </>
  )
}

function Header({ session, created }: { session: SessionDto; created?: CreateSessionResponse }) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()

  const run = (action: () => Promise<unknown>) => {
    setBusy(true)
    setError(undefined)
    action()
      .catch((e: Error) => setError(e.message))
      .finally(() => setBusy(false))
  }

  const facts: [string, string][] = [
    ['Session', session.id],
    ['Engine', session.engine],
    ['Mode', session.mode],
    ['Node', session.nodeName ?? 'not assigned'],
    ['Resources', `${session.cpu} CPU · ${formatMemory(session.memoryMb)}`],
    ['Duration', formatDuration(session.createdAt, session.endedAt)],
    ['Expires', isEnded(session.state) ? '—' : new Date(session.expiresAt).toLocaleTimeString()],
    ['Cleanup', session.cleanupState],
  ]
  if (session.android) {
    facts.push(
      ['AVD', session.android.avdName],
      ['Emulator', session.android.emulatorInstanceId ?? 'not started'],
      ['ADB serial (on the node)', session.android.adbSerial ?? '—'],
    )
  } else {
    facts.push(['Video', session.recordVideo ? 'Recording enabled' : 'Off'])
  }
  if (session.testName) {
    facts.push(['Test name', session.testName])
  }
  if (session.tags.length > 0) {
    facts.push(['Tags', session.tags.join(', ')])
  }

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-3">
          <h2 className="text-lg font-semibold">{sessionTitle(session)}</h2>
          <StatusBadge status={session.state} />
        </div>
        <div className="flex gap-2">
          {session.testRunId && (
            <a className={secondaryButtonClass} href={`#/runs/${session.testRunId}`}>
              View run
            </a>
          )}
          {session.engine === 'Selenium' && (
            <button
              type="button"
              className={secondaryButtonClass}
              disabled={busy || !isLive(session.state)}
              onClick={() => run(() => api.screenshot(session.id))}
            >
              Screenshot
            </button>
          )}
          <button
            type="button"
            className={buttonClass}
            disabled={busy || !canStop(session.state)}
            onClick={() => run(() => api.stopSession(session.id))}
          >
            Stop session
          </button>
        </div>
      </div>

      {error && <ErrorBox>{error}</ErrorBox>}
      {session.failureReason && <ErrorBox>{session.failureReason}</ErrorBox>}

      <dl className={`grid gap-x-6 gap-y-2 p-4 text-sm sm:grid-cols-2 lg:grid-cols-4 ${cardClass}`}>
        {facts.map(([label, value]) => (
          <div key={label}>
            <dt className="text-xs uppercase tracking-wide text-slate-500">{label}</dt>
            <dd className="break-all">{value}</dd>
          </div>
        ))}
      </dl>

      {session.engine === 'Selenium' && session.mode === 'Automated' && created && !isEnded(session.state) && (
        <div className={`space-y-2 p-4 text-sm ${cardClass}`}>
          <p className="font-medium">WebDriver URL (shown only now; it contains this session&apos;s access token)</p>
          <code className="block rounded-lg bg-slate-900 p-3 text-xs break-all text-slate-100">{created.webDriverUrl}</code>
          <button
            type="button"
            className={secondaryButtonClass}
            onClick={() => run(() => navigator.clipboard.writeText(created.webDriverUrl))}
          >
            Copy
          </button>
        </div>
      )}

      {session.engine === 'Playwright' && created?.playwrightUrl && !isEnded(session.state) && (
        <div className={`space-y-2 p-4 text-sm ${cardClass}`}>
          <p className="font-medium">Playwright WebSocket endpoint (shown only now; send the access token as Bearer auth or ?token=...)</p>
          <code className="block rounded-lg bg-slate-900 p-3 text-xs break-all text-slate-100">{created.playwrightUrl}</code>
          <p className="text-xs text-slate-500">
            Access token: <code className="font-mono text-slate-700">{created.accessToken}</code>
          </p>
          <button
            type="button"
            className={secondaryButtonClass}
            onClick={() => run(() => navigator.clipboard.writeText(created.playwrightUrl ?? ''))}
          >
            Copy URL
          </button>
        </div>
      )}

      {isPending(session.state) && (
        <div className="animate-pulse rounded-xl bg-slate-200/60 p-8 text-center text-sm text-slate-600">
          {session.android ? 'Starting the emulator and waiting for Android to boot…' : 'Preparing the browser…'}
        </div>
      )}
      {isLive(session.state) && session.engine === 'Selenium' && session.mode === 'Manual' && (
        <BrowserViewer sessionId={session.id} />
      )}
      {isLive(session.state) && session.engine === 'Selenium' && session.mode === 'Automated' && (
        <WatchToggle sessionId={session.id} />
      )}
    </div>
  )
}

/** Automated runs can be watched on demand; watching does not affect the test unless you interact. */
function WatchToggle({ sessionId }: { sessionId: string }) {
  const [watching, setWatching] = useState(false)
  return watching ? (
    <BrowserViewer sessionId={sessionId} />
  ) : (
    <button type="button" className={secondaryButtonClass} onClick={() => setWatching(true)}>
      Watch this test run
    </button>
  )
}
