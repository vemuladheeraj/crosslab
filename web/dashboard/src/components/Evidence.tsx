import { useEffect, useState } from 'react'
import { api } from '../api/client'
import { request } from '../api/http'
import type { ArtifactDto } from '../api/types'
import { formatBytes } from '../lib/format'
import { artifactLabel } from '../lib/labels'

const AUTOLOAD_LIMIT = 20 * 1024 * 1024

/**
 * Plays a stored recording. The API serves artifacts without byte ranges, which stops browsers from seeking,
 * so the file is fetched once and played from memory. Large files wait for a click.
 */
export function Recording({ sessionId, artifact, poster }: { sessionId: string; artifact: ArtifactDto; poster?: string }) {
  const [wanted, setWanted] = useState(artifact.sizeBytes <= AUTOLOAD_LIMIT)
  const [source, setSource] = useState<string>()
  const [error, setError] = useState<string>()
  const url = api.artifactUrl(sessionId, artifact.id)

  useEffect(() => {
    if (!wanted) return
    const abort = new AbortController()
    let objectUrl: string | undefined
    request(url, { signal: abort.signal })
      .then((response) => {
        if (!response.ok) throw new Error(`${response.status} ${response.statusText}`)
        return response.blob()
      })
      .then((blob) => {
        if (abort.signal.aborted) return
        objectUrl = URL.createObjectURL(blob)
        setSource(objectUrl)
      })
      .catch((e: Error) => {
        if (!abort.signal.aborted) setError(e.message)
      })
    return () => {
      abort.abort()
      if (objectUrl) URL.revokeObjectURL(objectUrl)
    }
  }, [url, wanted])

  if (source) {
    return <video controls src={source} poster={poster} aria-label="Session recording" className="aspect-video w-full rounded bg-rail" />
  }
  return (
    <div className="flex aspect-video w-full items-center justify-center rounded bg-rail p-4 text-center text-rail-ink">
      {error ? (
        <p role="alert">The recording could not be loaded: {error}</p>
      ) : wanted ? (
        <p role="status">Loading the recording…</p>
      ) : (
        <button type="button" className="btn btn-primary" onClick={() => setWanted(true)}>
          Load recording ({formatBytes(artifact.sizeBytes)})
        </button>
      )}
    </div>
  )
}

export function Screenshots({ sessionId, artifacts }: { sessionId: string; artifacts: ArtifactDto[] }) {
  return (
    <ul className="grid grid-cols-2 gap-4 sm:grid-cols-3">
      {artifacts.map((a) => {
        const taken = new Date(a.createdAt).toLocaleTimeString()
        return (
          <li key={a.id}>
            <a href={api.artifactUrl(sessionId, a.id)} download={a.fileName} title={`Download ${a.fileName}`} className="group block">
              <img
                src={api.artifactUrl(sessionId, a.id)}
                alt={`Screenshot taken at ${taken}`}
                loading="lazy"
                className="aspect-video w-full rounded border border-line bg-raised object-cover object-top group-hover:border-ink-soft"
              />
              <span className="mt-1 block text-ink-soft tabular-nums group-hover:text-ink">{taken}</span>
            </a>
          </li>
        )
      })}
    </ul>
  )
}

export function FileList({ sessionId, artifacts }: { sessionId: string; artifacts: ArtifactDto[] }) {
  return (
    <ul className="divide-y divide-line border-y border-line">
      {artifacts.map((a) => (
        <li key={a.id} className="flex items-baseline justify-between gap-3 py-2">
          <span className="min-w-0">
            {artifactLabel(a.kind)} <span className="whitespace-nowrap text-ink-soft tabular-nums">{formatBytes(a.sizeBytes)}</span>
          </span>
          <a className="link font-medium" href={api.artifactUrl(sessionId, a.id)} download={a.fileName}>
            Download<span className="sr-only"> {a.fileName}</span>
          </a>
        </li>
      ))}
    </ul>
  )
}
