import { useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { auth } from '../api/auth'
import type { InvitationPreviewDto } from '../api/types'
import { ErrorBox, buttonClass, fieldClass } from '../components/ui'
import { useAuth } from '../lib/auth'

type Mode = { kind: 'login' } | { kind: 'forgot' } | { kind: 'reset'; token: string } | { kind: 'invite'; token: string }

/** Reads a token-carrying link from the address, then removes it so it is not left in history. */
function modeFromHash(): Mode {
  const [page, token] = window.location.hash.replace(/^#\/?/, '').split('/')
  if ((page === 'invite' || page === 'reset') && token) return { kind: page, token: decodeURIComponent(token) }
  return { kind: 'login' }
}

export function SignIn() {
  const { status, reload } = useAuth()
  const [mode, setMode] = useState<Mode>(modeFromHash)

  useEffect(() => {
    document.title = 'Sign in - CrossLab'
  }, [])

  const done = async () => {
    window.location.hash = '#/'
    await reload()
  }

  return (
    <main className="mx-auto flex min-h-screen w-full max-w-sm flex-col justify-center gap-8 px-4 py-10">
      <div className="flex items-center gap-2.5 text-lg font-semibold">
        <img src="/logo.png" alt="" className="size-10" />
        CrossLab
      </div>
      {status?.setupRequired ? (
        <Setup minLength={status.minPasswordLength} onDone={done} />
      ) : mode.kind === 'invite' ? (
        <Invitation token={mode.token} minLength={status?.minPasswordLength ?? 12} onDone={done} />
      ) : mode.kind === 'reset' ? (
        <Reset token={mode.token} minLength={status?.minPasswordLength ?? 12} onDone={() => setMode({ kind: 'login' })} />
      ) : mode.kind === 'forgot' ? (
        <Forgot onBack={() => setMode({ kind: 'login' })} />
      ) : (
        <Login onDone={done} onForgot={() => setMode({ kind: 'forgot' })} />
      )}
    </main>
  )
}

function useSubmit(action: () => Promise<void>) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()
  const submit = (event: FormEvent) => {
    event.preventDefault()
    setBusy(true)
    setError(undefined)
    action()
      .catch((e: Error) => setError(e.message))
      .finally(() => setBusy(false))
  }
  return { busy, error, submit }
}

function Form({ title, intro, error, children, onSubmit }: {
  title: string
  intro?: ReactNode
  error?: string
  children: ReactNode
  onSubmit: (event: FormEvent) => void
}) {
  return (
    <form className="space-y-4" onSubmit={onSubmit}>
      <div>
        <h1 className="text-2xl font-semibold tracking-tight">{title}</h1>
        {intro && <div className="mt-1 text-ink-soft">{intro}</div>}
      </div>
      {error && <ErrorBox>{error}</ErrorBox>}
      {children}
    </form>
  )
}

function Field({ label, children, hint }: { label: string; children: ReactNode; hint?: string }) {
  return (
    <label className="block space-y-1">
      <span className="font-medium">{label}</span>
      {children}
      {hint && <span className="block text-[0.8125rem] text-ink-soft">{hint}</span>}
    </label>
  )
}

function Login({ onDone, onForgot }: { onDone: () => Promise<void>; onForgot: () => void }) {
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const { busy, error, submit } = useSubmit(async () => {
    await auth.login(email, password)
    await onDone()
  })
  return (
    <Form title="Sign in" error={error} onSubmit={submit}>
      <Field label="Email">
        <input className={`${fieldClass} w-full`} type="email" autoComplete="username" required value={email} onChange={(e) => setEmail(e.target.value)} />
      </Field>
      <Field label="Password">
        <input className={`${fieldClass} w-full`} type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} />
      </Field>
      <div className="flex items-center justify-between gap-3">
        <button className={buttonClass} disabled={busy}>
          {busy ? 'Signing in…' : 'Sign in'}
        </button>
        <button type="button" className="link" onClick={onForgot}>
          Forgot password
        </button>
      </div>
      <p className="text-ink-soft">New here? Ask an administrator of your organization for an invitation.</p>
    </Form>
  )
}

