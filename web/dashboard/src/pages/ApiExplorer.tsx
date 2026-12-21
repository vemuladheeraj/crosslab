import { useMemo, useState } from 'react'
import { request } from '../api/http'
import { Code, Muted, Tabs } from '../components/Code'
import { ErrorBox, PageHeader, buttonClass, fieldClass } from '../components/ui'
import { buildUrl, curl, example, listOperations, type OpenApiDocument, type Operation, type Schema } from '../lib/openapi'
import { useResource } from '../lib/useResource'

const load = async (signal: AbortSignal): Promise<OpenApiDocument> => {
  const response = await request('/openapi/v1.json', { signal })
  if (!response.ok) throw new Error(`The API's description could not be loaded (${response.status}).`)
  return (await response.json()) as OpenApiDocument
}

/** The API's own description, with a form to try each operation as the signed-in person. */
export function ApiExplorer() {
  const { data, error } = useResource(load)
  const operations = useMemo(() => (data ? listOperations(data) : []), [data])
  const [search, setSearch] = useState('')
  const [selected, setSelected] = useState<string>()
  const words = search.toLowerCase().split(/\s+/)
  const visible = operations.filter((o) => words.every((w) => `${o.method} ${o.path} ${o.summary} ${o.tags?.[0]}`.toLowerCase().includes(w)))
  const operation = operations.find((o) => o.operationId === selected)

  return (
    <>
      <PageHeader title="API reference">
        {data && `Version ${data.info.version.split('+')[0]}. `}
        Programs use an API key. Requests from this page use your own sign-in, and no credential is shown or stored here.{' '}
        <a className="link" href="/openapi/v1.json">
          OpenAPI document
        </a>
      </PageHeader>
      {error && <ErrorBox>{error}</ErrorBox>}
      {data && (
        <div className="grid gap-10 xl:grid-cols-[22rem_minmax(0,1fr)]">
          <nav aria-label="Operations" className="space-y-4">
            <input className={fieldClass} type="search" aria-label="Search operations" placeholder="Search, e.g. stop session" value={search} onChange={(e) => setSearch(e.target.value)} />
            <div className="max-h-[70vh] space-y-4 overflow-y-auto">
              {[...new Set(visible.map((o) => o.tags?.[0] ?? 'Other'))].map((tag) => (
                <div key={tag}>
                  <h2 className="font-semibold">{tag}</h2>
                  <ul>
                    {visible
                      .filter((o) => (o.tags?.[0] ?? 'Other') === tag)
                      .map((o) => (
                        <li key={o.operationId}>
                          <button
                            type="button"
                            aria-current={o.operationId === selected ? 'true' : undefined}
                            className={`w-full rounded px-2 py-1 text-left hover:bg-raised ${o.operationId === selected ? 'bg-raised font-medium' : ''}`}
                            onClick={() => setSelected(o.operationId)}
                          >
                            <span className="inline-block w-14 font-mono text-xs text-ink-soft">{o.method}</span> {o.summary ?? o.path}
                          </button>
                        </li>
                      ))}
                  </ul>
                </div>
              ))}
              {visible.length === 0 && <Muted>No operation matches.</Muted>}
            </div>
          </nav>
          {operation ? <OperationView key={operation.operationId} document={data} operation={operation} /> : <Muted>Choose an operation to see its parameters and to try it.</Muted>}
        </div>
      )}
    </>
  )
}

