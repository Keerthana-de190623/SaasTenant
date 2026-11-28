import { api } from '../../lib/apiClient'
import type { AuditLog, PagedResult } from '../../lib/types'

export type ListAuditParams = {
  page: number
  pageSize: number
}

export function listAuditLogs(params: ListAuditParams): Promise<PagedResult<AuditLog>> {
  const query = new URLSearchParams({
    page: String(params.page),
    pageSize: String(params.pageSize),
  })
  return api.get<PagedResult<AuditLog>>(`/audit?${query.toString()}`)
}
