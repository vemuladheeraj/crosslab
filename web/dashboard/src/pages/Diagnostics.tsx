import { api } from '../api/client'
import type { DiagnosticCheckDto, DiagnosticStatus } from '../api/types'
import { Empty, PageHeader, Polled, Section, secondaryButtonClass } from '../components/ui'
import { useAuth } from '../lib/auth'
import { formatRelative } from '../lib/format'
import { groupChecks } from '../lib/diagnostics'
import { usePolling } from '../lib/usePolling'

const LABELS: Record<DiagnosticStatus, [text: string, color: string]> = {
  error: ['Problem', 'text-bad'],
  warning: ['Warning', 'text-warn'],
  ok: ['In order', 'text-good'],
  off: ['Not in use', 'text-ink-soft'],
}

export function Diagnostics() {
  const { can } = useAuth()
  const state = usePolling(api.diagnostics, 10_000)
  return (
    <>
      <PageHeader
        title="Diagnostics"
        actions={
          can('organization:manage') && (
            <a className={secondaryButtonClass} href={api.supportBundleUrl()} download>
              Download support bundle
            </a>
          )
        }
      >
        {state.data && `Version ${state.data.version}, checked ${formatRelative(state.data.checkedAt)}.`}
      </PageHeader>
      <Polled state={state}>
        {(data) => {
          const problems = data.checks.filter((c) => c.status === 'error' || c.status === 'warning')
          return (
            <>
              {problems.length === 0 ? (
                <Empty title="No problems found">The checks below run each time this page updates.</Empty>
              ) : (
                <Section title={problems.length === 1 ? 'One thing needs attention' : `${problems.length} things need attention`}>
                  <Checks checks={problems} withArea />
                </Section>
              )}
              {groupChecks(data.checks).map(([area, checks]) => (
                <Section key={area} title={area}>
                  <Checks checks={checks} />
                </Section>
              ))}
            </>
          )
        }}
      </Polled>
      {can('organization:manage') && (
        <p className="max-w-prose text-ink-soft">
          The support bundle holds versions, node states and recent failures for a bug report. Passwords, keys, session addresses and evidence are
          left out. Read it before you share it.
        </p>
      )}
    </>
  )
}

function Checks({ checks, withArea }: { checks: DiagnosticCheckDto[]; withArea?: boolean }) {
  return (
    <ul className="divide-y divide-line border-y border-line">
      {checks.map((c) => (
        <li key={`${c.id} ${c.subject}`} className="grid gap-x-4 py-2.5 sm:grid-cols-[6rem_minmax(0,1fr)]">
          <span className={`font-medium ${LABELS[c.status][1]}`}>{LABELS[c.status][0]}</span>
          <div>
            {withArea && <span className="text-ink-soft">{c.area}: </span>}
            {c.subject && <span className="font-medium">{c.subject}: </span>}
            {c.summary}
            {c.action && <div className="mt-1 text-ink-soft">{c.action}</div>}
          </div>
        </li>
      ))}
    </ul>
  )
}
