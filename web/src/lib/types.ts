export type Tenant = {
  id: string
  name: string
  slug: string
}

export type User = {
  id: string
  tenantId: string
  email: string
  displayName: string
  isTenantAdmin: boolean
}

export type AuthResponse = {
  accessToken: string
  expiresAt: string
  tenant: Tenant
  user: User
}

export type CurrentUserResponse = {
  user: User
  tenant: Tenant
}

export type ProjectStatus = 'Active' | 'OnHold' | 'Completed' | 'Archived'

export type Project = {
  id: string
  tenantId: string
  name: string
  description: string | null
  status: ProjectStatus
  createdAtUtc: string
  updatedAtUtc: string | null
  rowVersion: string
}

export type AuditLog = {
  id: string
  actorUserId: string
  actorEmail: string
  action: string
  entityType: string
  entityId: string
  correlationId: string | null
  ipAddress: string | null
  createdAtUtc: string
}

export type SecurityProbeResult = {
  name: string
  status: number
  expected: number
  passed: boolean
  detail: string
  observedLabel: string
  expectedLabel: string
}

export type SecuritySimulationResult = {
  probes: SecurityProbeResult[]
  rateLimitResponses: number
  executedAtUtc: string
}

export type PagedResult<T> = {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
}

export type RegisterPayload = {
  tenantName: string
  slug: string
  email: string
  password: string
  displayName?: string
}

export type LoginPayload = {
  email: string
  password: string
}

export type CreateProjectPayload = {
  name: string
  description: string | null
  status: ProjectStatus
}

export type UpdateProjectPayload = CreateProjectPayload
