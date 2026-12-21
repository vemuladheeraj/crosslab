import { useState, type ReactNode } from 'react'
import { secondaryButtonClass } from './ui'

/** Copies text and says so. The clipboard API is missing on plain-http hosts other than localhost. */
export function useCopy() {
  const [message, setMessage] = useState<string>()
  const copy = async (text: string, what: string) => {
    try {
      await navigator.clipboard.writeText(text)
      setMessage(`${what} copied.`)
    } catch {
      setMessage('Copying is blocked here. Select the text and copy it yourself.')
    }
  }
  return { message, copy }
}

/** A block of code or commands with a copy button. */
export function Code({ children, label }: { children: string; label: string }) {
  const { message, copy } = useCopy()
  return (
    <figure className="space-y-2">
      <pre className="overflow-x-auto rounded border border-line bg-raised p-4 font-mono text-xs leading-relaxed" aria-label={label} tabIndex={0}>
        <code>{children}</code>
      </pre>
      <figcaption className="flex items-center gap-3">
        <button type="button" className={secondaryButtonClass} onClick={() => void copy(children, label)}>
          Copy
        </button>
        <span role="status" className="text-ink-soft">
          {message}
        </span>
      </figcaption>
    </figure>
  )
}

/** Buttons that switch between variants of the same thing. */
export function Tabs<T extends string>({ value, options, onChange, label }: { value: T; options: readonly T[]; onChange: (v: T) => void; label: string }) {
  return (
    <div role="group" aria-label={label} className="flex flex-wrap gap-2">
      {options.map((o) => (
        <button key={o} type="button" aria-pressed={o === value} className={`btn ${o === value ? 'border-ink font-semibold' : ''}`} onClick={() => onChange(o)}>
          {o}
        </button>
      ))}
    </div>
  )
}

export function Muted({ children }: { children: ReactNode }) {
  return <p className="max-w-prose text-ink-soft">{children}</p>
}
