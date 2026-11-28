import { beforeEach, describe, expect, it } from 'vitest'
import { decodeJwt, tokenStore } from './token'

function makeToken(payload: Record<string, unknown>): string {
  const encoded = btoa(JSON.stringify(payload))
    .replace(/\+/g, '-')
    .replace(/\//g, '_')
    .replace(/=+$/, '')
  return `header.${encoded}.signature`
}

describe('token helpers', () => {
  beforeEach(() => sessionStorage.clear())

  it('stores, reads and clears the access token', () => {
    expect(tokenStore.get()).toBeNull()

    tokenStore.set('token-123')
    expect(tokenStore.get()).toBe('token-123')

    tokenStore.clear()
    expect(tokenStore.get()).toBeNull()
  })

  it('decodes the JWT payload', () => {
    const token = makeToken({ sub: 'user-1', tenant_id: 'tenant-1', exp: 123 })

    expect(decodeJwt(token)).toMatchObject({
      sub: 'user-1',
      tenant_id: 'tenant-1',
      exp: 123,
    })
  })

  it('rejects a malformed token', () => {
    expect(() => decodeJwt('not-a-jwt')).toThrow('Invalid JWT')
  })
})
