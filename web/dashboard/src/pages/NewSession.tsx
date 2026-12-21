import { useState, type FormEvent, type ReactNode } from 'react'
import { api } from '../api/client'
import type { CreateSessionResponse, EnvironmentDto, SessionMode, TestRunDto } from '../api/types'
import { Empty, ErrorBox, PageHeader, Polled, buttonClass, fieldClass, secondaryButtonClass } from '../components/ui'
import { androidEnvironment, listAndroidAvds } from '../lib/android'
import { formatMemory } from '../lib/format'
import { parseSettings } from '../lib/templates'
import { useAuth } from '../lib/auth'
import { usePolling } from '../lib/usePolling'

type OnCreated = (created: CreateSessionResponse) => void

export function NewSession({ environmentId, onCreated }: { environmentId?: string; onCreated: OnCreated }) {
  const { can } = useAuth()
  const environments = usePolling(api.environments, 5000)
  const runs = usePolling(api.runs, 10_000)
  const nodes = usePolling(api.nodes, 5000)
  const avds = listAndroidAvds(nodes.data ?? [])

  return (
    <>
      <PageHeader title="New session" back={{ href: '#/sessions', label: 'All sessions' }} />
      <Polled state={environments}>
        {(data) => {
          const available = [...data.filter((e) => e.available), ...(avds.length > 0 ? [androidEnvironment] : [])]
          return !can('sessions:create') ? (
            <Empty title="You cannot start sessions">Your role only lets you look at them. An administrator can change it.</Empty>
          ) : available.length === 0 ? (
            <Empty title="No browser or emulator is available">
              Start a node agent with access to Docker, or one with the Android SDK and a CrossLab AVD, then try again.
            </Empty>
          ) : (
            <Form environments={available} avds={avds} runs={runs.data ?? []} initial={environmentId} onCreated={onCreated} />
          )
        }}
      </Polled>
    </>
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
  const [screen, setScreen] = useState('')
  const [locale, setLocale] = useState('')
  const [timeZone, setTimeZone] = useState('')
  const [templateName, setTemplateName] = useState('')
  const [saved, setSaved] = useState<string>()
  const { can } = useAuth()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()
  const environment = environments.find((e) => e.id === selected) ?? environments[0]!
  const isPlaywright = environment.engine === 'Playwright'
  const isAndroid = environment.engine === 'Android'
  const isSelenium = !isPlaywright && !isAndroid
  const avd = avds.includes(selectedAvd) ? selectedAvd : avds[0]
  const effectiveMode: SessionMode = isSelenium ? mode : 'Automated'

  const canSetLocale = isSelenium && environment.browser !== 'firefox'
  const setup = () => ({
    environmentId: environment.id,
    mode: effectiveMode,
    timeoutMinutes: timeout,
    cpu: cpu ? Number(cpu) : undefined,
    memoryMb: memory ? Number(memory) : undefined,
    recordVideo: isSelenium && recordVideo,
    avdName: isAndroid ? avd : undefined,
    settings: isAndroid ? undefined : parseSettings(isSelenium ? screen : '', canSetLocale ? locale : '', timeZone),
  })

  const saveTemplate = async () => {
    setBusy(true)
    setError(undefined)
    setSaved(undefined)
    try {
      const template = await api.saveTemplate(templateName.trim(), setup())
      setSaved(`Saved as ${template.name}, version ${template.version}.`)
    } catch (e) {
      setError((e as Error).message)
    } finally {
      setBusy(false)
    }
  }

  const submit = (event: FormEvent) => {
    event.preventDefault()
    setBusy(true)
    setError(undefined)
    const parsedTags = tags
      .split(',')
      .map((t) => t.trim())
      .filter(Boolean)
    Promise.resolve()
      .then(() =>
        api.createSession({
          ...setup(),
          testRunId: testRunId || undefined,
          testName: testName.trim() || undefined,
          tags: parsedTags.length > 0 ? parsedTags : undefined,
        }),
      )
      .then(onCreated)
      .catch((e: Error) => {
        setError(e.message)
        setBusy(false)
      })
  }

  return (
    <form onSubmit={submit} className="max-w-4xl divide-y divide-line border-y border-line">
      <Group title="Browser or device" hint="Only what your online nodes can run now.">
        <fieldset className="divide-y divide-line rounded border border-line-strong">
          <legend className="sr-only">Browser or device</legend>
          {environments.map((e) => (
            <label key={e.id} className="flex cursor-pointer items-baseline gap-3 px-3 py-2.5 has-checked:bg-raised">
              <input
                type="radio"
                name="environment"
                className="translate-y-0.5 accent-ink"
                checked={e.id === environment.id}
                onChange={() => setSelected(e.id)}
              />
              <span className="min-w-0 flex-1">
                <span className="font-medium">{e.displayName}</span> <span className="text-ink-soft">{e.browserVersion}</span>
              </span>
              <span className="text-ink-soft">{e.engine}</span>
            </label>
          ))}
        </fieldset>
        {isAndroid && (
          <Field label="Virtual device">
            <select className={fieldClass} value={avd} onChange={(e) => setSelectedAvd(e.target.value)}>
              {avds.map((name) => (
                <option key={name} value={name}>
                  {name}
                </option>
              ))}
            </select>
          </Field>
        )}
      </Group>

      <Group title="How you will use it">
        {isSelenium ? (
          <>
            <fieldset className="space-y-3">
              <legend className="sr-only">Mode</legend>
              <Choice type="radio" checked={mode === 'Manual'} onChange={() => setMode('Manual')} title="Manual">
                Use the browser here, in a live view.
              </Choice>
              <Choice type="radio" checked={mode === 'Automated'} onChange={() => setMode('Automated')} title="Automated">
                Connect a Selenium test with the WebDriver URL you get next.
              </Choice>
            </fieldset>
            <Choice type="checkbox" checked={recordVideo} onChange={setRecordVideo} title="Record video">
              Watch or download it when the session ends.
            </Choice>
          </>
        ) : (
          <p>
            {isAndroid
              ? 'Use the device here in a live view, or connect an Appium test with the URL you get next.'
              : 'Automated only. Connect a Playwright client with the endpoint you get next.'}
          </p>
        )}
        <Field label="Stop after (minutes)">
          <input
            className={`${fieldClass} max-w-32`}
            type="number"
            min={1}
            max={240}
            required
            value={timeout}
            onChange={(e) => setTimeoutMinutes(Number(e.target.value))}
          />
        </Field>
      </Group>

      <Group title="Labels" hint="Optional. They make the session easier to find later.">
        <Field label="Test name">
          <input
            className={fieldClass}
            type="text"
            maxLength={256}
            placeholder="Checkout flow"
            value={testName}
            onChange={(e) => setTestName(e.target.value)}
          />
        </Field>
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Test run">
            <select className={fieldClass} value={testRunId} onChange={(e) => setTestRunId(e.target.value)}>
              <option value="">None</option>
              {runs.map((r) => (
                <option key={r.id} value={r.id}>
                  {r.name} ({r.status.toLowerCase()})
                </option>
              ))}
            </select>
          </Field>
          <Field label="Tags, separated by commas">
            <input className={fieldClass} type="text" placeholder="smoke, checkout" value={tags} onChange={(e) => setTags(e.target.value)} />
          </Field>
        </div>
      </Group>

      <Group
        title="Size"
        hint={`Leave empty for the default: ${environment.cpu} CPUs and ${formatMemory(environment.memoryMb)}.`}
      >
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="CPUs">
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
          </Field>
          <Field label="Memory (MB)">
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
          </Field>
        </div>
      </Group>

      {!isAndroid && (
        <Group title="Settings" hint="Optional. Leave empty for the browser's defaults.">
          <div className="grid gap-4 sm:grid-cols-2">
            {isSelenium && (
              <Field label="Screen size">
                <input className={fieldClass} placeholder="1920x1080" value={screen} onChange={(e) => setScreen(e.target.value)} />
              </Field>
            )}
            <Field label="Time zone">
              <input className={fieldClass} placeholder="Europe/Berlin" value={timeZone} onChange={(e) => setTimeZone(e.target.value)} />
            </Field>
            {canSetLocale && (
              <Field label="Language, for automated sessions">
                <input className={fieldClass} placeholder="de-DE" value={locale} onChange={(e) => setLocale(e.target.value)} />
              </Field>
            )}
          </div>
        </Group>
      )}

      {can('templates:manage') && (
        <Group title="Save as a template" hint="Optional. Tests can then start this setup by its name.">
          <div className="flex flex-wrap items-end gap-3">
            <Field label="Template name">
              <input className={fieldClass} placeholder="checkout-chrome" maxLength={64} value={templateName} onChange={(e) => setTemplateName(e.target.value)} />
            </Field>
            <button type="button" className={secondaryButtonClass} disabled={busy || !templateName.trim()} onClick={() => void saveTemplate()}>
              Save template
            </button>
          </div>
          {saved && (
            <p role="status">
              {saved}{' '}
              <a className="link" href="#/templates">
                All templates
              </a>
            </p>
          )}
        </Group>
      )}

      <div className="space-y-4 py-6 md:pl-[17rem]">
        {error && <ErrorBox>{error}</ErrorBox>}
        <div className="flex gap-2">
          <button type="submit" className={buttonClass} disabled={busy}>
            {busy ? 'Creating…' : 'Create session'}
          </button>
          <a className={secondaryButtonClass} href="#/sessions">
            Cancel
          </a>
        </div>
      </div>
    </form>
  )
}

function Group({ title, hint, children }: { title: string; hint?: string; children: ReactNode }) {
  return (
    <section className="grid gap-x-8 gap-y-4 py-6 md:grid-cols-[15rem_minmax(0,1fr)]">
      <div>
        <h2 className="text-base font-semibold">{title}</h2>
        {hint && <p className="mt-1 text-ink-soft">{hint}</p>}
      </div>
      <div className="min-w-0 space-y-5">{children}</div>
    </section>
  )
}

function Field({ label, children }: { label: string; children: ReactNode }) {
  return (
    <label className="block space-y-1.5">
      <span className="font-medium">{label}</span>
      {children}
    </label>
  )
}

function Choice({
  type,
  checked,
  onChange,
  title,
  children,
}: {
  type: 'radio' | 'checkbox'
  checked: boolean
  onChange: (checked: boolean) => void
  title: string
  children: ReactNode
}) {
  return (
    <label className="flex cursor-pointer items-baseline gap-3">
      <input
        type={type}
        name={type === 'radio' ? 'mode' : undefined}
        className="translate-y-0.5 accent-ink"
        checked={checked}
        onChange={(e) => onChange(e.target.checked)}
      />
      <span>
        <span className="font-medium">{title}</span>
        <span className="block text-ink-soft">{children}</span>
      </span>
    </label>
  )
}
