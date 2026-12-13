import { useState, type FormEvent } from 'react'
import { api } from '../api/client'
import type { CreateSessionResponse, EnvironmentDto, SessionMode } from '../api/types'
import { Empty, ErrorBox, Polled, Section, buttonClass, cardClass } from '../components/ui'
import { usePolling } from '../lib/usePolling'

const fieldClass = 'mt-1 block w-full rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-sm'

type OnCreated = (created: CreateSessionResponse) => void

export function NewSession({ environmentId, onCreated }: { environmentId?: string; onCreated: OnCreated }) {
  const environments = usePolling(api.environments, 5000)

  return (
    <Section title="New session">
      <Polled state={environments}>
        {(data) => {
          const available = data.filter((e) => e.available)
          return available.length === 0 ? (
            <Empty title="No browser is available">Start a node agent with access to Docker, then try again.</Empty>
          ) : (
            <Form environments={available} initial={environmentId} onCreated={onCreated} />
          )
        }}
      </Polled>
    </Section>
  )
}

function Form({ environments, initial, onCreated }: { environments: EnvironmentDto[]; initial?: string; onCreated: OnCreated }) {
  const [selected, setSelected] = useState(initial)
  const [mode, setMode] = useState<SessionMode>('Manual')
  const [timeout, setTimeoutMinutes] = useState(30)
  const [cpu, setCpu] = useState('')
  const [memory, setMemory] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()
  const environment = environments.find((e) => e.id === selected) ?? environments[0]!

  const submit = (event: FormEvent) => {
    event.preventDefault()
    setBusy(true)
    setError(undefined)
    api
      .createSession({
        environmentId: environment.id,
        mode,
        timeoutMinutes: timeout,
        cpu: cpu ? Number(cpu) : undefined,
        memoryMb: memory ? Number(memory) : undefined,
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
        Browser and version
        <select className={fieldClass} value={environment.id} onChange={(e) => setSelected(e.target.value)}>
          {environments.map((e) => (
            <option key={e.id} value={e.id}>
              {e.displayName} — version {e.browserVersion}
            </option>
          ))}
        </select>
      </label>
      <label className="block text-sm font-medium">
        Mode
        <select className={fieldClass} value={mode} onChange={(e) => setMode(e.target.value as SessionMode)}>
          <option value="Manual">Manual — use the browser here</option>
          <option value="Automated">Automated — connect a Selenium test</option>
        </select>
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
            min={0.5}
            max={8}
            step={0.5}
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
