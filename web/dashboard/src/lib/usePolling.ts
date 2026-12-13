import { useEffect, useState } from 'react'

export interface PollState<T> {
  data: T | undefined
  error: string | undefined
  loading: boolean
}

/** Calls `fetcher` immediately and then every `intervalMs`, cancelling in-flight requests on unmount. */
export function usePolling<T>(fetcher: (signal: AbortSignal) => Promise<T>, intervalMs: number): PollState<T> {
  const [state, setState] = useState<PollState<T>>({ data: undefined, error: undefined, loading: true })

  useEffect(() => {
    let controller = new AbortController()
    let cancelled = false

    const run = async () => {
      controller = new AbortController()
      try {
        const data = await fetcher(controller.signal)
        if (!cancelled) setState({ data, error: undefined, loading: false })
      } catch (err) {
        if (cancelled || controller.signal.aborted) return
        setState((prev) => ({ ...prev, error: err instanceof Error ? err.message : String(err), loading: false }))
      }
    }

    void run()
    const timer = window.setInterval(() => void run(), intervalMs)
    return () => {
      cancelled = true
      controller.abort()
      window.clearInterval(timer)
    }
  }, [fetcher, intervalMs])

  return state
}