function OperationView({ document, operation }: { document: OpenApiDocument; operation: Operation }) {
  const json = operation.requestBody?.content['application/json']?.schema
  const takesFile = operation.requestBody !== undefined && json === undefined
  const [values, setValues] = useState<Record<string, string>>({})
  const [body, setBody] = useState(() => (json ? JSON.stringify(example(document, json, true), null, 2) : ''))
  const [answer, setAnswer] = useState<{ status: number; text: string }>()
  const [error, setError] = useState<string>()
  const [busy, setBusy] = useState(false)
  const [view, setView] = useState<'Answer' | 'Request fields'>(json ? 'Request fields' : 'Answer')
  const parameters = operation.parameters?.filter((p) => p.in !== 'header') ?? []
  const success = Object.entries(operation.responses ?? {}).find(([code]) => code.startsWith('2'))
  const shape = view === 'Answer' ? success?.[1].content?.['application/json']?.schema : json
  let command: string | undefined
  try {
    command = curl(window.location.origin, operation, buildUrl(operation, values), body || undefined)
  } catch {
    // A path value is still missing.
  }

  const send = async () => {
    if (operation.method !== 'GET' && !window.confirm(`Send ${operation.method} ${operation.path}? It changes real data.`)) return
    setBusy(true)
    setError(undefined)
    setAnswer(undefined)
    try {
      if (body) JSON.parse(body)
      const response = await request(buildUrl(operation, values), {
        method: operation.method,
        headers: body ? { 'Content-Type': 'application/json' } : {},
        body: body || undefined,
      })
      const type = response.headers.get('Content-Type') ?? ''
      const text = /json|text/.test(type) ? await response.text() : response.status === 204 ? '' : `A file of type ${type}.`
      setAnswer({ status: response.status, text: /json/.test(type) ? JSON.stringify(JSON.parse(text), null, 2) : text })
    } catch (e) {
      setError(e instanceof SyntaxError ? `The body is not valid JSON: ${e.message}` : (e as Error).message)
    } finally {
      setBusy(false)
    }
  }

  return (
    <article className="min-w-0 space-y-6">
      <header>
        <h2 className="text-lg font-semibold">{operation.summary}</h2>
        <p className="font-mono text-xs break-all">
          {operation.method} {operation.path}
        </p>
        {operation.description && <p className="mt-2 max-w-prose text-ink-soft">{operation.description}</p>}
      </header>
      {parameters.map((p) => (
        <label key={p.name} className="block max-w-xl space-y-1">
          <span className="font-medium">{p.name}</span>{' '}
          <span className="text-ink-soft">
            {[p.schema?.type].flat().filter((t) => t !== 'null').join(' ')}
            {p.in === 'path' && ', required'} {p.description}
          </span>
          <input className={fieldClass} value={values[p.name] ?? ''} onChange={(e) => setValues({ ...values, [p.name]: e.target.value })} />
        </label>
      ))}
      {json && (
        <label className="block space-y-1">
          <span className="font-medium">Body</span>
          <textarea className={`${fieldClass} h-48 font-mono text-xs`} spellCheck={false} value={body} onChange={(e) => setBody(e.target.value)} />
        </label>
      )}
      {takesFile ? (
        <Muted>This operation takes a file. Use the command line, an SDK or curl with --data-binary for it.</Muted>
      ) : (
        <button type="button" className={buttonClass} disabled={busy} onClick={() => void send()}>
          {busy ? 'Sending…' : 'Send as me'}
        </button>
      )}
      {error && <ErrorBox>{error}</ErrorBox>}
      {answer && (
        <div role="status" className="space-y-2">
          <p className={`font-medium ${answer.status < 400 ? 'text-good' : 'text-bad'}`}>Status {answer.status}</p>
          {answer.text && <pre className="max-h-96 overflow-auto rounded bg-raised p-4 font-mono text-xs">{answer.text}</pre>}
        </div>
      )}
      {command && <Code label="curl command">{command}</Code>}
      <div className="space-y-4">
        {json && <Tabs label="Fields of" value={view} options={['Request fields', 'Answer']} onChange={setView} />}
        {shape ? <Fields document={document} schema={shape} /> : <Muted>The answer has no JSON body.</Muted>}
      </div>
    </article>
  )
}

const refName = (s: Schema) => s.$ref?.split('/').at(-1)

function typeName(s: Schema): string {
  const inner = s.oneOf?.find((o) => o.type !== 'null')
  if (inner) return `${typeName(inner)} or null`
  if (s.$ref) return refName(s)!
  const types = [s.type].flat().filter(Boolean)
  if (types.includes('array')) return `list of ${s.items ? typeName(s.items) : 'values'}`
  return `${types.filter((t) => t !== 'null').join(' ')}${s.format ? ` (${s.format})` : ''}${types.includes('null') ? ' or null' : ''}`
}

function Fields({ document, schema }: { document: OpenApiDocument; schema: Schema }) {
  const element = [schema.type].flat().includes('array') && schema.items ? schema.items : schema
  const target = document.components?.schemas?.[refName(element) ?? ''] ?? element
  return (
    <section className="space-y-2">
      <h3 className="font-semibold">{typeName(schema)}</h3>
      {target.description && <p className="max-w-prose text-ink-soft">{target.description}</p>}
      <dl className="divide-y divide-line border-y border-line">
        {Object.entries(target.properties ?? {}).map(([name, s]) => (
          <div key={name} className="grid gap-x-4 py-2 sm:grid-cols-[14rem_minmax(0,1fr)]">
            <dt className="font-mono text-xs">{name}</dt>
            <dd>
              <span className="text-ink-soft">
                {typeName(s)}
                {target.required?.includes(name) && ', required'}
              </span>
              {s.description && <div>{s.description}</div>}
            </dd>
          </div>
        ))}
      </dl>
    </section>
  )
}
