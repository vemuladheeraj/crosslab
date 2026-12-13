import type { ReactNode } from 'react'
import type { PollState } from '../lib/usePolling'

export const buttonClass =
  'inline-flex items-center rounded-lg bg-slate-900 px-3 py-1.5 text-sm font-medium text-white hover:bg-slate-700 disabled:cursor-not-allowed disabled:opacity-40'
export const secondaryButtonClass =
  'inline-flex items-center rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-40'
export const cardClass = 'rounded-xl border border-slate-200 bg-white shadow-sm'

export function ErrorBox({ children }: { children: ReactNode }) {
  return (
    <div role="alert" className="rounded-xl border border-rose-200 bg-rose-50 p-4 text-sm text-rose-800">
      {children}
    </div>
  )
}

export function Empty({ title, children }: { title: string; children?: ReactNode }) {
  return (
    <div className="rounded-xl border border-dashed border-slate-300 bg-white p-8 text-center">
      <p className="font-medium text-slate-800">{title}</p>
      {children && <div className="mt-2 text-sm text-slate-500">{children}</div>}
    </div>
  )
}

export function Section({ title, aside, children }: { title: string; aside?: ReactNode; children: ReactNode }) {
  return (
    <section className="space-y-3">
      <div className="flex items-center justify-between gap-3">
        <h2 className="text-base font-semibold">{title}</h2>
        {aside}
      </div>
      {children}
    </section>
  )
}

/** Loading and disconnected states around polled data. Stale data stays visible with a warning. */
export function Polled<T>({ state, children }: { state: PollState<T>; children: (data: T) => ReactNode }) {
  if (state.data === undefined) {
    return state.error ? (
      <ErrorBox>Could not reach the control plane: {state.error}</ErrorBox>
    ) : (
      <div className="h-24 animate-pulse rounded-xl bg-slate-200/60" />
    )
  }
  return (
    <>
      {state.error && <ErrorBox>Connection lost, showing the last known data: {state.error}</ErrorBox>}
      {children(state.data)}
    </>
  )
}
