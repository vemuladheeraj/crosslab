import { describe, expect, it } from 'vitest'
import type { ApiKeyDto, EnvironmentDto, NodeDto, ProjectDto, SessionDto } from '../api/types'
import { onboardingSteps } from './onboarding'
import { SAMPLE_KINDS, sample } from './samples'

const done = (facts: Parameters<typeof onboardingSteps>[0]) =>
  onboardingSteps(facts)
    .filter((s) => s.done)
    .map((s) => s.id)

describe('onboarding', () => {
  it('starts with everything open', () => expect(done({})).toEqual([]))

  it('ticks off what exists', () => {
    const session = { engine: 'Selenium', readyAt: '2026-01-01T00:00:00Z' } as SessionDto
    expect(
      done({
        projects: [{ archivedAt: null } as ProjectDto],
        nodes: [{ status: 'Online', capabilities: [] as string[] } as NodeDto],
        environments: [{ available: true } as EnvironmentDto],
        sessions: [session],
        keys: [{ status: 'Active' } as ApiKeyDto],
      }),
    ).toEqual(['project', 'node', 'environment', 'browser', 'key'])
  })

  it('does not count what never worked', () => {
    expect(
      done({
        projects: [{ archivedAt: '2026-01-01T00:00:00Z' } as ProjectDto],
        nodes: [{ status: 'Offline', capabilities: [] as string[] } as NodeDto],
        sessions: [{ engine: 'Android', readyAt: null } as SessionDto],
        keys: [{ status: 'Revoked' } as ApiKeyDto],
      }),
    ).toEqual([])
  })
})

describe('samples', () => {
  it.each(SAMPLE_KINDS)('%s names this server and no key', (kind) => {
    const code = sample(kind, { origin: 'https://lab.example', avd: 'pixel' })
    expect(code).toContain('https://lab.example')
    expect(code).not.toMatch(/clk_|your_avd/)
  })
})
