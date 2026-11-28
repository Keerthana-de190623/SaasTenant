import { api } from '../../lib/apiClient'
import type { CreateProjectPayload, PagedResult, Project, UpdateProjectPayload } from '../../lib/types'

export type ListProjectsParams = {
  page: number
  pageSize: number
  search: string
}

export function listProjects(params: ListProjectsParams): Promise<PagedResult<Project>> {
  const query = new URLSearchParams({
    page: String(params.page),
    pageSize: String(params.pageSize),
  })
  if (params.search) {
    query.set('search', params.search)
  }
  return api.get<PagedResult<Project>>(`/projects?${query.toString()}`)
}

export function getProject(id: string): Promise<Project> {
  return api.get<Project>(`/projects/${id}`)
}

export function createProject(payload: CreateProjectPayload): Promise<Project> {
  return api.post<Project>('/projects', payload)
}

export function updateProject(id: string, payload: UpdateProjectPayload): Promise<Project> {
  return api.put<Project>(`/projects/${id}`, payload)
}

export function deleteProject(id: string): Promise<void> {
  return api.delete<void>(`/projects/${id}`)
}
