import { useCallback, useEffect, useState } from 'react'

export interface Resource<T> {
  data: T | undefined
  error: string | undefined
  reload: () => void
}

/** Loads once, and again whenever `reload` is called (after a change the page made itself). */
export function useResource<T>(fetcher: (signal: AbortSignal) => Promise<T>): Resource<T> {
  const [data, setData] = useState<T>()
  const [error, setError] = useState<string>()
  const [version, setVersion] = useState(0)

  useEffect(() => {
    const abort = new AbortController()
    fetcher(abort.signal).then(
      (result) => {
        setData(result)
        setError(undefined)
      },
      (e: Error) => {
        if (!abort.signal.aborted) setError(e.message)
      },
    )
    return () => abort.abort()
  }, [fetcher, version])

  return { data, error, reload: useCallback(() => setVersion((v) => v + 1), []) }
}

/** Runs one change at a time and keeps its error for display. */
export function useAction() {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()
  const run = useCallback(async (action: () => Promise<unknown>, after?: () => void) => {
    setBusy(true)
    setError(undefined)
    try {
      await action()
      after?.()
      return true
    } catch (e) {
      setError((e as Error).message)
      return false
    } finally {
      setBusy(false)
    }
  }, [])
  return { busy, error, run, clear: () => setError(undefined) }
}
