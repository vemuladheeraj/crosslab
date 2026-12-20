import RFB from '@novnc/novnc'
import { useEffect, useRef, useState } from 'react'
import { api } from '../api/client'
import { secondaryButtonClass } from './ui'

type Status = 'connecting' | 'connected' | 'disconnected'

const statusText: Record<Status, string> = {
  connecting: 'Connecting to the browser…',
  connected: 'Live. Your clicks and typing go to this browser.',
  disconnected: 'The live view is disconnected.',
}

/** Live, interactive view of the remote browser over the control plane's viewer gateway. */
export function BrowserViewer({ sessionId }: { sessionId: string }) {
  const screen = useRef<HTMLDivElement>(null)
  const [status, setStatus] = useState<Status>('connecting')
  const [error, setError] = useState<string>()
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const abort = new AbortController()
    let rfb: RFB | undefined
    setStatus('connecting')
    setError(undefined)

    // A fresh short-lived ticket for every connection; nothing is stored.
    api
      .connection(sessionId, abort.signal)
      .then(({ viewerPath, viewerPassword }) => {
        if (abort.signal.aborted || !screen.current) return
        const scheme = window.location.protocol === 'https:' ? 'wss' : 'ws'
        rfb = new RFB(screen.current, `${scheme}://${window.location.host}${viewerPath}`, {
          credentials: { password: viewerPassword },
        })
        rfb.scaleViewport = true
        rfb.addEventListener('connect', () => setStatus('connected'))
        rfb.addEventListener('disconnect', () => setStatus('disconnected'))
        rfb.addEventListener('securityfailure', () => setError('The viewer password was rejected.'))
      })
      .catch((e: Error) => {
        if (abort.signal.aborted) return
        setStatus('disconnected')
        setError(e.message)
      })

    return () => {
      abort.abort()
      rfb?.disconnect()
    }
  }, [sessionId, attempt])

  return (
    <div>
      <div ref={screen} className="aspect-video w-full overflow-hidden rounded bg-rail" />
      <div className="mt-2 flex min-h-9 items-center justify-between gap-3">
        <span className={error ? 'text-bad' : 'text-ink-soft'} role="status">
          {error ? `Live view failed: ${error}` : statusText[status]}
        </span>
        {status === 'disconnected' && (
          <button type="button" className={secondaryButtonClass} onClick={() => setAttempt((a) => a + 1)}>
            Reconnect
          </button>
        )}
      </div>
    </div>
  )
}
