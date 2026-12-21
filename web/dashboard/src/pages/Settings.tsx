import { useEffect, useState, type FormEvent } from 'react'
import { admin, auth } from '../api/auth'
import { api } from '../api/client'
import { ErrorBox, Facts, PageHeader, Section, buttonClass, fieldClass, secondaryButtonClass } from '../components/ui'
import { useAuth } from '../lib/auth'
import { formatDateTime, formatRelative } from '../lib/format'
import { useAction, useResource } from '../lib/useResource'

export function Settings() {
  const { can } = useAuth()
  return (
    <>
      <PageHeader title="Settings" />
      {can('organization:manage') && <OrganizationSettings />}
      <Profile />
      <SignIns />
    </>
  )
}

function OrganizationSettings() {
  const organization = useResource(admin.organization)
  const environments = useResource(api.environments)
  const action = useAction()
  const [form, setForm] = useState({ name: '', maxConcurrentSessions: '', retentionDays: '', warmPool: [] as string[] })
  const [saved, setSaved] = useState(false)

  useEffect(() => {
    const o = organization.data
    if (o) setForm({ name: o.name, maxConcurrentSessions: o.maxConcurrentSessions?.toString() ?? '', retentionDays: o.retentionDays?.toString() ?? '', warmPool: o.warmPool })
  }, [organization.data])

  const save = (event: FormEvent) => {
    event.preventDefault()
    setSaved(false)
    void action.run(
      () =>
        admin.updateOrganization({
          name: form.name,
          maxConcurrentSessions: form.maxConcurrentSessions ? Number(form.maxConcurrentSessions) : null,
          retentionDays: form.retentionDays ? Number(form.retentionDays) : null,
          warmPool: form.warmPool,
        }),
      () => setSaved(true),
    )
  }

  const browsers = environments.data?.filter((e) => e.engine !== 'Android') ?? []

  return (
    <Section title="Organization">
      {(organization.error || action.error) && <ErrorBox>{organization.error ?? action.error}</ErrorBox>}
      <form className="max-w-xl space-y-4" onSubmit={save}>
        <label className="block space-y-1">
          <span className="font-medium">Name</span>
          <input className={`${fieldClass} w-full`} required maxLength={100} value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />
        </label>
        <div className="flex flex-wrap gap-4">
          <label className="space-y-1">
            <span className="block font-medium">Concurrent sessions</span>
            <input className={`${fieldClass} w-32`} type="number" min={1} max={10000} placeholder="No limit" value={form.maxConcurrentSessions} onChange={(e) => setForm({ ...form, maxConcurrentSessions: e.target.value })} />
          </label>
          <label className="space-y-1">
            <span className="block font-medium">Keep evidence for days</span>
            <input className={`${fieldClass} w-32`} type="number" min={1} max={3650} placeholder="Server default" value={form.retentionDays} onChange={(e) => setForm({ ...form, retentionDays: e.target.value })} />
          </label>
        </div>
        <fieldset className="space-y-1">
          <legend className="font-medium">Warm browsers</legend>
          <p className="text-ink-soft">One idle browser of each chosen kind is kept ready, so tests start faster. Each holds CPU and memory on a node.</p>
          {browsers.map((e) => (
            <label key={e.id} className="mr-4 inline-flex items-center gap-2">
              <input
                type="checkbox"
                checked={form.warmPool.includes(e.id)}
                onChange={(ev) => setForm({ ...form, warmPool: ev.target.checked ? [...form.warmPool, e.id] : form.warmPool.filter((w) => w !== e.id) })}
              />
              {e.displayName}
            </label>
          ))}
        </fieldset>
        <div className="flex items-center gap-3">
          <button className={buttonClass} disabled={action.busy}>
            Save
          </button>
          {saved && <span role="status">Saved.</span>}
        </div>
      </form>
    </Section>
  )
}

