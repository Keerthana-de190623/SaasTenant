import { beforeEach, describe, expect, it, vi } from 'vitest'
import { api, ApiError, UNAUTHORIZED_EVENT } from './apiClient'
import { tokenStore } from './token'

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })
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

  it('clears the token and emits an event on 401', async () => {
    tokenStore.set('expired-token')
    const listener = vi.fn()
    window.addEventListener(UNAUTHORIZED_EVENT, listener)
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(jsonResponse({ title: 'Unauthorized' }, 401)))

    await expect(api.get('/projects')).rejects.toBeInstanceOf(ApiError)

    expect(tokenStore.get()).toBeNull()
    expect(listener).toHaveBeenCalledOnce()
    window.removeEventListener(UNAUTHORIZED_EVENT, listener)
  })

  it('returns undefined for a 204 response', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 204 })))

    await expect(api.delete<void>('/projects/some-id')).resolves.toBeUndefined()
  })
})
