import { useState } from 'react'
import type { FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '../auth/AuthProvider'
import { ApiError } from '../../lib/apiClient'
import type { CreateProjectPayload, Project, ProjectStatus } from '../../lib/types'
import { createProject, deleteProject, listProjects, updateProject } from './api'
import { ProjectForm } from './ProjectForm'

type ModalState = { mode: 'create' } | { mode: 'edit'; project: Project } | null

const statusStyles: Record<ProjectStatus, string> = {
  Active: 'bg-emerald-50 text-emerald-700',
  OnHold: 'bg-amber-50 text-amber-700',
  Completed: 'bg-indigo-50 text-indigo-700',
  Archived: 'bg-slate-100 text-slate-600',
}

function messageOf(error: unknown): string {
  if (error instanceof ApiError) return error.message
  if (error instanceof Error) return error.message
  return 'Something went wrong. Please try again.'
}

export function ProjectsPage() {
  const queryClient = useQueryClient()
  const { auth } = useAuth()
  const isAdmin = auth?.user.isTenantAdmin === true
  const [page, setPage] = useState(1)
  const [pageSize] = useState(10)
  const [searchInput, setSearchInput] = useState('')
  const [search, setSearch] = useState('')
  const [modal, setModal] = useState<ModalState>(null)
  const [actionError, setActionError] = useState<string | null>(null)

  const projectsQuery = useQuery({
    queryKey: ['projects', page, pageSize, search],
    queryFn: () => listProjects({ page, pageSize, search }),
  })

  const invalidateProjects = () => queryClient.invalidateQueries({ queryKey: ['projects'] })

  const createMutation = useMutation({
    mutationFn: createProject,
    onSuccess: async () => {
      await invalidateProjects()
      setModal(null)
    },
  })

  const updateMutation = useMutation({
    mutationFn: (payload: CreateProjectPayload) => {
      if (modal?.mode !== 'edit') {
        return Promise.reject(new Error('No project selected for editing.'))
      }
      return updateProject(modal.project.id, payload, modal.project.rowVersion)
    },
    onSuccess: async () => {
      await invalidateProjects()
      setModal(null)
    },
  })

  const deleteMutation = useMutation({
    mutationFn: (project: Project) => deleteProject(project.id, project.rowVersion),
    onSuccess: async () => {
      await invalidateProjects()
    },
  })

  const projects = projectsQuery.data?.items ?? []
  const totalCount = projectsQuery.data?.totalCount ?? 0
  const totalPages = Math.max(1, Math.ceil(totalCount / pageSize))
  const saving = createMutation.isPending || updateMutation.isPending

  function handleSearch(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setPage(1)
    setSearch(searchInput.trim())
  }

  async function handleFormSubmit(payload: CreateProjectPayload) {
    setActionError(null)
    try {
      if (modal?.mode === 'edit') {
        await updateMutation.mutateAsync(payload)
      } else {
        await createMutation.mutateAsync(payload)
      }
    } catch (error) {
      setActionError(messageOf(error))
    }
  }

  function handleDelete(project: Project) {
    if (!window.confirm(`Delete "${project.name}"? This cannot be undone.`)) {
      return
    }
    setActionError(null)
    deleteMutation.mutate(project, {
      onError: (error) => setActionError(messageOf(error)),
    })
  }

  return (
    <div>
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold text-slate-900">Projects</h1>
          <p className="mt-1 text-sm text-slate-500">
            Data in this view is visible only to your workspace.
          </p>
        </div>
        <button
          type="button"
          onClick={() => { setActionError(null); setModal({ mode: 'create' }) }}
          className="rounded-lg bg-indigo-600 px-4 py-2 text-sm font-semibold text-white hover:bg-indigo-500"
        >
          New project
        </button>
      </div>

      {actionError && (
        <div role="alert" className="mt-5 rounded-lg bg-red-50 px-4 py-3 text-sm text-red-700">
          {actionError}
        </div>
      )}

      <div className="mt-6 rounded-xl bg-white shadow-sm ring-1 ring-slate-200">
        <div className="border-b border-slate-200 p-4">
          <form onSubmit={handleSearch} className="flex gap-2">
            <input
              value={searchInput}
              onChange={(event) => setSearchInput(event.target.value)}
              placeholder="Search projects…"
              aria-label="Search projects"
              className="w-full max-w-sm rounded-lg border border-slate-300 px-3 py-2 text-sm outline-none focus:border-indigo-500 focus:ring-2 focus:ring-indigo-100"
            />
            <button
              type="submit"
              className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-600 hover:bg-slate-50"
            >
              Search
            </button>
            {search && (
              <button
                type="button"
                onClick={() => { setSearchInput(''); setSearch(''); setPage(1) }}
                className="text-sm font-medium text-indigo-600 hover:underline"
              >
                Clear
              </button>
            )}
          </form>
        </div>

        {projectsQuery.isLoading ? (
          <div className="p-10 text-center text-sm text-slate-500">Loading projects…</div>
        ) : projectsQuery.isError ? (
          <div className="p-10 text-center">
            <p className="text-sm text-red-600">{messageOf(projectsQuery.error)}</p>
            <button
              type="button"
              onClick={() => void projectsQuery.refetch()}
              className="mt-3 rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-600 hover:bg-slate-50"
            >
              Retry
            </button>
          </div>
        ) : projects.length === 0 ? (
          <div className="p-10 text-center text-sm text-slate-500">
            No projects yet. Create one to get started.
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <thead className="bg-slate-50 text-xs uppercase tracking-wide text-slate-500">
                <tr>
                  <th className="px-4 py-3 font-medium">Name</th>
                  <th className="px-4 py-3 font-medium">Status</th>
                  <th className="hidden px-4 py-3 font-medium md:table-cell">Description</th>
                  <th className="px-4 py-3 font-medium">Created</th>
                  <th className="px-4 py-3 text-right font-medium">Actions</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {projects.map((project) => (
                  <tr key={project.id} className="hover:bg-slate-50/60">
                    <td className="px-4 py-3 font-medium text-slate-900">{project.name}</td>
                    <td className="px-4 py-3">
                      <span className={`rounded-full px-2 py-1 text-xs font-medium ${statusStyles[project.status]}`}>
                        {project.status}
                      </span>
                    </td>
                    <td className="hidden max-w-xs truncate px-4 py-3 text-slate-500 md:table-cell">
                      {project.description ?? '—'}
                    </td>
                    <td className="px-4 py-3 text-slate-500">
                      {new Date(project.createdAtUtc).toLocaleDateString()}
                    </td>
                    <td className="px-4 py-3 text-right">
                      <button
                        type="button"
                        onClick={() => setModal({ mode: 'edit', project })}
                        className="mr-3 text-sm font-medium text-indigo-600 hover:underline"
                      >
                        Edit
                      </button>
                      {isAdmin && (
                        <button
                          type="button"
                          onClick={() => handleDelete(project)}
                          disabled={deleteMutation.isPending}
                          className="text-sm font-medium text-red-600 hover:underline disabled:opacity-50"
                        >
                          Delete
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}

        <div className="flex items-center justify-between border-t border-slate-200 px-4 py-3 text-sm text-slate-500">
          <span>{totalCount} project{totalCount === 1 ? '' : 's'}</span>
          <div className="flex items-center gap-3">
            <button
              type="button"
              onClick={() => setPage((current) => Math.max(1, current - 1))}
              disabled={page <= 1}
              className="rounded-lg border border-slate-300 px-3 py-1.5 font-medium text-slate-600 disabled:opacity-40"
            >
              Previous
            </button>
            <span>Page {page} of {totalPages}</span>
            <button
              type="button"
              onClick={() => setPage((current) => Math.min(totalPages, current + 1))}
              disabled={page >= totalPages}
              className="rounded-lg border border-slate-300 px-3 py-1.5 font-medium text-slate-600 disabled:opacity-40"
            >
              Next
            </button>
          </div>
        </div>
      </div>

      {modal && (
        <ProjectForm
          key={modal.mode === 'edit' ? modal.project.id : 'create'}
          initial={modal.mode === 'edit' ? modal.project : null}
          submitting={saving}
          onSubmit={handleFormSubmit}
          onCancel={() => setModal(null)}
        />
      )}
    </div>
  )
}
