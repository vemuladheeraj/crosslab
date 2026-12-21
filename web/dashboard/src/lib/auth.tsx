import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react'
import { auth } from '../api/auth'
import { currentOrganization, onSignedOut, selectOrganization } from '../api/http'
import type { AuthStatusDto, CurrentUserDto } from '../api/types'

export interface AuthState {
  status?: AuthStatusDto
  me?: CurrentUserDto
  /** Undefined while the first answer is pending. */
  signedIn?: boolean
  error?: string
  reload: () => Promise<void>
  switchOrganization: (id: string) => Promise<void>
  signOut: () => Promise<void>
  can: (permission: string) => boolean
}

const AuthContext = createContext<AuthState | undefined>(undefined)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<AuthStatusDto>()
  const [me, setMe] = useState<CurrentUserDto>()
  const [signedIn, setSignedIn] = useState<boolean>()
  const [error, setError] = useState<string>()

  const reload = useCallback(async () => {
    try {
      setStatus(await auth.status())
      const result = await auth.me()
      if (!result) {
        setMe(undefined)
        setSignedIn(false)
        return
      }

      // A remembered organization the person no longer belongs to falls back to the server's choice.
      const remembered = currentOrganization()
      if (remembered && !result.organizations.some((o) => o.organizationId === remembered)) {
        selectOrganization(null)
        setMe(await auth.me())
      } else {
        setMe(result)
      }
      if (!remembered && result.organizationId) selectOrganization(result.organizationId)
      setSignedIn(true)
      setError(undefined)
    } catch (e) {
      setError((e as Error).message)
    }
  }, [])

  useEffect(() => {
    void reload()
    return onSignedOut(() => {
      setSignedIn(false)
      setMe(undefined)
    })
  }, [reload])

  const switchOrganization = useCallback(
    async (id: string) => {
      selectOrganization(id)
      await reload()
    },
    [reload],
  )

  const signOut = useCallback(async () => {
    await auth.logout().catch(() => undefined)
    selectOrganization(null)
    setMe(undefined)
    setSignedIn(false)
  }, [])

  const can = useCallback((permission: string) => me?.permissions.includes(permission) ?? false, [me])

  return (
    <AuthContext.Provider value={{ status, me, signedIn, error, reload, switchOrganization, signOut, can }}>
      {children}
    </AuthContext.Provider>
  )
}

export function useAuth(): AuthState {
  const state = useContext(AuthContext)
  if (!state) throw new Error('useAuth needs an AuthProvider')
  return state
}
