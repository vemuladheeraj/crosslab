import { useCallback, useState, type ReactNode } from 'react'
import { api } from '../api/client'
import type { ArtifactDto, CreateSessionResponse, SessionDto, SessionEventDto } from '../api/types'
import { BrowserViewer } from '../components/BrowserViewer'
import { FileList, Recording, Screenshots } from '../components/Evidence'
import { StatusBadge } from '../components/StatusBadge'
import { ErrorBox, Facts, PageHeader, Polled, Section, secondaryButtonClass } from '../components/ui'
import { formatMemory } from '../lib/format'
import { humanize } from '../lib/labels'
import { canStop, formatDuration, isEnded, isLive, isPending, sessionName, sessionTitle } from '../lib/sessions'
import { usePolling } from '../lib/usePolling'

export function SessionDetail({ id, created }: { id: string; created?: CreateSessionResponse }) {
  const session = usePolling(useCallback((signal: AbortSignal) => api.session(id, signal), [id]), 1500)
  const events = usePolling(useCallback((signal: AbortSignal) => api.sessionEvents(id, signal), [id]), 2000)
  const artifacts = usePolling(useCallback((signal: AbortSignal) => api.artifacts(id, signal), [id]), 2000)
  const screenshots = artifacts.data?.filter((a) => a.kind === 'Screenshot') ?? []

  return (
    <Polled state={session}>
      {(data) => (
        <>
          <Header session={data} />
          <div className="grid gap-x-12 gap-y-10 xl:grid-cols-[minmax(0,1fr)_20rem]">
            <div className="min-w-0 space-y-10">
              <Stage session={data} created={created} artifacts={artifacts.data ?? []} />
              {screenshots.length > 0 && (
                <Section title="Screenshots">
                  <Screenshots sessionId={id} artifacts={screenshots} />
                </Section>
              )}
              <Section title="Timeline">
                <Polled state={events}>{(list) => <Timeline events={list} start={data.createdAt} />}</Polled>
              </Section>
            </div>
            <div className="min-w-0 space-y-10">
              <Section title="Details">
                <Facts items={facts(data)} />
              </Section>
              <Section title="Files">
                <Polled state={artifacts}>
                  {(list) =>
                    list.length === 0 ? (
                      <p className="text-ink-soft">
                        {isEnded(data.state) ? 'Nothing was collected.' : 'Logs and recordings appear here when the session ends.'}
                      </p>
                    ) : (
                      <FileList sessionId={id} artifacts={list} />
                    )
                  }
                </Polled>
              </Section>
            </div>
          </div>
        </>
      )}
    </Polled>
  )
}

function Header({ session }: { session: SessionDto }) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()

  const run = (action: () => Promise<unknown>) => {
    setBusy(true)
    setError(undefined)
    action()
      .catch((e: Error) => setError(e.message))
      .finally(() => setBusy(false))
  }

  return (
    <div className="space-y-4">
      <PageHeader
        title={sessionName(session)}
        back={{ href: '#/sessions', label: 'All sessions' }}
        status={<StatusBadge status={session.state} />}
        actions={
          <>
            {session.testRunId && (
              <a className={secondaryButtonClass} href={`#/runs/${session.testRunId}`}>
                View run
              </a>
            )}
            {session.engine === 'Selenium' && isLive(session.state) && (
              <button type="button" className={secondaryButtonClass} disabled={busy} onClick={() => run(() => api.screenshot(session.id))}>
                Take screenshot
              </button>
            )}
            {canStop(session.state) && (
              <button type="button" className={secondaryButtonClass} disabled={busy} onClick={() => run(() => api.stopSession(session.id))}>
                Stop session
              </button>
            )}
          </>
        }
      >
        {session.testName && sessionTitle(session)}
      </PageHeader>
      {error && <ErrorBox>{error}</ErrorBox>}
      {session.failureReason && <ErrorBox>{session.failureReason}</ErrorBox>}
    </div>
  )
}

/** Whatever matters most right now: how to connect, start-up progress, the live browser, or the recording. */
function Stage({ session, created, artifacts }: { session: SessionDto; created?: CreateSessionResponse; artifacts: ArtifactDto[] }) {
  const open = !isEnded(session.state)
  // Recordings open on a black frame, so the last screenshot stands in until playback starts.
  const screenshot = artifacts.findLast((a) => a.kind === 'Screenshot')
  const liveSelenium = isLive(session.state) && session.engine === 'Selenium'

  return (
    <>
      {open && created && session.engine === 'Selenium' && session.mode === 'Automated' && (
        <ConnectionBox title="WebDriver URL" values={[['URL', created.webDriverUrl]]}>
          Shown only now. It contains this session&apos;s access token.
        </ConnectionBox>
      )}
      {open && created?.playwrightUrl && session.engine === 'Playwright' && (
        <ConnectionBox
          title="Playwright WebSocket endpoint"
          values={[
            ['URL', created.playwrightUrl],
            ['Token', created.accessToken],
          ]}
        >
          Shown only now. Send the access token as Bearer auth or as ?token=.
        </ConnectionBox>
      )}
      {isPending(session.state) && (
        <div role="status" className="flex aspect-video items-center justify-center rounded bg-rail p-6 text-center text-rail-ink">
          {session.state === 'Queued'
            ? 'Waiting for a node with free capacity…'
            : session.android
              ? 'Starting the emulator and waiting for Android to boot…'
              : 'Starting the browser…'}
        </div>
      )}
      {liveSelenium && session.mode === 'Manual' && <BrowserViewer sessionId={session.id} />}
      {liveSelenium && session.mode === 'Automated' && <WatchToggle sessionId={session.id} />}
      {artifacts
        .filter((a) => a.kind === 'Video')
        .map((a) => (
          <Recording
            key={a.id}
            sessionId={session.id}
            artifact={a}
            poster={screenshot && api.artifactUrl(session.id, screenshot.id)}
          />
        ))}
    </>
  )
}

