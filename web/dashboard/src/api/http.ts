// Every API call goes through here: it adds the CSRF header the API requires for cookie sign-ins, names the
// selected organization, renews an expired access token once, and reports when the sign-in has ended.

const ORGANIZATION_KEY = 'crosslab.organization'
const NO_REFRESH = ['/api/v1/auth/login', '/api/v1/auth/register', '/api/v1/auth/refresh', '/api/v1/auth/logout']

// The organization id is not a secret; it only selects which of your organizations you are looking at.
let organizationId: string | null = readStoredOrganization()
let refreshing: Promise<boolean> | null = null
const signedOutListeners = new Set<() => void>()

function readStoredOrganization(): string | null {
  try {
    return localStorage.getItem(ORGANIZATION_KEY)
  } catch {
    return null
  }
}

export function currentOrganization(): string | null {
  return organizationId
}

export function selectOrganization(id: string | null) {
  organizationId = id
  try {
    if (id) localStorage.setItem(ORGANIZATION_KEY, id)
    else localStorage.removeItem(ORGANIZATION_KEY)
  } catch {
    // Storage can be disabled; the choice then lasts until the page is reloaded.
  }
}

/** Called when a request needed a sign-in and renewing it failed. */
export function onSignedOut(listener: () => void): () => void {
  signedOutListeners.add(listener)
  return () => signedOutListeners.delete(listener)
}

function renewSignIn(): Promise<boolean> {
  refreshing ??= fetch('/api/v1/auth/refresh', {
    method: 'POST',
    credentials: 'same-origin',
    headers: { Accept: 'application/json', 'X-CrossLab-Csrf': '1' },
  })
    .then((r) => r.ok)
    .catch(() => false)
    .finally(() => {
      refreshing = null
    })
  return refreshing
}

export async function request(path: string, init: RequestInit = {}, mayRenew = true): Promise<Response> {
  const headers = new Headers(init.headers)
  headers.set('X-CrossLab-Csrf', '1')
  if (!headers.has('Accept')) headers.set('Accept', 'application/json')
  if (organizationId && !headers.has('X-CrossLab-Organization')) headers.set('X-CrossLab-Organization', organizationId)
  const response = await fetch(path, { ...init, headers, credentials: 'same-origin' })
  if (response.status === 401 && mayRenew && !NO_REFRESH.some((p) => path.startsWith(p))) {
    if (await renewSignIn()) return request(path, init, false)
    signedOutListeners.forEach((listener) => listener())
  }
  return response
}

/** Adds the selected organization to a link the browser follows itself, such as a download. */
export function withOrganization(path: string): string {
  if (!organizationId) return path
  return `${path}${path.includes('?') ? '&' : '?'}org=${encodeURIComponent(organizationId)}`
}
