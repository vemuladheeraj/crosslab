import { describeProblem } from './client'
import { request } from './http'
import type {
  ApiKeyDto,
  AuditEventDto,
  AuthSessionDto,
  AuthStatusDto,
  CreateApiKeyRequest,
  CreateApiKeyResponse,
  CreateInvitationResponse,
  CreateReservationRequest,
  CurrentUserDto,
  DeviceDto,
  InvitationDto,
  InvitationPreviewDto,
  MemberDto,
  OrganizationDto,
  OverviewDto,
  PairingCodeDto,
  ProjectDto,
  RegisterRequest,
  ReservationDto,
  SaveProjectRequest,
  SecretLinkDto,
  SignInResponse,
  UpdateNodeRequest,
  UpdateOrganizationRequest,
  ArtifactListItemDto,
  NodeDto,
} from './types'

async function call<T>(method: string, path: string, body?: unknown, signal?: AbortSignal): Promise<T> {
  const response = await request(path, {
    method,
    signal,
    headers: body === undefined ? {} : { 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  const data: unknown = response.status === 204 ? null : await response.json().catch(() => null)
  if (!response.ok) throw new Error(describeProblem(response.status, data))
  return data as T
}

const get = <T>(path: string) => (signal?: AbortSignal) => call<T>('GET', path, undefined, signal)
const id = (value: string) => encodeURIComponent(value)

/** Sign-in and account calls. */
export const auth = {
  status: () => call<AuthStatusDto>('GET', '/api/v1/auth/status'),
  /** Undefined when nobody is signed in. */
  me: async (): Promise<CurrentUserDto | undefined> => {
    const response = await request('/api/v1/auth/me', {}, true)
    if (response.status === 401) return undefined
    const data: unknown = await response.json().catch(() => null)
    if (!response.ok) throw new Error(describeProblem(response.status, data))
    return data as CurrentUserDto
  },
  login: (email: string, password: string) => call<SignInResponse>('POST', '/api/v1/auth/login', { email, password }),
  register: (body: RegisterRequest) => call<SignInResponse>('POST', '/api/v1/auth/register', body),
  logout: () => call<unknown>('POST', '/api/v1/auth/logout'),
  forgotPassword: (email: string) => call<unknown>('POST', '/api/v1/auth/password/forgot', { email }),
  resetPassword: (token: string, newPassword: string) =>
    call<unknown>('POST', '/api/v1/auth/password/reset', { token, newPassword }),
  changePassword: (currentPassword: string, newPassword: string) =>
    call<unknown>('POST', '/api/v1/auth/password', { currentPassword, newPassword }),
  updateProfile: (displayName: string) => call<unknown>('PATCH', '/api/v1/auth/me', { displayName }),
  previewInvitation: (token: string) => call<InvitationPreviewDto>('POST', '/api/v1/auth/invitations/preview', { token }),
  acceptInvitation: (token: string) => call<unknown>('POST', '/api/v1/auth/invitations/accept', { token }),
  signIns: get<AuthSessionDto[]>('/api/v1/auth/sessions'),
  endSignIn: (signInId: string) => call<unknown>('DELETE', `/api/v1/auth/sessions/${id(signInId)}`),
}

/** Organization, team, keys, projects, reservations, audit and fleet calls. */
export const admin = {
  createOrganization: (name: string) => call<OrganizationDto>('POST', '/api/v1/organizations', { name }),
  organization: get<OrganizationDto>('/api/v1/organization'),
  updateOrganization: (body: UpdateOrganizationRequest) => call<OrganizationDto>('PUT', '/api/v1/organization', body),
  transferOwnership: (userId: string) => call<unknown>('POST', '/api/v1/organization/transfer', { userId }),
  members: get<MemberDto[]>('/api/v1/organization/members'),
  changeRole: (userId: string, role: string) => call<MemberDto>('PUT', `/api/v1/organization/members/${id(userId)}/role`, { role }),
  setMemberProjects: (userId: string, projectIds: string[]) =>
    call<MemberDto>('PUT', `/api/v1/organization/members/${id(userId)}/projects`, { projectIds }),
  removeMember: (userId: string) => call<unknown>('DELETE', `/api/v1/organization/members/${id(userId)}`),
  invitations: get<InvitationDto[]>('/api/v1/organization/invitations'),
  invite: (email: string, role: string, projectIds?: string[]) =>
    call<CreateInvitationResponse>('POST', '/api/v1/organization/invitations', { email, role, projectIds }),
  revokeInvitation: (invitationId: string) => call<unknown>('DELETE', `/api/v1/organization/invitations/${id(invitationId)}`),
  projects: get<ProjectDto[]>('/api/v1/projects'),
  createProject: (body: SaveProjectRequest) => call<ProjectDto>('POST', '/api/v1/projects', body),
  updateProject: (projectId: string, body: SaveProjectRequest) => call<ProjectDto>('PUT', `/api/v1/projects/${id(projectId)}`, body),
  keys: get<ApiKeyDto[]>('/api/v1/api-keys'),
  createKey: (body: CreateApiKeyRequest) => call<CreateApiKeyResponse>('POST', '/api/v1/api-keys', body),
  revokeKey: (keyId: string) => call<unknown>('DELETE', `/api/v1/api-keys/${id(keyId)}`),
  reservations: get<ReservationDto[]>('/api/v1/reservations'),
  reserve: (body: CreateReservationRequest) => call<ReservationDto>('POST', '/api/v1/reservations', body),
  cancelReservation: (reservationId: string) => call<unknown>('DELETE', `/api/v1/reservations/${id(reservationId)}`),
  audit: (action?: string) => get<AuditEventDto[]>(`/api/v1/audit?limit=200${action ? `&action=${id(action)}` : ''}`),
  overview: get<OverviewDto>('/api/v1/overview'),
  devices: get<DeviceDto[]>('/api/v1/devices'),
  artifacts: (kind?: string) => get<ArtifactListItemDto[]>(`/api/v1/artifacts?limit=100${kind ? `&kind=${id(kind)}` : ''}`),
  pairingCode: () => call<PairingCodeDto>('POST', '/api/v1/nodes/pairing-codes'),
  updateNode: (nodeId: string, body: UpdateNodeRequest) => call<NodeDto>('PATCH', `/api/v1/nodes/${id(nodeId)}`, body),
  nodeAction: (nodeId: string, action: 'drain' | 'undrain' | 'maintenance' | 'rotate' | 'revoke') =>
    call<NodeDto>('POST', `/api/v1/nodes/${id(nodeId)}/${action}`),
  resetLink: (userId: string) => call<SecretLinkDto>('POST', `/api/v1/users/${id(userId)}/reset-link`),
}