function Timeline({ events, start }: { events: SessionEventDto[]; start: string }) {
  return (
    <ol className="divide-y divide-line border-y border-line">
      {events.map((e, i) => (
        <li key={i} className="grid grid-cols-[4.5rem_minmax(0,1fr)] gap-x-3 py-2 sm:grid-cols-[4.5rem_11rem_minmax(0,1fr)]">
          <time className="text-ink-soft tabular-nums" dateTime={e.at} title={new Date(e.at).toLocaleString()}>
            {formatDuration(start, e.at)}
          </time>
          <span className="font-medium">{humanize(e.type)}</span>
          {/* "Session is Ready." only repeats the type, so it is left out. */}
          {!/^Session is \w+\.$/.test(e.message) && <span className="col-start-2 text-ink-soft sm:col-start-3">{e.message}</span>}
        </li>
      ))}
    </ol>
  )
}

function facts(session: SessionDto): [string, ReactNode][] {
  const items: [string, ReactNode][] = [
    session.android ? ['Device', session.android.avdName] : ['Browser', sessionTitle(session)],
    ['Engine', session.engine],
    ['Mode', session.mode],
    ['Node', session.nodeName ?? 'Not assigned'],
    ['Size', `${session.cpu} CPUs, ${formatMemory(session.memoryMb)}`],
    ['Created', new Date(session.createdAt).toLocaleString()],
  ]
  if (session.readyAt) items.push(['Start-up', formatDuration(session.createdAt, session.readyAt)])
  items.push(['Total time', formatDuration(session.createdAt, session.endedAt)])
  if (!isEnded(session.state)) items.push(['Expires', new Date(session.expiresAt).toLocaleTimeString()])
  if (session.android) {
    items.push(['Emulator', session.android.emulatorInstanceId ?? 'Not started'], ['ADB serial', session.android.adbSerial ?? 'None'])
  } else {
    items.push(['Recording', session.recordVideo ? 'On' : 'Off'])
  }
  items.push(['Clean-up', humanize(session.cleanupState)])
  if (session.tags.length > 0) items.push(['Tags', session.tags.join(', ')])
  items.push(['Session ID', <code key="id" className="font-mono text-xs break-all">{session.id}</code>])
  return items
}

function ConnectionBox({ title, values, children }: { title: string; values: [label: string, value: string][]; children: ReactNode }) {
  const [message, setMessage] = useState<string>()
  // The clipboard API is missing on plain-http hosts other than localhost.
  const copy = async (label: string, value: string) => {
    try {
      await navigator.clipboard.writeText(value)
      setMessage(`${label} copied.`)
    } catch {
      setMessage('Copying is blocked here. Select the text and copy it yourself.')
    }
  }

  return (
    <section className="space-y-3 rounded bg-raised p-5">
      <div>
        <h2 className="text-base font-semibold">{title}</h2>
        <p className="text-ink-soft">{children}</p>
      </div>
      {values.map(([label, value]) => (
        <div key={label} className="flex items-start gap-3">
          <code className="min-w-0 flex-1 rounded border border-line bg-page px-3 py-2 font-mono text-xs break-all">{value}</code>
          <button type="button" className={secondaryButtonClass} onClick={() => void copy(label, value)}>
            Copy {label === 'URL' ? 'URL' : label.toLowerCase()}
          </button>
        </div>
      ))}
      <p role="status" className="text-ink-soft empty:hidden">
        {message}
      </p>
    </section>
  )
}

/** Automated runs can be watched on demand; watching does not affect the test unless you interact. */
function WatchToggle({ sessionId }: { sessionId: string }) {
  const [watching, setWatching] = useState(false)
  return watching ? (
    <BrowserViewer sessionId={sessionId} />
  ) : (
    <div className="flex aspect-video items-center justify-center rounded bg-rail">
      <button type="button" className="btn btn-primary" onClick={() => setWatching(true)}>
        Watch this test
      </button>
    </div>
  )
}
