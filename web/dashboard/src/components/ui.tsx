import { useEffect, type ReactNode } from 'react'
import type { PollState } from '../lib/usePolling'

export const buttonClass = 'btn btn-primary'
export const secondaryButtonClass = 'btn'
export const fieldClass = 'field'

/** Page title row. `title` also names the browser tab. */
export function PageHeader({
  title,
  back,
  status,
  children,
  actions,
}: {
  title: string
  back?: { href: string; label: string }
  status?: ReactNode
  children?: ReactNode
  actions?: ReactNode
}) {
  useEffect(() => {
    document.title = `${title} - CrossLab`
  }, [title])

  return (
    <header className="flex flex-wrap items-end justify-between gap-x-6 gap-y-4">
      <div className="min-w-0">
        {back && (
          <a href={back.href} className="link mb-2 inline-block text-ink-soft">
            {back.label}
          </a>
        )}
        <div className="flex flex-wrap items-baseline gap-x-4 gap-y-1">
          <h1 className="text-2xl leading-tight font-semibold tracking-tight text-balance break-words">{title}</h1>
          {status}
        </div>
        {children && <div className="mt-1 text-ink-soft">{children}</div>}
      </div>
      {actions && <div className="flex flex-wrap gap-2">{actions}</div>}
    </header>
  )
}

export function ErrorBox({ children }: { children: ReactNode }) {
  return (
    <div role="alert" className="rounded border border-bad px-4 py-3 text-bad">
      {children}
    </div>
  )
}

export function Empty({ title, children }: { title: string; children?: ReactNode }) {
  return (
    <div className="border-y border-line py-10">
      <p className="text-base font-medium">{title}</p>
      {children && <div className="mt-1 max-w-prose text-ink-soft">{children}</div>}
    </div>
  )
}

export function Section({ title, aside, children }: { title: string; aside?: ReactNode; children: ReactNode }) {
  return (
    <section className="min-w-0 space-y-4">
      <div className="flex items-baseline justify-between gap-3">
        <h2 className="text-base font-semibold">{title}</h2>
        {aside}
      </div>
      {children}
    </section>
  )
}

/** Label and value pairs, one per line. */
export function Facts({ items }: { items: [label: string, value: ReactNode][] }) {
  return (
    <dl className="divide-y divide-line border-y border-line">
      {items.map(([label, value]) => (
        <div key={label} className="grid grid-cols-[7rem_minmax(0,1fr)] gap-3 py-2">
          <dt className="text-ink-soft">{label}</dt>
          <dd className="break-words tabular-nums">{value}</dd>
        </div>
      ))}
    </dl>
  )
}

/** Loading and disconnected states around polled data. Stale data stays visible with a warning. */
export function Polled<T>({ state, children }: { state: PollState<T>; children: (data: T) => ReactNode }) {
  if (state.data === undefined) {
    return state.error ? (
      <ErrorBox>Could not reach the control plane: {state.error}</ErrorBox>
    ) : (
      <p className="py-6 text-ink-soft" role="status">
        Loading…
      </p>
    )
  }
  return (
    <>
      {state.error && <ErrorBox>Connection lost, showing the last known data: {state.error}</ErrorBox>}
      {children(state.data)}
    </>
  )
}
