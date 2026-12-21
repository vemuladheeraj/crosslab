import { useState, type FormEvent } from 'react'
import { admin } from '../api/auth'
import { Empty, ErrorBox, PageHeader, Section, buttonClass, fieldClass, secondaryButtonClass } from '../components/ui'
import { useAuth } from '../lib/auth'
import { formatDateTime, formatRelative } from '../lib/format'
import { useAction, useResource } from '../lib/useResource'

const SCOPES: [scope: string, label: string][] = [
  ['sessions:view', 'See sessions and evidence'],
  ['sessions:create', 'Start sessions'],
  ['sessions:control', 'Control and stop own sessions'],
  ['runs:view', 'See test runs'],
  ['runs:write', 'Create and complete test runs'],
  ['nodes:view', 'See nodes and devices'],
  ['reservations:view', 'See reservations'],
  ['reservations:create', 'Reserve devices'],
]

export function ApiKeys() {
  const { can, me } = useAuth()
  const keys = useResource(admin.keys)
  const projects = useResource(admin.projects)
  const action = useAction()
  const [name, setName] = useState('')
  const [scopes, setScopes] = useState<string[]>(['sessions:view', 'sessions:create', 'sessions:control', 'runs:view', 'runs:write'])
  const [projectId, setProjectId] = useState('')
  const [days, setDays] = useState('90')
  const [created, setCreated] = useState<string>()
  const allowed = SCOPES.filter(([s]) => me?.permissions.includes(s))

  const create = (event: FormEvent) => {
    event.preventDefault()
    void action.run(async () => {
      const result = await admin.createKey({ name, scopes, projectId: projectId || null, expiresInDays: days ? Number(days) : null })
      setCreated(result.key)
      setName('')
    }, keys.reload)
  }

  return (
    <>
      <PageHeader title="API keys">
        Keys let CI jobs, the CLI and MCP agents use CrossLab. A key can do only what its scopes allow, and never more than your role.
      </PageHeader>
      {(keys.error || action.error) && <ErrorBox>{keys.error ?? action.error}</ErrorBox>}
      {created && (
        <div className="rounded border border-good px-4 py-3">
          <p className="font-medium">Copy the key now. It is not shown again.</p>
          <input className={`${fieldClass} mt-2 w-full font-mono`} readOnly value={created} onFocus={(e) => e.target.select()} />
          <button type="button" className="link mt-2" onClick={() => setCreated(undefined)}>
            I have stored it
          </button>
        </div>
      )}
      {keys.data?.length === 0 ? (
        <Empty title="No API keys" />
      ) : (
        <table className="data-table">
          <thead>
            <tr>
              <th>Key</th>
              <th className="hidden md:table-cell">Scopes</th>
              <th className="hidden sm:table-cell">Last used</th>
              <th className="hidden sm:table-cell">Expires</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            {keys.data?.map((k) => (
              <tr key={k.id} className={k.status === 'Active' ? undefined : 'text-ink-soft'}>
                <td className="w-full">
                  <div className="font-medium">{k.name}</div>
                  <div className="font-mono text-[0.8125rem] text-ink-soft">
                    {k.prefix}_…{k.status !== 'Active' && `, ${k.status.toLowerCase()}`}
                  </div>
                </td>
                <td className="hidden md:table-cell">{k.scopes.join(', ')}</td>
                <td className="hidden whitespace-nowrap sm:table-cell">{k.lastUsedAt ? formatRelative(k.lastUsedAt) : 'Never'}</td>
                <td className="hidden whitespace-nowrap sm:table-cell">{k.expiresAt ? formatDateTime(k.expiresAt) : 'Never'}</td>
                <td>
                  {k.status === 'Active' && (
                    <button
                      type="button"
                      className={secondaryButtonClass}
                      disabled={action.busy}
                      onClick={() => {
                        if (window.confirm(`Revoke ${k.name}? Anything using it stops working at once.`)) {
                          void action.run(() => admin.revokeKey(k.id), keys.reload)
                        }
                      }}
                    >
                      Revoke
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {can('apikeys:create') && (
        <Section title="New key">
          <form className="space-y-4" onSubmit={create}>
            <div className="flex flex-wrap items-end gap-3">
              <label className="space-y-1">
                <span className="block font-medium">Name</span>
                <input className={`${fieldClass} w-56`} required maxLength={100} placeholder="e.g. github-actions" value={name} onChange={(e) => setName(e.target.value)} />
              </label>
              <label className="space-y-1">
                <span className="block font-medium">Project</span>
                <select className={fieldClass} value={projectId} onChange={(e) => setProjectId(e.target.value)}>
                  <option value="">All my projects</option>
                  {projects.data?.filter((p) => !p.archivedAt).map((p) => (
                    <option key={p.id} value={p.id}>
                      {p.name}
                    </option>
                  ))}
                </select>
              </label>
              <label className="space-y-1">
                <span className="block font-medium">Expires after days</span>
                <input className={`${fieldClass} w-28`} type="number" min={1} max={3650} placeholder="Never" value={days} onChange={(e) => setDays(e.target.value)} />
              </label>
            </div>
            <fieldset className="space-y-1">
              <legend className="font-medium">Scopes</legend>
              {allowed.map(([scope, label]) => (
                <label key={scope} className="flex items-center gap-2">
                  <input
                    type="checkbox"
                    checked={scopes.includes(scope)}
                    onChange={(e) => setScopes(e.target.checked ? [...scopes, scope] : scopes.filter((s) => s !== scope))}
                  />
                  {label} <span className="font-mono text-[0.8125rem] text-ink-soft">{scope}</span>
                </label>
              ))}
            </fieldset>
            <button className={buttonClass} disabled={action.busy || scopes.length === 0}>
              Create key
            </button>
          </form>
        </Section>
      )}
    </>
  )
}
