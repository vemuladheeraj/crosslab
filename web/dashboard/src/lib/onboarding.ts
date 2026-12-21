import type { ApiKeyDto, EnvironmentDto, NodeDto, ProjectDto, SessionDto } from '../api/types'
import { listAndroidAvds } from './android'

export interface OnboardingFacts {
  nodes?: NodeDto[]
  environments?: EnvironmentDto[]
  sessions?: SessionDto[]
  projects?: ProjectDto[]
  keys?: ApiKeyDto[]
}

export type StepId = 'project' | 'node' | 'environment' | 'browser' | 'android' | 'key'

/** What is really there decides which steps are done. Nothing is ticked off by hand, so nothing can be wrong. */
export function onboardingSteps(facts: OnboardingFacts): { id: StepId; done: boolean; optional?: boolean }[] {
  const { nodes = [], environments = [], sessions = [], projects = [], keys = [] } = facts
  const used = (s: SessionDto) => s.readyAt !== null
  return [
    { id: 'project', done: projects.some((p) => !p.archivedAt) },
    { id: 'node', done: nodes.some((n) => n.status === 'Online') },
    { id: 'environment', done: environments.some((e) => e.available) || listAndroidAvds(nodes).length > 0 },
    { id: 'browser', done: sessions.some((s) => s.engine !== 'Android' && used(s)) },
    { id: 'android', done: sessions.some((s) => s.engine === 'Android' && used(s)), optional: true },
    { id: 'key', done: keys.some((k) => k.status === 'Active') },
  ]
}
