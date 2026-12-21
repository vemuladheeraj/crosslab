import { useCallback } from 'react'
import { api } from '../api/client'
import type { TestComparisonItemDto } from '../api/types'
import { TestCounts } from '../components/ResultBar'
import { Empty, ErrorBox, Facts, PageHeader, Section } from '../components/ui'
import { formatDateTime, formatMilliseconds } from '../lib/format'
import { useResource } from '../lib/useResource'

export function RunCompare({ base, head }: { base: string; head: string }) {
  const { data, error } = useResource(useCallback((signal: AbortSignal) => api.compareRuns(base, head, signal), [base, head]))
  if (error) return <ErrorBox>{error}</ErrorBox>
  if (!data) return <p className="text-ink-soft">Loading…</p>
  const groups: [string, TestComparisonItemDto[]][] = [
    ['New failures', data.newFailures],
    ['Still failing', data.stillFailing],
    ['Fixed', data.fixed],
    ['Added', data.added],
    ['Removed', data.removed],
  ]
  return (
    <>
      <PageHeader title="What changed" back={{ href: `#/runs/${head}`, label: data.head.name }}>
        {data.unchanged} tests have the same outcome in both runs.
      </PageHeader>
      <Facts
        items={[
          ['Before', <Run key="b" id={base} name={data.base.name} at={data.base.startedAt} counts={<TestCounts counts={data.base.results} />} />],
          ['After', <Run key="h" id={head} name={data.head.name} at={data.head.startedAt} counts={<TestCounts counts={data.head.results} />} />],
        ]}
      />
      {groups.every(([, items]) => items.length === 0) && <Empty title="Nothing changed between these runs" />}
      {groups
        .filter(([, items]) => items.length > 0)
        .map(([title, items]) => (
          <Section key={title} title={`${title} (${items.length})`}>
            <ul className="divide-y divide-line border-y border-line">
              {items.map((i) => (
                <li key={`${i.suite} ${i.name}`} className="py-2.5">
                  <span className="font-medium">{i.name}</span> <span className="text-ink-soft">{i.suite}</span>
                  <span className="text-ink-soft tabular-nums">
                    {' '}
                    {[i.baseDurationMs, i.headDurationMs].map((d) => (d === null ? '–' : formatMilliseconds(d))).join(' → ')}
                  </span>
                  {' '}
                  {i.message && <div className="truncate text-ink-soft">{i.message}</div>}
                  {i.sessionId && (
                    <a className="link" href={`#/sessions/${i.sessionId}`}>
                      Session and evidence
                    </a>
                  )}
                </li>
              ))}
            </ul>
          </Section>
        ))}
    </>
  )
}

function Run({ id, name, at, counts }: { id: string; name: string; at: string; counts: React.ReactNode }) {
  return (
    <>
      <a className="link" href={`#/runs/${id}`}>
        {name}
      </a>
      , {formatDateTime(at)}: {counts}
    </>
  )
}
