// The access token is kept only in memory. XSS cannot read an httpOnly cookie,
// but anything in sessionStorage would be readable by injected script, so the
// refresh cookie is the only durable credential and this store is per page load.
let accessToken: string | null = null

export const tokenStore = {
  get(): string | null {
    return accessToken
  },
  set(token: string): void {
    accessToken = token
  },
  clear(): void {
    accessToken = null
  },
}

function base64UrlDecode(value: string): string {
  const padded = value.replace(/-/g, '+').replace(/_/g, '/').padEnd(Math.ceil(value.length / 4) * 4, '=')
  const bytes = Uint8Array.from(atob(padded), (character) => character.charCodeAt(0))
  return new TextDecoder().decode(bytes)
}

/** Decodes the JWT payload without verifying the signature (display only). */
export function decodeJwt(token: string): Record<string, unknown> {
  const parts = token.split('.')
  if (parts.length !== 3 || !parts[1]) {
    throw new Error('Invalid JWT')
  }
  const parsed: unknown = JSON.parse(base64UrlDecode(parts[1]))
  if (typeof parsed !== 'object' || parsed === null || Array.isArray(parsed)) {
    throw new Error('Invalid JWT payload')
  }
  return parsed as Record<string, unknown>
}
