import { beforeEach, describe, expect, it, vi } from 'vitest'
import { api, ApiError, AUTH_UPDATED_EVENT, UNAUTHORIZED_EVENT } from './apiClient'
import { tokenStore } from './token'
import type { AuthResponse } from './types'

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })
}

function authResponse(accessToken: string): AuthResponse {
  return {
    accessToken,
    expiresAt: '2030-01-01T00:00:00.000Z',
    tenant: { id: 'tenant-1', name: 'Tenant', slug: 'tenant' },
    user: {
      id: 'user-1',
      tenantId: 'tenant-1',
      email: 'user@example.test',
      displayName: 'User',
      isTenantAdmin: true,
    },
  }
}

describe('apiClient', () => {
  beforeEach(() => {
    tokenStore.clear()
    vi.unstubAllGlobals()
  })

  it('attaches the bearer token and parses a JSON response', async () => {
    tokenStore.set('token-123')
    const fetchMock = vi.fn().mockResolvedValue(jsonResponse({ ok: true }))
    vi.stubGlobal('fetch', fetchMock)

    await expect(api.get<{ ok: boolean }>('/projects')).resolves.toEqual({ ok: true })

    expect(fetchMock).toHaveBeenCalledOnce()
    expect(fetchMock.mock.calls[0]?.[0]).toBe('/api/projects')
    const init = fetchMock.mock.calls[0]?.[1] as RequestInit
    expect(new Headers(init.headers).get('Authorization')).toBe('Bearer token-123')
  })

  it('turns ProblemDetails into an ApiError', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(jsonResponse({
      title: 'Validation failed',
      errors: { Name: ['The Name field is required.'] },
    }, 400)))

    await expect(api.post('/projects', {})).rejects.toMatchObject({
      status: 400,
      message: 'Validation failed',
      errors: { Name: ['The Name field is required.'] },
    })
  })

  it('refreshes the access token once and retries the original request', async () => {
    tokenStore.set('expired-token')
    const updated = vi.fn()
    window.addEventListener(AUTH_UPDATED_EVENT, updated)
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(jsonResponse({ title: 'Unauthorized' }, 401))
      .mockResolvedValueOnce(jsonResponse(authResponse('fresh-token')))
      .mockResolvedValueOnce(jsonResponse({ ok: true }))
    vi.stubGlobal('fetch', fetchMock)

    await expect(api.get<{ ok: boolean }>('/projects')).resolves.toEqual({ ok: true })

    expect(fetchMock).toHaveBeenCalledTimes(3)
    expect(fetchMock.mock.calls[1]?.[0]).toBe('/api/auth/refresh')
    const refreshInit = fetchMock.mock.calls[1]?.[1] as RequestInit
    expect(new Headers(refreshInit.headers).get('X-Requested-With')).toBe('SaasTenant.Web')
    expect(refreshInit.credentials).toBe('include')

    const retryInit = fetchMock.mock.calls[2]?.[1] as RequestInit
    expect(new Headers(retryInit.headers).get('Authorization')).toBe('Bearer fresh-token')
    expect(tokenStore.get()).toBe('fresh-token')
    expect(updated).toHaveBeenCalledOnce()
    window.removeEventListener(AUTH_UPDATED_EVENT, updated)
  })

  it('clears the token and emits an event when refresh also fails', async () => {
    tokenStore.set('expired-token')
    const listener = vi.fn()
    window.addEventListener(UNAUTHORIZED_EVENT, listener)
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(jsonResponse({ title: 'Unauthorized' }, 401))
      .mockResolvedValueOnce(jsonResponse({ title: 'Unauthorized' }, 401))
    vi.stubGlobal('fetch', fetchMock)

    await expect(api.get('/projects')).rejects.toBeInstanceOf(ApiError)

    expect(tokenStore.get()).toBeNull()
    expect(listener).toHaveBeenCalledOnce()
    window.removeEventListener(UNAUTHORIZED_EVENT, listener)
  })

  it('sends the CSRF header when logging out', async () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 204 }))
    vi.stubGlobal('fetch', fetchMock)

    await expect(api.logout()).resolves.toBeUndefined()

    expect(fetchMock.mock.calls[0]?.[0]).toBe('/api/auth/logout')
    const init = fetchMock.mock.calls[0]?.[1] as RequestInit
    expect(new Headers(init.headers).get('X-Requested-With')).toBe('SaasTenant.Web')
    expect(init.credentials).toBe('include')
  })

  it('returns undefined for a 204 response', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 204 })))

    await expect(api.delete<void>('/projects/some-id')).resolves.toBeUndefined()
  })
})
