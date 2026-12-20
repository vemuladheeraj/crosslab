import { api } from '../api/client'
import { StatusBadge } from '../components/StatusBadge'
import { Empty, Polled, Section, buttonClass, cardClass } from '../components/ui'
import { formatMemory } from '../lib/format'
import { usePolling } from '../lib/usePolling'

export function Environments() {
  const environments = usePolling(api.environments, 5000)

  return (
    <Section title="Browser environments">
      <Polled state={environments}>
        {(data) =>
          data.length === 0 ? (
            <Empty title="No environments are configured" />
          ) : (
            <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
              {data.map((e) => (
                <article key={e.id} className={`space-y-3 p-4 ${cardClass}`}>
                  <div className="flex items-center justify-between gap-2">
                    <h3 className="font-semibold">{e.displayName}</h3>
                    <StatusBadge status={e.available ? 'Available' : 'Unavailable'} />
                  </div>
                  <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-sm">
                    <dt className="text-slate-500">Engine</dt>
                    <dd>{e.engine}</dd>
                    <dt className="text-slate-500">Version</dt>
                    <dd>{e.browserVersion}</dd>
                    <dt className="text-slate-500">Modes</dt>
                    <dd>{e.modes.join(', ')}</dd>
                    <dt className="text-slate-500">Access</dt>
                    <dd>
                      {[e.vnc && 'Live view', e.webDriver && 'WebDriver', e.engine === 'Playwright' && 'Playwright WS']
                        .filter(Boolean)
                        .join(', ')}
                    </dd>
                    <dt className="text-slate-500">Resources</dt>
                    <dd>
                      {e.cpu} CPU · {formatMemory(e.memoryMb)}
                    </dd>
                    <dt className="text-slate-500">Nodes</dt>
                    <dd>{e.compatibleNodes} compatible</dd>
                    <dt className="text-slate-500">Image</dt>
                    <dd className="font-mono text-xs break-all">{e.image}</dd>
                  </dl>
                  {e.available ? (
                    <a className={buttonClass} href={`#/new/${e.id}`}>
                      New session
                    </a>
                  ) : (
                    <p className="text-xs text-slate-500">No online node can run this browser.</p>
                  )}
                </article>
              ))}
            </div>
          )
        }
      </Polled>
    </Section>
  )
}
