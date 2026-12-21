import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { onSignedOut, request, selectOrganization, withOrganization } from './http'

const calls: { url: string; headers: Headers }[] = []

function respond(...statuses: number[]) {
  const queue = [...statuses]
  vi.stubGlobal(
    'fetch',
    vi.fn((url: string, init?: RequestInit) => {
      calls.push({ url, headers: new Headers(init?.headers) })
      return Promise.resolve(new Response('{}', { status: queue.shift() ?? 200 }))
    }),
  )
}

describe('request', () => {
  beforeEach(() => {
    calls.length = 0
    selectOrganization(null)
  })
  afterEach(() => vi.unstubAllGlobals())

  it('sends the CSRF header and the selected organization', async () => {
    respond(200)
    selectOrganization('org-1')
    await request('/api/v1/sessions')
    expect(calls[0]!.headers.get('X-CrossLab-Csrf')).toBe('1')
    expect(calls[0]!.headers.get('X-CrossLab-Organization')).toBe('org-1')
  })

  it('renews an expired sign-in once and repeats the request', async () => {
    respond(401, 200, 200)
    const response = await request('/api/v1/sessions')
    expect(response.status).toBe(200)
    expect(calls.map((c) => c.url)).toEqual(['/api/v1/sessions', '/api/v1/auth/refresh', '/api/v1/sessions'])
  })

  it('reports the end of a sign-in when renewal fails', async () => {
    respond(401, 401)
    const ended = vi.fn()
    const stop = onSignedOut(ended)
    await request('/api/v1/nodes')
    stop()
    expect(ended).toHaveBeenCalledOnce()
  })

  it('does not try to renew a failed sign-in attempt', async () => {
    respond(401)
    await request('/api/v1/auth/login', { method: 'POST' })
    expect(calls).toHaveLength(1)
  })

  it('names the organization in links the browser follows itself', () => {
    selectOrganization('org 2')
    expect(withOrganization('/api/v1/sessions/1/artifacts/2')).toBe('/api/v1/sessions/1/artifacts/2?org=org%202')
  })
})
