import { useState, type FormEvent } from 'react'
import { admin } from '../api/auth'
import type { SecretLinkDto } from '../api/types'
import { Empty, ErrorBox, PageHeader, Section, buttonClass, fieldClass, secondaryButtonClass } from '../components/ui'
import { useAuth } from '../lib/auth'
import { formatDateTime, formatRelative } from '../lib/format'
import { useAction, useResource } from '../lib/useResource'

export const ROLES = ['Owner', 'Admin', 'Developer', 'Tester', 'Viewer'] as const
const ROLE_HELP: Record<string, string> = {
  Owner: 'everything, including ownership',
  Admin: 'members, keys, nodes, settings and audit',
  Developer: 'sessions, runs, reservations and keys',
  Tester: 'sessions and runs',
  Viewer: 'read only',
}

export function Team() {
  const { me, can } = useAuth()
  const members = useResource(admin.members)
  const invitations = useResource(admin.invitations)
  const projects = useResource(admin.projects)
  const action = useAction()
  const manage = can('members:manage')
  const [email, setEmail] = useState('')
  const [role, setRole] = useState('Tester')
  const [link, setLink] = useState<SecretLinkDto>()

  const invite = (event: FormEvent) => {
    event.preventDefault()
    void action.run(async () => {
      const created = await admin.invite(email, role)
      setLink(created.link)
      setEmail('')
    }, invitations.reload)
  }

  const projectName = (id: string) => projects.data?.find((p) => p.id === id)?.name ?? 'a removed project'

  return (
    <>
      <PageHeader title="Team members">
        People in this organization and what their role allows. Roles are enforced by the server.
      </PageHeader>
      {(members.error || action.error) && <ErrorBox>{members.error ?? action.error}</ErrorBox>}

      <Section title="Members">
        {members.data && (
          <table className="data-table">
            <thead>
              <tr>
                <th>Person</th>
                <th>Role</th>
                <th className="hidden md:table-cell">Projects</th>
                <th className="hidden sm:table-cell">Last sign-in</th>
                {manage && <th>Actions</th>}
              </tr>
            </thead>
            <tbody>
              {members.data.map((m) => {
                const self = m.userId === me?.user.id
                return (
                  <tr key={m.userId}>
                    <td className="w-full">
                      <div className="font-medium">{m.displayName}</div>
                      <div className="text-ink-soft">
                        {m.email}
                        {m.status !== 'Active' && `, ${m.status.toLowerCase()}`}
                      </div>
                    </td>
                    <td>
                      {manage && !self && m.role !== 'Owner' ? (
                        <select
                          className={fieldClass}
                          aria-label={`Role of ${m.displayName}`}
                          value={m.role}
                          disabled={action.busy}
                          onChange={(e) => void action.run(() => admin.changeRole(m.userId, e.target.value), members.reload)}
                        >
                          {ROLES.filter((r) => r !== 'Owner').map((r) => (
                            <option key={r}>{r}</option>
                          ))}
                        </select>
                      ) : (
                        m.role
                      )}
                    </td>
                    <td className="hidden md:table-cell">
                      {m.role === 'Owner' || m.role === 'Admin' || m.projectIds.length === 0 ? 'All' : m.projectIds.map(projectName).join(', ')}
                    </td>
                    <td className="hidden whitespace-nowrap sm:table-cell">{m.lastLoginAt ? formatRelative(m.lastLoginAt) : 'Never'}</td>
                    {manage && (
                      <td className="whitespace-nowrap">
                        {!self && m.role !== 'Owner' && (
                          <button
                            type="button"
                            className={secondaryButtonClass}
                            disabled={action.busy}
                            onClick={() => {
                              if (window.confirm(`Remove ${m.displayName} from the organization? Their sessions stay; their API keys stop working.`)) {
                                void action.run(() => admin.removeMember(m.userId), members.reload)
                              }
                            }}
                          >
                            Remove
                          </button>
                        )}
                        {can('organization:own') && !self && m.role === 'Admin' && (
                          <button
                            type="button"
                            className={`${secondaryButtonClass} ml-2`}
                            disabled={action.busy}
                            onClick={() => {
                              if (window.confirm(`Make ${m.displayName} the owner? You become an admin.`)) {
                                void action.run(() => admin.transferOwnership(m.userId), () => window.location.reload())
                              }
                            }}
                          >
                            Make owner
                          </button>
                        )}
                      </td>
                    )}
                  </tr>
                )
              })}
            </tbody>
          </table>
        )}
        <p className="text-ink-soft">
          {ROLES.map((r) => (
            <span key={r} className="mr-4 inline-block">
              <span className="text-ink">{r}</span>: {ROLE_HELP[r]}
            </span>
          ))}
        </p>
      </Section>

      {manage && (
        <Section title="Invitations">
          <form className="flex flex-wrap items-end gap-3" onSubmit={invite}>
            <label className="space-y-1">
              <span className="block font-medium">Email</span>
              <input className={`${fieldClass} w-72`} type="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
            </label>
            <label className="space-y-1">
              <span className="block font-medium">Role</span>
              <select className={fieldClass} value={role} onChange={(e) => setRole(e.target.value)}>
                {ROLES.filter((r) => r !== 'Owner').map((r) => (
                  <option key={r}>{r}</option>
                ))}
              </select>
            </label>
            <button className={buttonClass} disabled={action.busy}>
              Invite
            </button>
          </form>
          {link && (
            <div className="rounded border border-line px-4 py-3">
              <p>
                {link.emailed ? 'The invitation was emailed. ' : 'Mail is not configured: send this link yourself. '}
                It works once, until {new Date(link.expiresAt).toLocaleString()}.
              </p>
              <input className={`${fieldClass} mt-2 w-full font-mono`} readOnly value={link.url} onFocus={(e) => e.target.select()} />
            </div>
          )}
          {invitations.data && invitations.data.length === 0 ? (
            <Empty title="No open invitations" />
          ) : (
            <ul className="divide-y divide-line border-y border-line">
              {invitations.data?.map((i) => (
                <li key={i.id} className="flex flex-wrap items-center justify-between gap-3 py-2">
                  <span>
                    {i.email}, {i.role.toLowerCase()}, <span className="text-ink-soft">{i.status.toLowerCase()}, expires {formatDateTime(i.expiresAt)}</span>
                  </span>
                  {i.status === 'Pending' && (
                    <button type="button" className={secondaryButtonClass} disabled={action.busy} onClick={() => void action.run(() => admin.revokeInvitation(i.id), invitations.reload)}>
                      Revoke
                    </button>
                  )}
                </li>
              ))}
            </ul>
          )}
        </Section>
      )}
    </>
  )
}