function Setup({ minLength, onDone }: { minLength: number; onDone: () => Promise<void> }) {
  const [form, setForm] = useState({ email: '', displayName: '', password: '', setupToken: '', organizationName: '' })
  const set = (key: keyof typeof form) => (e: { target: { value: string } }) => setForm({ ...form, [key]: e.target.value })
  const { busy, error, submit } = useSubmit(async () => {
    await auth.register({ ...form, organizationName: form.organizationName || undefined })
    await onDone()
  })
  return (
    <Form
      title="Create the first account"
      intro="This account administers the installation. The setup token is in the API's log, or in the file your administrator configured."
      error={error}
      onSubmit={submit}
    >
      <Field label="Setup token">
        <input className={`${fieldClass} w-full font-mono`} required autoComplete="off" value={form.setupToken} onChange={set('setupToken')} />
      </Field>
      <Field label="Your name">
        <input className={`${fieldClass} w-full`} required autoComplete="name" value={form.displayName} onChange={set('displayName')} />
      </Field>
      <Field label="Email">
        <input className={`${fieldClass} w-full`} type="email" required autoComplete="username" value={form.email} onChange={set('email')} />
      </Field>
      <Field label="Password" hint={`At least ${minLength} characters.`}>
        <input className={`${fieldClass} w-full`} type="password" required minLength={minLength} autoComplete="new-password" value={form.password} onChange={set('password')} />
      </Field>
      <Field label="Organization name" hint="Optional. You can rename it later.">
        <input className={`${fieldClass} w-full`} value={form.organizationName} onChange={set('organizationName')} />
      </Field>
      <button className={buttonClass} disabled={busy}>
        {busy ? 'Creating…' : 'Create account'}
      </button>
    </Form>
  )
}

function Invitation({ token, minLength, onDone }: { token: string; minLength: number; onDone: () => Promise<void> }) {
  const [preview, setPreview] = useState<InvitationPreviewDto>()
  const [loadError, setLoadError] = useState<string>()
  const [displayName, setDisplayName] = useState('')
  const [password, setPassword] = useState('')

  useEffect(() => {
    auth.previewInvitation(token).then(setPreview, (e: Error) => setLoadError(e.message))
  }, [token])

  const { busy, error, submit } = useSubmit(async () => {
    if (preview?.hasAccount) {
      await auth.login(preview.email, password)
      await auth.acceptInvitation(token)
    } else {
      await auth.register({ email: preview!.email, password, displayName, invitationToken: token })
    }
    await onDone()
  })

  if (loadError) return <ErrorBox>This invitation cannot be used: {loadError}</ErrorBox>
  if (!preview) return <p className="text-ink-soft">Checking the invitation…</p>
  return (
    <Form
      title={`Join ${preview.organizationName}`}
      intro={`As ${preview.role.toLowerCase()}, with ${preview.email}.`}
      error={error}
      onSubmit={submit}
    >
      {!preview.hasAccount && (
        <Field label="Your name">
          <input className={`${fieldClass} w-full`} required autoComplete="name" value={displayName} onChange={(e) => setDisplayName(e.target.value)} />
        </Field>
      )}
      <Field
        label={preview.hasAccount ? 'Your password' : 'Choose a password'}
        hint={preview.hasAccount ? 'You already have an account; sign in to accept.' : `At least ${minLength} characters.`}
      >
        <input
          className={`${fieldClass} w-full`}
          type="password"
          required
          minLength={preview.hasAccount ? undefined : minLength}
          autoComplete={preview.hasAccount ? 'current-password' : 'new-password'}
          value={password}
          onChange={(e) => setPassword(e.target.value)}
        />
      </Field>
      <button className={buttonClass} disabled={busy}>
        {busy ? 'Joining…' : 'Accept invitation'}
      </button>
    </Form>
  )
}

function Forgot({ onBack }: { onBack: () => void }) {
  const [email, setEmail] = useState('')
  const [sent, setSent] = useState(false)
  const { busy, error, submit } = useSubmit(async () => {
    await auth.forgotPassword(email)
    setSent(true)
  })
  return (
    <Form title="Reset your password" error={error} onSubmit={submit}>
      {sent ? (
        <p>If an account uses that address and mail is configured, a reset link is on its way. Otherwise ask an administrator for a link.</p>
      ) : (
        <>
          <Field label="Email">
            <input className={`${fieldClass} w-full`} type="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
          </Field>
          <button className={buttonClass} disabled={busy}>
            Send reset link
          </button>
        </>
      )}
      <button type="button" className="link block" onClick={onBack}>
        Back to sign in
      </button>
    </Form>
  )
}

function Reset({ token, minLength, onDone }: { token: string; minLength: number; onDone: () => void }) {
  const [password, setPassword] = useState('')
  const [finished, setFinished] = useState(false)
  const { busy, error, submit } = useSubmit(async () => {
    await auth.resetPassword(token, password)
    setFinished(true)
  })
  return (
    <Form title="Choose a new password" intro={finished ? 'Your password is changed. Every other sign-in has ended.' : undefined} error={error} onSubmit={submit}>
      {finished ? (
        <button
          type="button"
          className={buttonClass}
          onClick={() => {
            window.location.hash = '#/'
            onDone()
          }}
        >
          Sign in
        </button>
      ) : (
        <>
          <Field label="New password" hint={`At least ${minLength} characters.`}>
            <input className={`${fieldClass} w-full`} type="password" required minLength={minLength} autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} />
          </Field>
          <button className={buttonClass} disabled={busy}>
            Save password
          </button>
        </>
      )}
    </Form>
  )
}
