const STORAGE_KEY = 'saastenant.access-token'

export const tokenStore = {
  get(): string | null {
    return sessionStorage.getItem(STORAGE_KEY)
  },
  set(token: string): void {
    sessionStorage.setItem(STORAGE_KEY, token)
  },
  clear(): void {
    sessionStorage.removeItem(STORAGE_KEY)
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
