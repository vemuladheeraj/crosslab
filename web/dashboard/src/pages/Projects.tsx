import { useState, type FormEvent } from 'react'
import { admin } from '../api/auth'
import type { ProjectDto } from '../api/types'
import { Empty, ErrorBox, PageHeader, Section, buttonClass, fieldClass, secondaryButtonClass } from '../components/ui'
import { useAuth } from '../lib/auth'
import { formatDateTime } from '../lib/format'
import { useAction, useResource } from '../lib/useResource'

export function Projects() {
  const { can } = useAuth()
  const projects = useResource(admin.projects)
  const action = useAction()
  const manage = can('projects:manage')
  const [name, setName] = useState('')
  const [description, setDescription] = useState('')
  const [limit, setLimit] = useState('')

  const create = (event: FormEvent) => {
    event.preventDefault()
    void action.run(async () => {
      await admin.createProject({ name, description: description || null, maxConcurrentSessions: limit ? Number(limit) : null })
      setName('')
      setDescription('')
      setLimit('')
    }, projects.reload)
  }

  const toggleArchive = (p: ProjectDto) =>
    void action.run(
      () => admin.updateProject(p.id, { name: p.name, description: p.description, maxConcurrentSessions: p.maxConcurrentSessions, archived: !p.archivedAt }),
      projects.reload,
    )

  return (
    <>
      <PageHeader title="Projects">
        Projects group sessions, runs, keys and reservations. Developers, testers and viewers can be limited to some projects.
      </PageHeader>
      {(projects.error || action.error) && <ErrorBox>{projects.error ?? action.error}</ErrorBox>}
      {projects.data?.length === 0 ? (
        <Empty title="No projects you can see" />
      ) : (
        <table className="data-table">
          <thead>
            <tr>
              <th>Project</th>
              <th className="hidden sm:table-cell">Session limit</th>
              <th className="hidden sm:table-cell">Created</th>
              {manage && <th>Actions</th>}
            </tr>
          </thead>
          <tbody>
            {projects.data?.map((p) => (
              <tr key={p.id} className={p.archivedAt ? 'text-ink-soft' : undefined}>
                <td className="w-full">
                  <div className="font-medium">
                    {p.name}
                    {p.archivedAt && ' (archived)'}
                  </div>
                  {p.description && <div className="text-ink-soft">{p.description}</div>}
                </td>
                <td className="hidden sm:table-cell">{p.maxConcurrentSessions ?? 'Organization limit'}</td>
                <td className="hidden whitespace-nowrap sm:table-cell">{formatDateTime(p.createdAt)}</td>
                {manage && (
                  <td>
                    <button type="button" className={secondaryButtonClass} disabled={action.busy} onClick={() => toggleArchive(p)}>
                      {p.archivedAt ? 'Restore' : 'Archive'}
                    </button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {manage && (
        <Section title="New project">
          <form className="flex flex-wrap items-end gap-3" onSubmit={create}>
            <label className="space-y-1">
              <span className="block font-medium">Name</span>
              <input className={`${fieldClass} w-56`} required maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
            </label>
            <label className="space-y-1">
              <span className="block font-medium">Description</span>
              <input className={`${fieldClass} w-72`} maxLength={500} value={description} onChange={(e) => setDescription(e.target.value)} />
            </label>
            <label className="space-y-1">
              <span className="block font-medium">Concurrent sessions</span>
              <input className={`${fieldClass} w-28`} type="number" min={1} max={1000} placeholder="No limit" value={limit} onChange={(e) => setLimit(e.target.value)} />
            </label>
            <button className={buttonClass} disabled={action.busy}>
              Create
            </button>
          </form>
        </Section>
      )}
    </>
  )
}
