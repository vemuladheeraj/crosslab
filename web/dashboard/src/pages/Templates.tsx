import { useState } from 'react'
import { api } from '../api/client'
import type { CreateSessionResponse, TemplateDto } from '../api/types'
import { Empty, ErrorBox, PageHeader, buttonClass, secondaryButtonClass } from '../components/ui'
import { useAuth } from '../lib/auth'
import { formatDateTime } from '../lib/format'
import { describeTemplate } from '../lib/templates'
import { useAction, useResource } from '../lib/useResource'

export function Templates({ onCreated }: { onCreated: (created: CreateSessionResponse) => void }) {
  const { can } = useAuth()
  const templates = useResource(api.templates)
  const action = useAction()
  const [starting, setStarting] = useState<string>()

  const start = (t: TemplateDto) => {
    setStarting(t.name)
    void action.run(async () => onCreated(await api.createSession({ template: `${t.name}@${t.version}` }))).then(() => setStarting(undefined))
  }

  return (
    <>
      <PageHeader
        title="Templates"
        actions={
          can('templates:manage') && (
            <a className={buttonClass} href="#/new">
              New template
            </a>
          )
        }
      >
        Named ways to start a session. Tests use them as <code className="font-mono text-xs">name</code> or, for a version that never changes,{' '}
        <code className="font-mono text-xs">name@3</code>.
      </PageHeader>
      {(templates.error ?? action.error) && <ErrorBox>{templates.error ?? action.error}</ErrorBox>}
      {templates.data?.length === 0 ? (
        <Empty title="No templates yet">
          Choose a browser and its settings on New session, then save them under a name at the end of the form.
        </Empty>
      ) : (
        <table className="data-table">
          <thead>
            <tr>
              <th>Template</th>
              <th className="hidden md:table-cell">Settings</th>
              <th className="hidden lg:table-cell">Saved</th>
              <th>
                <span className="sr-only">Actions</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {templates.data?.map((t) => (
              <tr key={t.name}>
                <td className="w-1/3">
                  <div className="font-medium">
                    {t.name} <span className="font-normal text-ink-soft">version {t.version}</span>
                  </div>
                  {t.definition.description && <div className="text-ink-soft">{t.definition.description}</div>}
                </td>
                <td className="hidden md:table-cell">{describeTemplate(t.definition)}</td>
                <td className="hidden whitespace-nowrap lg:table-cell">{t.createdAt ? formatDateTime(t.createdAt) : 'By the installation'}</td>
                <td>
                  <div className="flex justify-end gap-2">
                    {can('sessions:create') && (
                      <button type="button" className={secondaryButtonClass} disabled={action.busy} onClick={() => start(t)}>
                        {starting === t.name ? 'Starting…' : 'Start'}
                      </button>
                    )}
                    {can('templates:manage') && t.source === 'organization' && (
                      <button
                        type="button"
                        className={secondaryButtonClass}
                        disabled={action.busy}
                        onClick={() => {
                          if (window.confirm(`Delete ${t.name}? Tests that start sessions from it will fail.`)) {
                            void action.run(() => api.deleteTemplate(t.name), templates.reload)
                          }
                        }}
                      >
                        Delete
                      </button>
                    )}
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  )
}
