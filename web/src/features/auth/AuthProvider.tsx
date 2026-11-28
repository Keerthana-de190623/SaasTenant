import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import { queryClient } from '../../app/queryClient'
import { api, AUTH_UPDATED_EVENT, UNAUTHORIZED_EVENT } from '../../lib/apiClient'
import { tokenStore } from '../../lib/token'
import type {
  AuthResponse,
  LoginPayload,
  RegisterPayload,
} from '../../lib/types'

type AuthContextValue = {
  auth: AuthResponse | null
  isLoading: boolean
  login: (payload: LoginPayload) => Promise<void>
  register: (payload: RegisterPayload) => Promise<void>
  logout: () => Promise<void>
}

const AuthContext = createContext<AuthContextValue | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [auth, setAuth] = useState<AuthResponse | null>(null)
  const [isLoading, setIsLoading] = useState(true)

  useEffect(() => {
    const handleUnauthorized = () => {
      tokenStore.clear()
      queryClient.clear()
      setAuth(null)
    }
    const handleUpdated = (event: Event) => {
      const session = (event as CustomEvent<AuthResponse>).detail
      if (session?.accessToken) setAuth(session)
    }

    window.addEventListener(UNAUTHORIZED_EVENT, handleUnauthorized)
    window.addEventListener(AUTH_UPDATED_EVENT, handleUpdated)
    return () => {
      window.removeEventListener(UNAUTHORIZED_EVENT, handleUnauthorized)
      window.removeEventListener(AUTH_UPDATED_EVENT, handleUpdated)
    }
  }, [])

  useEffect(() => {
    let active = true

    async function restoreSession() {
      // The refresh cookie is httpOnly, so the browser sends it automatically.
      // The access token itself is never persisted in browser storage.
      try {
        const session = await api.refresh()
        if (active) setAuth(session)
      } catch {
        // No active session (or the family was revoked); start anonymous.
      } finally {
        if (active) setIsLoading(false)
      }
    }

    void restoreSession()
    return () => { active = false }
  }, [])

  const login = useCallback(async (payload: LoginPayload) => {
    const result = await api.post<AuthResponse>('/auth/login', payload)
    tokenStore.set(result.accessToken)
    queryClient.clear()
    setAuth(result)
  }, [])

  const register = useCallback(async (payload: RegisterPayload) => {
    const result = await api.post<AuthResponse>('/auth/register', payload)
    tokenStore.set(result.accessToken)
    queryClient.clear()
    setAuth(result)
  }, [])

  const logout = useCallback(async () => {
    try {
      await api.logout()
    } catch {
      // Always clear local session state, even if the network call fails.
    } finally {
      tokenStore.clear()
      queryClient.clear()
      setAuth(null)
    }
  }, [])

  const value = useMemo<AuthContextValue>(
    () => ({ auth, isLoading, login, register, logout }),
    [auth, isLoading, login, register, logout],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext)
  if (!context) {
    throw new Error('useAuth must be used inside an AuthProvider')
  }
  return context
}