function Profile() {
  const { me, status, reload } = useAuth()
  const action = useAction()
  const [name, setName] = useState(me?.user.displayName ?? '')
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [message, setMessage] = useState<string>()

  return (
    <Section title="Your account">
      {action.error && <ErrorBox>{action.error}</ErrorBox>}
      {message && <p role="status">{message}</p>}
      {me && (
        <Facts
          items={[
            ['Email', me.user.email],
            ['Role', me.role ?? '–'],
            ['Member since', formatDateTime(me.user.createdAt)],
            ...(me.user.isPlatformAdmin ? ([['Installation', 'Administrator']] as [string, string][]) : []),
          ]}
        />
      )}
      <form
        className="flex flex-wrap items-end gap-3"
        onSubmit={(e) => {
          e.preventDefault()
          void action.run(() => auth.updateProfile(name), () => {
            setMessage('Name saved.')
            void reload()
          })
        }}
      >
        <label className="space-y-1">
          <span className="block font-medium">Name</span>
          <input className={`${fieldClass} w-64`} required maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
        </label>
        <button className={secondaryButtonClass} disabled={action.busy}>
          Save name
        </button>
      </form>
      <form
        className="flex flex-wrap items-end gap-3"
        onSubmit={(e) => {
          e.preventDefault()
          void action.run(() => auth.changePassword(current, next), () => {
            setCurrent('')
            setNext('')
            setMessage('Password changed. Your other sign-ins have ended.')
          })
        }}
      >
        <label className="space-y-1">
          <span className="block font-medium">Current password</span>
          <input className={`${fieldClass} w-56`} type="password" required autoComplete="current-password" value={current} onChange={(e) => setCurrent(e.target.value)} />
        </label>
        <label className="space-y-1">
          <span className="block font-medium">New password</span>
          <input className={`${fieldClass} w-56`} type="password" required minLength={status?.minPasswordLength ?? 12} autoComplete="new-password" value={next} onChange={(e) => setNext(e.target.value)} />
        </label>
        <button className={secondaryButtonClass} disabled={action.busy}>
          Change password
        </button>
      </form>
    </Section>
  )
}

function SignIns() {
  const signIns = useResource(auth.signIns)
  const action = useAction()
  return (
    <Section title="Where you are signed in">
      {(signIns.error || action.error) && <ErrorBox>{signIns.error ?? action.error}</ErrorBox>}
      <ul className="divide-y divide-line border-y border-line">
        {signIns.data?.map((s) => (
          <li key={s.id} className="flex flex-wrap items-center justify-between gap-3 py-2">
            <span>
              {s.client ?? 'Unknown client'}
              {s.ipAddress && `, ${s.ipAddress}`}
              <span className="text-ink-soft">
                {' '}
                , last used {formatRelative(s.lastUsedAt)}
                {s.isCurrent && ' (this browser)'}
              </span>
            </span>
            {!s.isCurrent && (
              <button type="button" className={secondaryButtonClass} disabled={action.busy} onClick={() => void action.run(() => auth.endSignIn(s.id), signIns.reload)}>
                Sign out
              </button>
            )}
          </li>
        ))}
      </ul>
    </Section>
  )
}

/** The organizations the person belongs to, and a new one. */
export function Organizations() {
  const { me, switchOrganization } = useAuth()
  const action = useAction()
  const [name, setName] = useState('')
  return (
    <>
      <PageHeader title="Organizations">Everything in CrossLab belongs to one organization. Members of several switch between them here or in the menu.</PageHeader>
      {action.error && <ErrorBox>{action.error}</ErrorBox>}
      <table className="data-table">
        <thead>
          <tr>
            <th>Organization</th>
            <th>Your role</th>
            <th>Actions</th>
          </tr>
        </thead>
        <tbody>
          {me?.organizations.map((o) => (
            <tr key={o.organizationId}>
              <td className="w-full font-medium">{o.name}</td>
              <td>{o.role}</td>
              <td>
                {o.organizationId === me.organizationId ? (
                  <span className="text-ink-soft">Current</span>
                ) : (
                  <button type="button" className={secondaryButtonClass} onClick={() => void switchOrganization(o.organizationId)}>
                    Switch
                  </button>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {me && (
        <Section title="New organization">
          <form
            className="flex flex-wrap items-end gap-3"
            onSubmit={(e) => {
              e.preventDefault()
              void action.run(async () => {
                const created = await admin.createOrganization(name)
                setName('')
                await switchOrganization(created.id)
              })
            }}
          >
            <label className="space-y-1">
              <span className="block font-medium">Name</span>
              <input className={`${fieldClass} w-64`} required maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
            </label>
            <button className={buttonClass} disabled={action.busy}>
              Create
            </button>
          </form>
        </Section>
      )}
    </>
  )
}
