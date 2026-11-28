import type { AuthResponse } from './types'
import { tokenStore } from './token'

export class ApiError extends Error {
  readonly status: number
  readonly errors?: Record<string, string[]>

  constructor(message: string, status: number, errors?: Record<string, string[]>) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.errors = errors
  }
}

type ProblemDetails = {
  title?: string
  detail?: string
  errors?: Record<string, string[]>
}

const baseUrl = import.meta.env.VITE_API_URL ?? '/api'
const csrfHeader = 'X-Requested-With'
const csrfValue = 'SaasTenant.Web'

export const UNAUTHORIZED_EVENT = 'auth:unauthorized'
export const AUTH_UPDATED_EVENT = 'auth:updated'

const noRefreshPaths = ['/auth/login', '/auth/register', '/auth/refresh', '/auth/logout']

let refreshInFlight: Promise<AuthResponse> | null = null

function emit(name: string, detail?: unknown): void {
  if (typeof window === 'undefined') return
  window.dispatchEvent(detail === undefined ? new Event(name) : new CustomEvent(name, { detail }))
}

async function readProblem(response: Response): Promise<{ message: string; errors?: Record<string, string[]> }> {
  let message = `Request failed (${response.status}).`
  let errors: Record<string, string[]> | undefined
  try {
    const problem = (await response.json()) as ProblemDetails
    message = problem.detail ?? problem.title ?? message
    errors = problem.errors
  } catch {
    // Non-JSON error body: keep the generic message.
  }
  return { message, errors }
}

function shouldRefresh(path: string): boolean {
  return !noRefreshPaths.some((candidate) => path === candidate || path.startsWith(`${candidate}?`))
}

async function performRefresh(): Promise<AuthResponse> {
  let response: Response
  try {
    response = await fetch(`${baseUrl}/auth/refresh`, {
      method: 'POST',
      credentials: 'include',
      headers: { [csrfHeader]: csrfValue, 'Content-Type': 'application/json' },
      body: JSON.stringify({}),
    })
  } catch {
    throw new ApiError('Cannot reach the server. Check your connection and try again.', 0)
  }

  if (!response.ok) {
    const problem = await readProblem(response)
    throw new ApiError(problem.message, response.status, problem.errors)
  }

  const auth = (await response.json()) as AuthResponse
  tokenStore.set(auth.accessToken)
  emit(AUTH_UPDATED_EVENT, auth)
  return auth
}

/** One shared refresh request even when several API calls get 401 together. */
export function refreshSession(): Promise<AuthResponse> {
  if (!refreshInFlight) {
    refreshInFlight = performRefresh().finally(() => {
      refreshInFlight = null
    })
  }
  return refreshInFlight
}

async function request<T>(path: string, init: RequestInit = {}, canRefresh = true): Promise<T> {
  async function send(): Promise<Response> {
    const headers = new Headers(init.headers)
    if (init.body !== undefined && !headers.has('Content-Type')) {
      headers.set('Content-Type', 'application/json')
    }

    const token = tokenStore.get()
    if (token) {
      headers.set('Authorization', `Bearer ${token}`)
    }

    try {
      return await fetch(`${baseUrl}${path}`, { ...init, headers, credentials: 'include' })
    } catch {
      throw new ApiError('Cannot reach the server. Check your connection and try again.', 0)
    }
  }

  let response = await send()

  if (response.status === 401 && canRefresh && shouldRefresh(path)) {
    try {
      await refreshSession()
      response = await send()
      if (response.status === 401) {
        tokenStore.clear()
        emit(UNAUTHORIZED_EVENT)
      }
    } catch {
      tokenStore.clear()
      emit(UNAUTHORIZED_EVENT)
    }
  }

  if (!response.ok) {
    const problem = await readProblem(response)
    throw new ApiError(problem.message, response.status, problem.errors)
  }

  if (response.status === 204) {
    return undefined as T
  }

  return (await response.json()) as T
}

export const api = {
  get: <T>(path: string): Promise<T> => request<T>(path),
  post: <T>(path: string, body: unknown, headers?: HeadersInit): Promise<T> =>
    request<T>(path, { method: 'POST', body: JSON.stringify(body), headers }),
  put: <T>(path: string, body: unknown, headers?: HeadersInit): Promise<T> =>
    request<T>(path, { method: 'PUT', body: JSON.stringify(body), headers }),
  delete: <T>(path: string, headers?: HeadersInit): Promise<T> =>
    request<T>(path, { method: 'DELETE', headers }),
  refresh: (): Promise<AuthResponse> => refreshSession(),
  logout: (): Promise<void> => request<void>('/auth/logout', {
    method: 'POST',
    headers: { [csrfHeader]: csrfValue },
    body: JSON.stringify({}),
  }),
}
