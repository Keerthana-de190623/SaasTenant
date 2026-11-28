import { useQuery } from '@tanstack/react-query'
import { ApiError } from '../../lib/apiClient'
import { useAuth } from '../auth/AuthProvider'
import { listAuditLogs } from './api'

function messageOf(error: unknown): string {
  if (error instanceof ApiError) return error.message
  if (error instanceof Error) return error.message
  return 'Something went wrong. Please try again.'
}

export function AuditPage() {
  const { auth } = useAuth()
  const isAdmin = auth?.user.isTenantAdmin === true

  const auditQuery = useQuery({
    queryKey: ['audit'],
    queryFn: () => listAuditLogs({ page: 1, pageSize: 100 }),
    enabled: isAdmin,
  })

  if (!isAdmin) {
    return (
      <div className="rounded-xl bg-white p-10 text-center shadow-sm ring-1 ring-slate-200">
        <p className="text-sm text-slate-600">Audit history is available to tenant admins only.</p>
      </div>
    )
  }

  const entries = auditQuery.data?.items ?? []

  return (
    <div>
      <h1 className="text-2xl font-bold text-slate-900">Audit log</h1>
      <p className="mt-1 text-sm text-slate-500">
        Changes made inside your workspace, written in the same transaction as the data.
      </p>

      <div className="mt-6 rounded-xl bg-white shadow-sm ring-1 ring-slate-200">
        {auditQuery.isLoading ? (
          <div className="p-10 text-center text-sm text-slate-500">Loading audit events…</div>
        ) : auditQuery.isError ? (
          <div className="p-10 text-center">
            <p className="text-sm text-red-600">{messageOf(auditQuery.error)}</p>
          </div>
        ) : entries.length === 0 ? (
          <div className="p-10 text-center text-sm text-slate-500">No changes recorded yet.</div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <thead className="bg-slate-50 text-xs uppercase tracking-wide text-slate-500">
                <tr>
                  <th className="px-4 py-3 font-medium">When</th>
                  <th className="px-4 py-3 font-medium">Actor</th>
                  <th className="px-4 py-3 font-medium">Action</th>
                  <th className="px-4 py-3 font-medium">Entity</th>
                  <th className="px-4 py-3 font-medium">Correlation</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {entries.map((entry) => (
                  <tr key={entry.id} className="hover:bg-slate-50/60">
                    <td className="px-4 py-3 text-slate-500">
                      {new Date(entry.createdAtUtc).toLocaleString()}
                    </td>
                    <td className="px-4 py-3 text-slate-700">{entry.actorEmail}</td>
                    <td className="px-4 py-3">
                      <span className="rounded-full bg-indigo-50 px-2 py-1 text-xs font-medium text-indigo-700">
                        {entry.action}
                      </span>
                    </td>
                    <td className="px-4 py-3 font-mono text-xs text-slate-500">
                      {entry.entityType}/{entry.entityId}
                    </td>
                    <td className="px-4 py-3 font-mono text-xs text-slate-400">
                      {entry.correlationId ?? '—'}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  )
}
