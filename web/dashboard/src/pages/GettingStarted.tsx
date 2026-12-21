import { useState, type ReactNode } from 'react'
import { admin } from '../api/auth'
import { api } from '../api/client'
import { Code, Muted, Tabs } from '../components/Code'
import { ErrorBox, PageHeader, Section, buttonClass, secondaryButtonClass } from '../components/ui'
import { listAndroidAvds } from '../lib/android'
import { useAuth } from '../lib/auth'
import { onboardingSteps, type StepId } from '../lib/onboarding'
import { SAMPLE_KINDS, sample, type SampleKind } from '../lib/samples'
import { usePolling } from '../lib/usePolling'
import { useResource } from '../lib/useResource'

/** Loads what the steps depend on. Polled, because a node or session comes up while the page is open. */
export function useOnboarding() {
  const nodes = usePolling(api.nodes, 5000)
  const environments = usePolling(api.environments, 10_000)
  const sessions = usePolling(api.sessions, 5000)
  const projects = useResource(admin.projects)
  const keys = useResource(admin.keys)
  const loaded = nodes.data && environments.data && sessions.data
  const steps = loaded
    ? onboardingSteps({
        nodes: nodes.data,
        environments: environments.data,
        sessions: sessions.data,
        projects: projects.data,
        keys: keys.data,
      })
    : undefined
  return { steps, nodes: nodes.data ?? [], error: nodes.error ?? environments.error ?? sessions.error }
}

const TITLES: Record<StepId, string> = {
  project: 'Have a project',
  node: 'Connect a node',
  environment: 'Find a browser or device',
  browser: 'Open your first browser',
  android: 'Start an Android device',
  key: 'Create an API key',
}

export function GettingStarted() {
  const { me, can } = useAuth()
  const { steps, nodes, error } = useOnboarding()
  const required = steps?.filter((s) => !s.optional) ?? []
  const open = required.filter((s) => !s.done).length
  const next = steps?.find((s) => !s.done && !s.optional)?.id

  return (
    <>
      <PageHeader title="Getting started">
        {steps && (open === 0 ? 'Everything is set up. Connect your tests below.' : `${required.length - open} of ${required.length} steps done.`)}
      </PageHeader>
      {error && <ErrorBox>{error}</ErrorBox>}
      <ol className="divide-y divide-line border-y border-line">
        <Step title="Create your account and organization" done>
          You are signed in to {me?.organizations.find((o) => o.organizationId === me.organizationId)?.name ?? 'your organization'}.{' '}
          {can('members:manage') && (
            <a className="link" href="#/team">
              Invite others
            </a>
          )}
        </Step>
        {steps?.map((s) => (
          <Step key={s.id} title={TITLES[s.id]} done={s.done} optional={s.optional} current={s.id === next}>
            <StepBody id={s.id} done={s.done} can={can} />
          </Step>
        ))}
      </ol>
      <Section title="Connect your tests">
        <Samples avd={listAndroidAvds(nodes)[0]} />
      </Section>
    </>
  )
}

function Step({ title, done, optional, current, children }: { title: string; done: boolean; optional?: boolean; current?: boolean; children: ReactNode }) {
  return (
    <li className="grid grid-cols-[1.75rem_minmax(0,1fr)] gap-x-3 py-4" aria-current={current ? 'step' : undefined}>
      <span aria-hidden className={`mt-0.5 flex size-5 items-center justify-center rounded-full border text-xs ${done ? 'border-good text-good' : 'border-line-strong'}`}>
        {done ? '✓' : ''}
      </span>
      <div className="space-y-2">
        <h2 className="font-semibold">
          {title} <span className="font-normal text-ink-soft">{done ? 'Done' : optional ? 'Optional' : ''}</span>
        </h2>
        <div className="max-w-prose text-ink-soft">{children}</div>
      </div>
    </li>
  )
}

function StepBody({ id, done, can }: { id: StepId; done: boolean; can: (permission: string) => boolean }) {
  const link = (href: string, label: string, primary = !done) => (
    <p className="mt-2">
      <a className={primary ? buttonClass : secondaryButtonClass} href={href}>
        {label}
      </a>
    </p>
  )
  switch (id) {
    case 'project':
      return (
        <>
          Projects separate teams or products: each has its own sessions, runs and limits.
          {can('projects:manage') && link('#/projects', done ? 'Projects' : 'Create a project', !done)}
        </>
      )
    case 'node':
      return done ? (
        <>Nodes run the browsers and emulators. {can('nodes:manage') && link('#/nodes', 'Add another node', false)}</>
      ) : (
        <>
          A node is a computer with the CrossLab agent. A local installation starts one by itself, which takes about a minute after the first
          start. Another computer joins with a one-time code.
          {can('nodes:manage') ? link('#/nodes', 'Pair a node') : ' Ask an administrator to add one.'}
        </>
      )
    case 'environment':
      return (
        <>
          {done
            ? 'Your nodes reported what they can run.'
            : 'Nodes report their browsers by themselves. Docker has to run on the node; Android needs the Android SDK and a virtual device.'}
          {link(done || !can('nodes:view') ? '#/browsers' : '#/diagnostics', done ? 'Browsers and devices' : 'Find out what is missing', !done)}
        </>
      )
    case 'browser':
      return (
        <>
          Start Chrome in manual mode and use it here in a live view. The first start downloads the browser image, which can take a few minutes.
          {can('sessions:create') && link('#/new/chrome', 'Start Chrome', !done)}
        </>
      )
    case 'android':
      return (
        <>
          Needs a node with hardware virtualization and the Android SDK.
          {can('sessions:create') && link('#/new/android', 'Start an emulator', false)}
        </>
      )
    case 'key':
      return (
        <>
          Tests, CI jobs and AI agents sign in with a key. It can do only what you allow, and you can revoke it at any time.
          {link('#/keys', done ? 'API keys' : 'Create a key', !done)}
        </>
      )
  }
}

export function Samples({ avd }: { avd?: string }) {
  const [kind, setKind] = useState<SampleKind>('Command line')
  return (
    <div className="space-y-4">
      <Tabs label="Example" value={kind} options={SAMPLE_KINDS} onChange={setKind} />
      <Muted>
        {kind === 'Command line'
          ? 'The command asks for an API key once and stores it protected.'
          : 'Put your key in the environment variable CROSSLAB_API_KEY first. Never write it into the code.'}
      </Muted>
      <Code label={kind}>{sample(kind, { origin: window.location.origin, avd })}</Code>
    </div>
  )
}
