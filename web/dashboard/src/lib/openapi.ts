/** The parts of an OpenAPI 3.1 document that the reference page shows. */
export interface Schema {
  $ref?: string
  type?: string | string[]
  format?: string
  description?: string
  default?: unknown
  enum?: unknown[]
  items?: Schema
  properties?: Record<string, Schema>
  additionalProperties?: Schema | boolean
  required?: string[]
  oneOf?: Schema[]
}

export interface Parameter {
  name: string
  in: 'path' | 'query' | 'header'
  required?: boolean
  description?: string
  schema?: Schema
}

export interface Operation {
  method: string
  path: string
  operationId: string
  summary?: string
  description?: string
  tags?: string[]
  parameters?: Parameter[]
  requestBody?: { content: Record<string, { schema?: Schema }> }
  responses?: Record<string, { description?: string; content?: Record<string, { schema?: Schema }> }>
}

export interface OpenApiDocument {
  info: { title: string; version: string }
  tags?: { name: string }[]
  paths: Record<string, Record<string, Omit<Operation, 'method' | 'path'>>>
  components?: { schemas?: Record<string, Schema> }
}

export const listOperations = (document: OpenApiDocument): Operation[] =>
  Object.entries(document.paths).flatMap(([path, methods]) =>
    Object.entries(methods).map(([method, operation]) => ({ ...operation, method: method.toUpperCase(), path })),
  )

const resolve = (document: OpenApiDocument, schema: Schema): Schema =>
  schema.$ref ? (document.components?.schemas?.[schema.$ref.split('/').at(-1)!] ?? {}) : schema

/** An example value: required fields only for requests, so that it can be sent after filling them in. */
export function example(document: OpenApiDocument, schema: Schema, requiredOnly = false, depth = 0): unknown {
  const s = resolve(document, schema)
  const inner = s.oneOf?.find((o) => o.type !== 'null')
  if (inner) return example(document, inner, requiredOnly, depth)
  if (s.default !== undefined) return s.default
  const type = [s.type].flat().find((t) => t && t !== 'null')
  if (depth > 5) return null
  if (type === 'array') return s.items ? [example(document, s.items, requiredOnly, depth + 1)] : []
  if (type === 'object') {
    const names = Object.keys(s.properties ?? {}).filter((n) => !requiredOnly || s.required?.includes(n))
    return Object.fromEntries(names.map((n) => [n, example(document, s.properties![n]!, requiredOnly, depth + 1)]))
  }
  if (type === 'integer' || type === 'number') return 0
  if (type === 'boolean') return false
  if (s.format === 'uuid') return '00000000-0000-0000-0000-000000000000'
  if (s.format === 'date-time') return '2026-01-01T00:00:00Z'
  return ''
}

/** Fills in the path and query. Throws the name of a missing path value. */
export function buildUrl(operation: Operation, values: Record<string, string>): string {
  const path = operation.path.replace(/\{(\w+)\}/g, (_, name: string) => {
    const value = values[name]?.trim()
    if (!value) throw new Error(`Give a value for ${name}.`)
    return encodeURIComponent(value)
  })
  const query = new URLSearchParams()
  for (const p of operation.parameters ?? []) {
    const value = values[p.name]?.trim()
    if (p.in === 'query' && value) query.set(p.name, value)
  }
  return query.size > 0 ? `${path}?${query}` : path
}

/** The same request for a terminal. The key comes from the environment, never from this page. */
export function curl(origin: string, operation: Operation, url: string, body?: string): string {
  const lines = [`curl ${operation.method === 'GET' ? '' : `-X ${operation.method} `}'${origin}${url}'`, `-H "Authorization: Bearer $CROSSLAB_API_KEY"`]
  if (body) lines.push(`-H 'Content-Type: application/json'`, `-d '${body.replaceAll("'", `'\\''`)}'`)
  return lines.join(' \\\n  ')
}
