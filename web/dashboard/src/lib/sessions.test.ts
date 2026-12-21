import { describe, expect, it } from 'vitest'
import { describeProblem } from '../api/client'
import type { SessionDto, SessionState } from '../api/types'
import { canStop, countSessions, formatDuration, parseRoute, reservedCpu, sessionControls, sessionName, sessionOutcome, sessionTitle } from './sessions'

const session = (state: SessionState) => ({ state }) as SessionDto

describe('session helpers', () => {
  it('counts active, queued and failed sessions', () => {
    const states: SessionState[] = ['Queued', 'Starting', 'Running', 'Completed', 'TimedOut', 'Cancelled']
    expect(countSessions(states.map(session))).toEqual({ active: 2, queued: 1, failed: 1 })
  })

  it.each<[SessionState, string]>([
    ['Completed', 'passed'],
    ['TimedOut', 'failed'],
    ['Cancelled', 'cancelled'],
    ['Running', 'open'],
  ])('outcome of %s is %s', (state, expected) => {
    expect(sessionOutcome(state)).toBe(expected)
  })

  it('offers controls only to people who can control the session', () => {
    const live = { state: 'Running', engine: 'Android', canControl: true } as SessionDto
    expect(sessionControls(live)).toEqual({ screenshot: true, android: true, browserView: false, stop: true })
    expect(Object.values(sessionControls({ ...live, canControl: false }))).toEqual([false, false, false, false])
    expect(sessionControls({ ...live, engine: 'Selenium' }).browserView).toBe(true)
    expect(Object.values(sessionControls({ ...live, state: 'Completed' }))).toEqual([false, false, false, false])
  })

  it('counts reserved CPU for open sessions on one node', () => {
    const on = (nodeId: string, state: SessionState, cpu: number) => ({ nodeId, state, cpu }) as SessionDto
    expect(reservedCpu([on('a', 'Running', 2), on('a', 'Completed', 4), on('b', 'Running', 8)], 'a')).toBe(2)
  })

  it.each<[SessionState, boolean]>([
    ['Starting', true],
    ['Running', true],
    ['Stopping', false],
    ['Completed', false],
  ])('stop button for %s: %s', (state, expected) => {
    expect(canStop(state)).toBe(expected)
  })

  it.each([
    ['2026-12-13T10:00:45Z', '45s'],
    ['2026-12-13T10:12:05Z', '12m 05s'],
    ['2026-12-13T12:03:00Z', '2h 03m'],
  ])('duration to %s is %s', (to, expected) => {
    expect(formatDuration('2026-12-13T10:00:00Z', to)).toBe(expected)
  })

  it('tells Android sessions from browser sessions', () => {
    const browser = { browser: 'chrome', browserVersion: '159' } as SessionDto
    expect(sessionTitle(browser)).toBe('Chrome 159')
    expect(sessionName(browser)).toBe('Chrome 159')
    expect(sessionName({ ...browser, testName: 'Checkout' })).toBe('Checkout')
    const android = { avdName: 'crosslab_pixel', emulatorInstanceId: null, adbSerial: null }
    expect(sessionTitle({ ...browser, browser: 'android', browserVersion: '', android })).toBe('Android · crosslab_pixel')
  })

  it('parses routes', () => {
    expect(parseRoute('')).toEqual({ page: 'overview' })
    expect(parseRoute('#/sessions')).toEqual({ page: 'sessions' })
    expect(parseRoute('#/sessions/abc')).toEqual({ page: 'session', id: 'abc' })
    expect(parseRoute('#/new/chrome')).toEqual({ page: 'new', environmentId: 'chrome' })
    expect(parseRoute('#/runs')).toEqual({ page: 'runs' })
    expect(parseRoute('#/start')).toEqual({ page: 'start' })
    expect(parseRoute('#/runs/b/compare/a')).toEqual({ page: 'compare', id: 'b', base: 'a' })
    expect(parseRoute('#/runs/run-1')).toEqual({ page: 'run', id: 'run-1' })
  })

  it('prefers field errors in problem responses', () => {
    expect(describeProblem(400, { title: 'Invalid', errors: { Mode: ['Mode is wrong.'] } })).toBe('Mode is wrong.')
    expect(describeProblem(429, { detail: 'Too many.' })).toBe('Too many.')
    expect(describeProblem(500, null)).toBe('Request failed (500)')
  })
})
