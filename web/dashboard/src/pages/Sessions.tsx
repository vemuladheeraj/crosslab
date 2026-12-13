import { api } from '../api/client'
import { SessionsTable } from '../components/SessionsTable'
import { Polled, Section, buttonClass } from '../components/ui'
import { usePolling } from '../lib/usePolling'

export function Sessions() {
  const sessions = usePolling(api.sessions, 2000)

  return (
    <Section
      title="Sessions"
      aside={
        <a className={buttonClass} href="#/new">
          New session
        </a>
      }
    >
      <Polled state={sessions}>{(data) => <SessionsTable sessions={data} />}</Polled>
    </Section>
  )
}
