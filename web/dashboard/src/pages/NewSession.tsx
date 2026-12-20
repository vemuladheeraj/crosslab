import { useState, type FormEvent } from 'react'
import { api } from '../api/client'
import type { CreateSessionResponse, EnvironmentDto, SessionMode, TestRunDto } from '../api/types'
import { Empty, ErrorBox, Polled, Section, buttonClass, cardClass } from '../components/ui'
import { androidEnvironment, listAndroidAvds } from '../lib/android'
import { usePolling } from '../lib/usePolling'

const fieldClass = 'mt-1 block w-full rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-sm'

type OnCreated = (created: CreateSessionResponse) => void

export function NewSession({ environmentId, onCreated }: { environmentId?: string; onCreated: OnCreated }) {
  const environments = usePolling(api.environments, 5000)
  const runs = usePolling(api.runs, 10_000)
  const nodes = usePolling(api.nodes, 5000)
  const avds = listAndroidAvds(nodes.data ?? [])

  return (
    <Section title="New session">
      <Polled state={environments}>
        {(data) => {
          const available = [...data.filter((e) => e.available), ...(avds.length > 0 ? [androidEnvironment] : [])]
          return available.length === 0 ? (
            <Empty title="No browser or emulator is available">
              Start a node agent with access to Docker, or one with the Android SDK and a CrossLab AVD, then try again.
            </Empty>
          ) : (
            <Form environments={available} avds={avds} runs={runs.data ?? []} initial={environmentId} onCreated={onCreated} />
          )
        }}
      </Polled>
    </Section>
  )
}

function Form({
  environments,
  avds,
  runs,
  initial,
  onCreated,
}: {
  environments: EnvironmentDto[]
  avds: string[]
  runs: TestRunDto[]
  initial?: string
  onCreated: OnCreated
}) {
  const [selected, setSelected] = useState(initial)
  const [selectedAvd, setSelectedAvd] = useState('')
  const [mode, setMode] = useState<SessionMode>('Manual')
  const [timeout, setTimeoutMinutes] = useState(30)
  const [cpu, setCpu] = useState('')
  const [memory, setMemory] = useState('')
  const [recordVideo, setRecordVideo] = useState(false)
  const [testRunId, setTestRunId] = useState('')
  const [testName, setTestName] = useState('')
  const [tags, setTags] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()
  const environment = environments.find((e) => e.id === selected) ?? environments[0]!
  const isPlaywright = environment.engine === 'Playwright'
  const isAndroid = environment.engine === 'Android'
  const isSelenium = !isPlaywright && !isAndroid
  const avd = avds.includes(selectedAvd) ? selectedAvd : avds[0]
  const effectiveMode: SessionMode = isSelenium ? mode : 'Automated'

  const submit = (event: FormEvent) => {
    event.preventDefault()
    setBusy(true)
    setError(undefined)
    const parsedTags = tags
      .split(',')
      .map((t) => t.trim())
      .filter(Boolean)
    api
      .createSession({
        environmentId: environment.id,
        mode: effectiveMode,
        timeoutMinutes: timeout,
        cpu: cpu ? Number(cpu) : undefined,
        memoryMb: memory ? Number(memory) : undefined,
        recordVideo: isSelenium && recordVideo,
        testRunId: testRunId || undefined,
        testName: testName.trim() || undefined,
        tags: parsedTags.length > 0 ? parsedTags : undefined,
        avdName: isAndroid ? avd : undefined,
      })
      .then(onCreated)
      .catch((e: Error) => {
        setError(e.message)
        setBusy(false)
      })
  }

  return (
    <form onSubmit={submit} className={`max-w-xl space-y-4 p-4 ${cardClass}`}>
      {error && <ErrorBox>{error}</ErrorBox>}
      <label className="block text-sm font-medium">
        Browser or device
        <select className={fieldClass} value={environment.id} onChange={(e) => setSelected(e.target.value)}>
          {environments.map((e) => (
            <option key={e.id} value={e.id}>
              {e.engine === 'Android' ? e.displayName : `${e.displayName} (${e.engine}) — version ${e.browserVersion}`}
            </option>
          ))}
        </select>
      </label>
      {isAndroid && (
        <label className="block text-sm font-medium">
          Android virtual device
          <select className={fieldClass} value={avd} onChange={(e) => setSelectedAvd(e.target.value)}>
            {avds.map((name) => (
              <option key={name} value={name}>
                {name}
              </option>
            ))}
          </select>
        </label>
      )}
      <label className="block text-sm font-medium">
        Mode
        <select
          className={fieldClass}
          value={effectiveMode}
          disabled={!isSelenium}
          onChange={(e) => setMode(e.target.value as SessionMode)}
        >
          {isSelenium && <option value="Manual">Manual — use the browser here</option>}
          <option value="Automated">
            {isAndroid
              ? 'Automated — emulator only, no remote access yet'
              : isPlaywright
                ? 'Automated — connect a Playwright client'
                : 'Automated — connect a Selenium test'}
          </option>
        </select>
      </label>
      {isSelenium && (
        <label className="flex items-center gap-2 text-sm font-medium">
          <input
            type="checkbox"
            checked={recordVideo}
            onChange={(e) => setRecordVideo(e.target.checked)}
            className="size-4 rounded border-slate-300"
          />
          Record session video (MP4)
        </label>
      )}
      <div className="grid grid-cols-2 gap-3">
        <label className="block text-sm font-medium">
          Test name (optional)
          <input
            className={fieldClass}
            type="text"
            maxLength={256}
            placeholder="Checkout flow"
            value={testName}
            onChange={(e) => setTestName(e.target.value)}
          />
        </label>
        <label className="block text-sm font-medium">
          Test run (optional)
          <select className={fieldClass} value={testRunId} onChange={(e) => setTestRunId(e.target.value)}>
            <option value="">None</option>
            {runs.map((r) => (
              <option key={r.id} value={r.id}>
                {r.name} ({r.status})
              </option>
            ))}
          </select>
        </label>
      </div>
      <label className="block text-sm font-medium">
        Tags (optional, comma-separated)
        <input
          className={fieldClass}
          type="text"
          placeholder="smoke, checkout"
          value={tags}
          onChange={(e) => setTags(e.target.value)}
        />
      </label>
      <label className="block text-sm font-medium">
        Timeout (minutes)
        <input
          className={fieldClass}
          type="number"
          min={1}
          max={240}
          required
          value={timeout}
          onChange={(e) => setTimeoutMinutes(Number(e.target.value))}
        />
      </label>
      <div className="grid grid-cols-2 gap-3">
        <label className="block text-sm font-medium">
          CPU limit
          <input
            className={fieldClass}
            type="number"
            min={isAndroid ? 1 : 0.5}
            max={8}
            step={isAndroid ? 1 : 0.5}
            placeholder={String(environment.cpu)}
            value={cpu}
            onChange={(e) => setCpu(e.target.value)}
          />
        </label>
        <label className="block text-sm font-medium">
          Memory (MB)
          <input
            className={fieldClass}
            type="number"
            min={1024}
            max={16384}
            step={256}
            placeholder={String(environment.memoryMb)}
            value={memory}
            onChange={(e) => setMemory(e.target.value)}
          />
        </label>
      </div>
      <button type="submit" className={buttonClass} disabled={busy}>
        {busy ? 'Creating…' : 'Create session'}
      </button>
    </form>
  )
}
