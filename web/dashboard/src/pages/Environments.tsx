import { api } from '../api/client'
import type { EnvironmentDto } from '../api/types'
import { StatusBadge } from '../components/StatusBadge'
import { Empty, PageHeader, Polled, Section } from '../components/ui'
import { useAuth } from '../lib/auth'
import { formatMemory } from '../lib/format'
import { usePolling } from '../lib/usePolling'

const access = (e: EnvironmentDto) =>
  [e.vnc && 'Live view', e.webDriver && 'WebDriver', e.engine === 'Playwright' && 'WebSocket'].filter(Boolean).join(', ')

export function Environments() {
  const environments = usePolling(api.environments, 5000)

  return (
    <>
      <PageHeader title="Environments">The browsers your nodes can run. Each session gets its own container.</PageHeader>
      <Polled state={environments}>
        {(data) =>
          data.length === 0 ? (
            <Empty title="No environments are configured" />
          ) : (
            <>
              {[...new Set(data.map((e) => e.engine))].map((engine) => (
                <Section key={engine} title={engine}>
                  <EnvironmentTable environments={data.filter((e) => e.engine === engine)} />
                </Section>
              ))}
            </>
          )
        }
      </Polled>
    </>
  )
}

function EnvironmentTable({ environments }: { environments: EnvironmentDto[] }) {
  const { can } = useAuth()
  return (
    <table className="data-table table-fixed">
      <thead>
        <tr>
          <th>Browser</th>
          <th className="hidden w-48 md:table-cell">Access</th>
          <th className="hidden w-32 lg:table-cell">Default size</th>
          <th className="hidden w-32 sm:table-cell">Status</th>
          <th className="w-28">
            <span className="sr-only">Actions</span>
          </th>
        </tr>
      </thead>
      <tbody>
        {environments.map((e) => (
          <tr key={e.id}>
            <td>
              <div className="font-medium">
                {e.displayName} <span className="font-normal text-ink-soft">{e.browserVersion}</span>
              </div>
              <div className="mt-0.5 font-mono text-xs break-all text-ink-soft">{e.image}</div>
            </td>
            <td className="hidden md:table-cell">
              {access(e)}
              <div className="text-ink-soft">{e.modes.join(' or ')}</div>
            </td>
            <td className="hidden lg:table-cell">
              {e.cpu} CPUs
              <div className="text-ink-soft">{formatMemory(e.memoryMb)}</div>
            </td>
            <td className="hidden sm:table-cell">
              <StatusBadge status={e.available ? 'Available' : 'Unavailable'} />
              <div className="text-ink-soft">
                {e.compatibleNodes} {e.compatibleNodes === 1 ? 'node' : 'nodes'}
              </div>
            </td>
            <td className="text-right">
              {!e.available ? (
                <span className="text-ink-soft">No online node</span>
              ) : can('sessions:create') && (
                <a className="link font-medium" href={`#/new/${e.id}`}>
                  New session<span className="sr-only"> with {e.displayName}</span>
                </a>
              )}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  )
}
