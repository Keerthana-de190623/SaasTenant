import { useMutation } from '@tanstack/react-query'
import { ApiError } from '../../lib/apiClient'
import { useAuth } from '../auth/AuthProvider'
import { runSecuritySimulation } from './api'

function messageOf(error: unknown): string {
  if (error instanceof ApiError) return error.message
  if (error instanceof Error) return error.message
  return 'Something went wrong. Please try again.'
}

export function SecurityPage() {
  const { auth } = useAuth()
  const isAdmin = auth?.user.isTenantAdmin === true
  const simulation = useMutation({ mutationFn: runSecuritySimulation })

  if (!isAdmin) {
    return (
      <div className="rounded-xl bg-white p-10 text-center shadow-sm ring-1 ring-slate-200">
        <p className="text-sm text-slate-600">Attack simulation is available to tenant admins only.</p>
      </div>
    )
  }

  const result = simulation.data
  const passed = result?.probes.filter((probe) => probe.passed).length ?? 0
  const total = result?.probes.length ?? 0

  return (
    <div>
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold text-slate-900">Security / attack simulation</h1>
          <p className="mt-1 max-w-3xl text-sm text-slate-500">
            Run a fixed set of probes through the real API pipeline and see which controls respond as expected.
          </p>
        </div>
        <button
          type="button"
          onClick={() => simulation.mutate()}
          disabled={simulation.isPending}
          className="rounded-lg bg-indigo-600 px-4 py-2 text-sm font-semibold text-white shadow-sm transition hover:bg-indigo-500 disabled:cursor-not-allowed disabled:bg-indigo-300"
        >
          {simulation.isPending ? 'Running probes…' : 'Run attack simulation'}
        </button>
      </div>

      <div className="mt-6 rounded-lg border border-amber-200 bg-amber-50 p-4 text-sm text-amber-900">
        <p className="font-semibold">Rate-limit notice</p>
        <p className="mt-1">
          The final probe sends 105 invalid logins from the API server. Login and refresh from this machine may
          return <code className="font-mono">429</code> for about a minute afterwards.
        </p>
      </div>

      {simulation.isError && (
        <div className="mt-6 rounded-lg border border-red-200 bg-red-50 p-4 text-sm text-red-700">
          {messageOf(simulation.error)}
        </div>
      )}

      {simulation.isSuccess && result && (
        <div className="mt-6 flex flex-wrap items-center justify-between gap-3 rounded-lg bg-slate-50 px-4 py-3 text-sm">
          <span className="font-medium text-slate-800">
            {passed}/{total} probes passed
            <span className={`ml-2 rounded-full px-2 py-0.5 text-xs font-semibold ${passed === total ? 'bg-emerald-100 text-emerald-700' : 'bg-red-100 text-red-700'}`}>
              {passed === total ? 'HEALTHY' : 'CHECK'}
            </span>
          </span>
          <span className="text-slate-500">Executed {new Date(result.executedAtUtc).toLocaleString()}</span>
        </div>
      )}

      <div className="mt-6 overflow-hidden rounded-xl bg-white shadow-sm ring-1 ring-slate-200">
        {!result ? (
          <div className="p-10 text-center text-sm text-slate-500">
            {simulation.isPending ? 'Sending probes through the API…' : 'No simulation results yet. Run the probes to see the report.'}
          </div>
        ) : (
          <div className="overflow-x-auto" aria-live="polite">
            <table className="w-full text-left text-sm">
              <thead className="bg-slate-50 text-xs uppercase tracking-wide text-slate-500">
                <tr>
                  <th className="px-4 py-3 font-medium">Probe</th>
                  <th className="px-4 py-3 font-medium">Result</th>
                  <th className="px-4 py-3 font-medium">Observed</th>
                  <th className="px-4 py-3 font-medium">Expected</th>
                  <th className="px-4 py-3 font-medium">Detail</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {result.probes.map((probe) => (
                  <tr key={probe.name} className="hover:bg-slate-50/60">
                    <td className="px-4 py-3 font-medium text-slate-800">{probe.name}</td>
                    <td className="px-4 py-3">
                      <span className={`rounded-full px-2 py-1 text-xs font-semibold ${probe.passed ? 'bg-emerald-50 text-emerald-700' : 'bg-red-50 text-red-700'}`}>
                        {probe.passed ? 'PASS' : 'CHECK'}
                      </span>
                    </td>
                    <td className="px-4 py-3 font-mono text-xs text-slate-700">{probe.observedLabel}</td>
                    <td className="px-4 py-3 font-mono text-xs text-slate-500">{probe.expectedLabel}</td>
                    <td className="px-4 py-3 text-slate-500">{probe.detail}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      <p className="mt-4 text-xs text-slate-400">
        This is a repeatable control check, not a penetration test. It runs server-side so browser restrictions on methods such as TRACE do not hide real pipeline behavior.
      </p>
    </div>
  )
}
