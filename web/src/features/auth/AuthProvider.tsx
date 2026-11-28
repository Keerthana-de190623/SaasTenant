import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import { queryClient } from '../../app/queryClient'
import { api, UNAUTHORIZED_EVENT } from '../../lib/apiClient'
import { decodeJwt, tokenStore } from '../../lib/token'
import type {
  AuthResponse,
  CurrentUserResponse,
  LoginPayload,
  RegisterPayload,
} from '../../lib/types'

type AuthContextValue = {
  auth: AuthResponse | null
  isLoading: boolean
  login: (payload: LoginPayload) => Promise<void>
  register: (payload: RegisterPayload) => Promise<void>
  logout: () => void
}

const AuthContext = createContext<AuthContextValue | null>(null)

function authFromToken(token: string, current: CurrentUserResponse): AuthResponse {
  const claims = decodeJwt(token)
  const expiresAt = typeof claims.exp === 'number'
    ? new Date(claims.exp * 1000).toISOString()
    : new Date().toISOString()

  return {
    accessToken: token,
    expiresAt,
    tenant: current.tenant,
    user: current.user,
  }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [auth, setAuth] = useState<AuthResponse | null>(null)
  const [isLoading, setIsLoading] = useState(true)

  useEffect(() => {
    const handleUnauthorized = () => {
      tokenStore.clear()
      queryClient.clear()
      setAuth(null)
    }
    window.addEventListener(UNAUTHORIZED_EVENT, handleUnauthorized)
    return () => window.removeEventListener(UNAUTHORIZED_EVENT, handleUnauthorized)
  }, [])

  useEffect(() => {
    let active = true

    async function restoreSession() {
      const token = tokenStore.get()
      if (!token) {
        setIsLoading(false)
        return
      }

      try {
        const current = await api.get<CurrentUserResponse>('/auth/me')
        if (active) {
          setAuth(authFromToken(token, current))
        }
      } catch {
        tokenStore.clear()
      } finally {
        if (active) {
          setIsLoading(false)
        }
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

  const logout = useCallback(() => {
    tokenStore.clear()
    queryClient.clear()
    setAuth(null)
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
