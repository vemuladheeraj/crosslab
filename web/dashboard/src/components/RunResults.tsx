import { useCallback, useState } from 'react'
import { api } from '../api/client'
import type { TestResultDto, TestRunDto } from '../api/types'
import { useAuth } from '../lib/auth'
import { formatMilliseconds } from '../lib/format'
import { humanize } from '../lib/labels'
import { usePolling } from '../lib/usePolling'
import { useAction, useResource } from '../lib/useResource'
import { Empty, ErrorBox, Section, fieldClass, secondaryButtonClass } from './ui'

const PAGE = 100
const OUTCOME_COLORS: Record<string, string> = { Failed: 'text-bad', Passed: 'text-good' }

/** Imported results of a run, with import, filters and comparison. */
export function RunResults({ run, version }: { run: TestRunDto; version: number }) {
  const { can } = useAuth()
  const [outcome, setOutcome] = useState('')
  const [search, setSearch] = useState('')
  const [limit, setLimit] = useState(PAGE)
  const [note, setNote] = useState<string>()
  const action = useAction()
  // `version` changes when a report was imported, by this page or by a CI job.
  const page = useResource(
    useCallback(
      (signal: AbortSignal) => api.results(run.id, { outcome, search: search.trim(), limit }, signal),
      // eslint-disable-next-line react-hooks/exhaustive-deps
      [run.id, outcome, search, limit, version],
    ),
  )

  const importFiles = (files: FileList | null) => {
    if (!files?.length) return
    setNote(undefined)
    void action.run(async () => {
      for (const file of files) {
        const { alreadyImported, report } = await api.importResults(run.id, file)
        setNote(alreadyImported ? `${file.name} was imported before.` : `Imported ${report.counts.total} tests from ${file.name}.`)
      }
    }, page.reload)
  }

  return (
    <Section title="Test results" aside={run.results && <CompareWith run={run} />}>
      {(page.error ?? action.error) && <ErrorBox>{action.error ?? page.error}</ErrorBox>}
      {run.results ? (
        <>
          <div className="flex flex-wrap gap-3">
            <input className={`${fieldClass} w-56`} type="search" aria-label="Search tests" placeholder="Test or message" value={search} onChange={(e) => setSearch(e.target.value)} />
            <select className={`${fieldClass} w-40`} aria-label="Outcome" value={outcome} onChange={(e) => setOutcome(e.target.value)}>
              <option value="">Any outcome</option>
              {['Failed', 'Passed', 'Skipped', 'Other'].map((o) => (
                <option key={o}>{o}</option>
              ))}
            </select>
          </div>
          <ul className="divide-y divide-line border-y border-line">
            {page.data?.items.map((r) => <Result key={r.id} result={r} />)}
            {page.data?.items.length === 0 && <li className="py-4 text-ink-soft">No test matches.</li>}
          </ul>
          {page.data && page.data.total > page.data.items.length && (
            <button type="button" className={secondaryButtonClass} onClick={() => setLimit(limit + PAGE)}>
              Show more ({page.data.items.length} of {page.data.total})
            </button>
          )}
        </>
      ) : (
        <Empty title="No test report yet">
          Import a JUnit XML, NUnit XML, TRX or Playwright JSON file here, or with{' '}
          <code className="font-mono text-xs">crosslab runs import {run.id} results.xml</code>. Until then the run shows sessions only: CrossLab does not
          guess test results from them.
        </Empty>
      )}
      {can('runs:write') && (
        <label className="block space-y-1.5">
          <span className="font-medium">Import a report</span>
          <input type="file" multiple accept=".xml,.trx,.json" disabled={action.busy} className="block" onChange={(e) => importFiles(e.target.files)} />
        </label>
      )}
      {note && <p role="status">{note}</p>}
    </Section>
  )
}

function Result({ result }: { result: TestResultDto }) {
  const title = (
    <>
      <span className={`inline-block w-16 font-medium ${OUTCOME_COLORS[result.outcome] ?? 'text-ink-soft'}`}>{result.outcome}</span>
      <span className="font-medium">{result.name}</span> <span className="text-ink-soft">{result.suite}</span>
      {result.durationMs !== null && <span className="text-ink-soft tabular-nums"> {formatMilliseconds(result.durationMs)}</span>}
      {result.category && <span className="text-ink-soft"> · {humanize(result.category)}</span>}
    </>
  )
  const link = result.sessionId && (
    <a className="link" href={`#/sessions/${result.sessionId}`}>
      Session and evidence
    </a>
  )
  return (
    <li className="py-2.5">
      {result.message || result.details ? (
        <details>
          <summary className="cursor-pointer">
            {title}
            {result.message && <span className="mt-1 block truncate pl-16 text-ink-soft">{result.message}</span>}
          </summary>
          <pre className="mt-3 max-h-96 overflow-auto rounded bg-raised p-4 font-mono text-xs whitespace-pre-wrap">{result.details ?? result.message}</pre>
          {link}
        </details>
      ) : (
        <>
          {title} {link}
        </>
      )}
    </li>
  )
}

function CompareWith({ run }: { run: TestRunDto }) {
  const runs = usePolling(api.runs, 30_000)
  const others = runs.data?.filter((r) => r.id !== run.id && r.results) ?? []
  if (others.length === 0) return null
  return (
    <select
      className={`${fieldClass} max-w-64`}
      aria-label="Compare with another run"
      value=""
      onChange={(e) => {
        window.location.hash = `#/runs/${run.id}/compare/${e.target.value}`
      }}
    >
      <option value="">Compare with…</option>
      {others.map((r) => (
        <option key={r.id} value={r.id}>
          {r.name}, {new Date(r.startedAt).toLocaleDateString()}
        </option>
      ))}
    </select>
  )
}
