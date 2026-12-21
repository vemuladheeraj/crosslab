import { useCallback, useState, type ReactNode } from 'react'
import { api } from '../api/client'
import type { AndroidAppInfoDto, ArtifactDto, CreateSessionResponse, SessionDto, SessionEventDto } from '../api/types'
import { AndroidDevicePanel } from '../components/AndroidDevicePanel'
import { AndroidViewer } from '../components/AndroidViewer'
import { BrowserViewer } from '../components/BrowserViewer'
import { useCopy } from '../components/Code'
import { FileList, Recording, Screenshots } from '../components/Evidence'
import { StatusBadge } from '../components/StatusBadge'
import { ErrorBox, Facts, PageHeader, Polled, Section, secondaryButtonClass } from '../components/ui'
import { formatMemory } from '../lib/format'
import { humanize } from '../lib/labels'
import { formatDuration, isEnded, isLive, isPending, sessionControls, sessionName, sessionTitle } from '../lib/sessions'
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
              {data.engine === 'Android' && isLive(data.state) && (
                <>
                  {sessionControls(data).android && (
                    <Section title="Android apps">
                      <AndroidAppsPanel sessionId={id} />
                    </Section>
                  )}
                  <Section title="Device">
                    <AndroidDevicePanel sessionId={id} canControl={data.canControl} />
                  </Section>
                </>
              )}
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
  const [recording, setRecording] = useState(false)
  const [error, setError] = useState<string>()
  const [note, setNote] = useState<string>()
  const may = sessionControls(session)

  const run = (action: () => Promise<unknown>, onSuccess?: (result: unknown) => void) => {
    setBusy(true)
    setError(undefined)
    setNote(undefined)
    action()
      .then((res) => onSuccess?.(res))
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
            {may.screenshot && (
              <button
                type="button"
                className={secondaryButtonClass}
                disabled={busy}
                onClick={() => run(() => api.screenshot(session.id), () => setNote('Screenshot captured.'))}
              >
                Take screenshot
              </button>
            )}
            {may.android && (
              <>
                <button
                  type="button"
                  className={secondaryButtonClass}
                  disabled={busy}
                  onClick={() => run(() => api.captureAndroidLogcat(session.id), () => setNote('Logcat captured.'))}
                >
                  Capture Logcat
                </button>
                <button
                  type="button"
                  className={secondaryButtonClass}
                  disabled={busy}
                  onClick={() =>
                    recording
                      ? run(() => api.stopAndroidRecording(session.id), () => {
                          setRecording(false)
                          setNote('Recording saved.')
                        })
                      : run(() => api.startAndroidRecording(session.id), () => {
                          setRecording(true)
                          setNote('Screen recording started.')
                        })
                  }
                >
                  {recording ? 'Stop recording' : 'Start recording'}
                </button>
              </>
            )}
            {may.stop && (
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
      {note && (
        <p role="status" className="text-ink-soft">
          {note}
        </p>
      )}
      {session.failureReason && <ErrorBox>{session.failureReason}</ErrorBox>}
    </div>
  )
}

/** Whatever matters most right now: how to connect, start-up progress, the live browser, or the recording. */
function Stage({ session, created, artifacts }: { session: SessionDto; created?: CreateSessionResponse; artifacts: ArtifactDto[] }) {
  const open = !isEnded(session.state)
  // Recordings open on a black frame, so the last screenshot stands in until playback starts.
  const screenshot = artifacts.findLast((a) => a.kind === 'Screenshot')
  const live = isLive(session.state)
  const liveSelenium = sessionControls(session).browserView

  return (
    <>
      {open && created && session.engine === 'Selenium' && session.mode === 'Automated' && (
        <ConnectionBox title="WebDriver URL" values={[['URL', created.webDriverUrl]]}>
          Shown only now. It contains this session&apos;s access token.
        </ConnectionBox>
      )}
      {open && created?.webDriverUrl && session.engine === 'Android' && (
        <ConnectionBox title="Appium WebDriver URL" values={[['URL', created.webDriverUrl]]}>
          Shown only now. Connects to this session&apos;s managed UiAutomator2 session through CrossLab.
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
      {live && !session.canControl && session.engine === 'Selenium' && (
        <p className="text-ink-soft">The live view is open to people who can control this session.</p>
      )}
      {live && session.engine === 'Android' && <AndroidViewer sessionId={session.id} />}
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
    if (session.android.appiumState || session.android.appiumSessionId) {
      items.push(
        ['Appium state', session.android.appiumState ?? 'None'],
        [
          'Appium session',
          session.android.appiumSessionId ? (
            <code key="appium-id" className="font-mono text-xs break-all">
              {session.android.appiumSessionId}
            </code>
          ) : (
            'Not created'
          ),
        ],
      )
    }
  } else {
    items.push(['Recording', session.recordVideo ? 'On' : 'Off'])
  }
  const ran = session.configuration
  if (ran?.template) items.push(['Template', ran.template])
  if (ran?.settings) {
    const s = ran.settings
    const text = [s.screenWidth && `${s.screenWidth}x${s.screenHeight}`, s.locale, s.timeZone, ...Object.entries(s.variables ?? {}).map(([k, v]) => `${k}=${v}`)]
    items.push(['Settings', text.filter(Boolean).join(', ')])
  }
  if (ran?.image) items.push(['Image', <code key="image" className="font-mono text-xs break-all">{ran.image}</code>])
  if (ran?.nodeSystem) items.push(['Ran on', `${ran.nodeSystem}${ran.agentVersion ? `, agent ${ran.agentVersion}` : ''}`])
  items.push(['Clean-up', humanize(session.cleanupState)])
  if (session.tags.length > 0) items.push(['Tags', session.tags.join(', ')])
  items.push(['Session ID', <code key="id" className="font-mono text-xs break-all">{session.id}</code>])
  return items
}

function ConnectionBox({ title, values, children }: { title: string; values: [label: string, value: string][]; children: ReactNode }) {
  const { message, copy } = useCopy()

  return (
    <section className="space-y-3 rounded bg-raised p-5">
      <div>
        <h2 className="text-base font-semibold">{title}</h2>
        <p className="text-ink-soft">{children}</p>
      </div>
      {values.map(([label, value]) => (
        <div key={label} className="flex items-start gap-3">
          <code className="min-w-0 flex-1 rounded border border-line bg-page px-3 py-2 font-mono text-xs break-all">{value}</code>
          <button type="button" className={secondaryButtonClass} onClick={() => void copy(value, label)}>
            Copy {label === 'URL' ? 'URL' : label.toLowerCase()}
          </button>
        </div>
      ))}
      <p role="status" className="text-ink-soft empty:hidden">
        {message}
      </p>
      <p>
        <a className="link" href="#/start">
          Examples in C#, Python and TypeScript
        </a>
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

function AndroidAppsPanel({ sessionId }: { sessionId: string }) {
  const [pkg, setPkg] = useState('')
  const [activity, setActivity] = useState('')
  const [file, setFile] = useState<File | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()
  const [message, setMessage] = useState<string>()
  const [appInfo, setAppInfo] = useState<AndroidAppInfoDto | null>(null)

  const run = async (fn: () => Promise<void>) => {
    setBusy(true)
    setError(undefined)
    setMessage(undefined)
    try {
      await fn()
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Operation failed.')
    } finally {
      setBusy(false)
    }
  }

  const trimmedPkg = pkg.trim()
  const trimmedActivity = activity.trim() || undefined

  return (
    <div className="space-y-4 rounded border border-line bg-raised p-4">
      <div className="flex flex-wrap items-end gap-3">
        <label className="min-w-0 flex-1 space-y-1">
          <span className="block text-sm font-medium">Install APK</span>
          <input
            type="file"
            accept=".apk,application/vnd.android.package-archive"
            className="block w-full text-sm"
            onChange={(e) => setFile(e.target.files?.[0] ?? null)}
          />
        </label>
        <button
          type="button"
          className={secondaryButtonClass}
          disabled={busy || !file}
          onClick={() =>
            void run(async () => {
              if (!file) return
              const res = await api.installAndroidApk(sessionId, file)
              if (res.packageName) setPkg(res.packageName)
              setMessage(
                `Installed ${res.packageName ?? 'APK'}${res.versionName ? ` v${res.versionName}` : ''} (${res.sha256.slice(0, 12)}…).`,
              )
            })
          }
        >
          Upload &amp; install
        </button>
      </div>

      <div className="grid gap-3 sm:grid-cols-2">
        <label className="space-y-1">
          <span className="block text-sm font-medium">Package name</span>
          <input
            type="text"
            value={pkg}
            onChange={(e) => setPkg(e.target.value)}
            placeholder="com.example.app"
            className="w-full rounded border border-line bg-page px-3 py-1.5 text-sm font-mono"
          />
        </label>
        <label className="space-y-1">
          <span className="block text-sm font-medium">Activity (optional)</span>
          <input
            type="text"
            value={activity}
            onChange={(e) => setActivity(e.target.value)}
            placeholder=".MainActivity"
            className="w-full rounded border border-line bg-page px-3 py-1.5 text-sm font-mono"
          />
        </label>
      </div>

      <div className="flex flex-wrap gap-2">
        <button
          type="button"
          className={secondaryButtonClass}
          disabled={busy || !trimmedPkg}
          onClick={() =>
            void run(async () => {
              const res = await api.launchAndroidApp(sessionId, trimmedPkg, trimmedActivity)
              setMessage(res.message)
            })
          }
        >
          Launch
        </button>
        <button
          type="button"
          className={secondaryButtonClass}
          disabled={busy || !trimmedPkg}
          onClick={() =>
            void run(async () => {
              const res = await api.terminateAndroidApp(sessionId, trimmedPkg)
              setMessage(res.message)
            })
          }
        >
          Terminate
        </button>
        <button
          type="button"
          className={secondaryButtonClass}
          disabled={busy || !trimmedPkg}
          onClick={() =>
            void run(async () => {
              const info = await api.inspectAndroidApp(sessionId, trimmedPkg)
              setAppInfo(info)
              setMessage(info.installed ? `${info.packageName} is installed.` : `${info.packageName} is not installed.`)
            })
          }
        >
          Inspect
        </button>
        <button
          type="button"
          className={secondaryButtonClass}
          disabled={busy || !trimmedPkg}
          onClick={() =>
            void run(async () => {
              const res = await api.uninstallAndroidApp(sessionId, trimmedPkg)
              setAppInfo(null)
              setMessage(res.message)
            })
          }
        >
          Uninstall
        </button>
      </div>

      {error && <ErrorBox>{error}</ErrorBox>}
      {message && (
        <p role="status" className="text-sm text-ink-soft">
          {message}
        </p>
      )}
      {appInfo && (
        <dl className="grid grid-cols-[8rem_minmax(0,1fr)] gap-x-3 gap-y-1 border-t border-line pt-3 text-sm">
          <dt className="text-ink-soft">Installed</dt>
          <dd>{appInfo.installed ? 'Yes' : 'No'}</dd>
          {appInfo.versionName && (
            <>
              <dt className="text-ink-soft">Version</dt>
              <dd>
                {appInfo.versionName}
                {appInfo.versionCode ? ` (${appInfo.versionCode})` : ''}
              </dd>
            </>
          )}
        </dl>
      )}
    </div>
  )
}
