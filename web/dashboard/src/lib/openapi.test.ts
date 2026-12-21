import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'
import { buildUrl, curl, example, listOperations, type OpenApiDocument } from './openapi'

const document = JSON.parse(readFileSync(new URL('../../../../docs/api/openapi.v1.json', import.meta.url), 'utf8')) as OpenApiDocument
const find = (id: string) => listOperations(document).find((o) => o.operationId === id)!

describe('API reference', () => {
  it('lists every operation once', () => {
    const ids = listOperations(document).map((o) => o.operationId)
    expect(ids.length).toBeGreaterThan(80)
    expect(new Set(ids).size).toBe(ids.length)
  })

  it('has an example for every body', () => {
    for (const o of listOperations(document)) {
      const schema = o.requestBody?.content['application/json']?.schema
      if (schema) expect(example(document, schema, true), o.operationId).toBeTypeOf('object')
    }
  })

  it('fills in addresses', () => {
    expect(buildUrl(find('ListTestRuns'), { status: 'Failed', branch: ' ', limit: '5' })).toMatch(/^\/api\/v1\/runs\?limit=5&status=Failed$/)
    const get = listOperations(document).find((o) => o.path === '/api/v1/templates/{name}' && o.method === 'GET')!
    expect(() => buildUrl(get, {})).toThrow('Give a value for')
    expect(buildUrl(get, { [get.path.match(/\{(\w+)\}/)![1]!]: 'a/b' })).toBe('/api/v1/templates/a%2Fb')
  })

  it('writes curl commands without a key', () => {
    const text = curl('https://lab.example', find('CreateTestRun'), '/api/v1/runs', `{"name":"it's"}`)
    expect(text).toContain('Bearer $CROSSLAB_API_KEY')
    expect(text).toContain(`it'\\''s`)
  })
})
