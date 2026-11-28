import { beforeEach, describe, expect, it, vi } from 'vitest'
import { tokenStore } from '../../lib/token'
import { runSecuritySimulation } from './api'

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })
}

describe('security api', () => {
  beforeEach(() => {
    tokenStore.clear()
    vi.unstubAllGlobals()
  })

  it('posts to the simulation endpoint with the bearer token', async () => {
    tokenStore.set('token-123')
    const payload = {
      probes: [{
        name: 'Forged JWT',
        status: 401,
        expected: 401,
        passed: true,
        detail: 'Rejected by JWT validation.',
        observedLabel: '401',
        expectedLabel: '401',
      }],
      rateLimitResponses: 45,
      executedAtUtc: '2026-11-28T12:00:00.000Z',
    }
    const fetchMock = vi.fn().mockResolvedValue(jsonResponse(payload))
    vi.stubGlobal('fetch', fetchMock)

    await expect(runSecuritySimulation()).resolves.toEqual(payload)

    expect(fetchMock.mock.calls[0]?.[0]).toBe('/api/security/simulate')
    const init = fetchMock.mock.calls[0]?.[1] as RequestInit
    expect(init.method).toBe('POST')
    expect(init.body).toBe('{}')
    expect(new Headers(init.headers).get('Authorization')).toBe('Bearer token-123')
  })
})
