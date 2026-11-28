import { NavLink, Outlet, useNavigate } from 'react-router-dom'
import { useAuth } from '../features/auth/AuthProvider'

export function Layout() {
  const { auth, logout } = useAuth()
  const navigate = useNavigate()

  async function handleLogout() {
    await logout()
    navigate('/login', { replace: true })
  }

  return (
    <div className="min-h-screen bg-slate-100">
      <header className="border-b border-slate-200 bg-white">
        <div className="mx-auto flex max-w-6xl items-center justify-between gap-4 px-4 py-4">
          <div className="flex items-center gap-3">
            <img src="/saastenant-mark.svg" alt="" className="h-10 w-10" />
            <div>
              <p className="text-sm font-semibold text-slate-900">SaasTenant</p>
              <p className="text-xs text-slate-500">{auth?.tenant.name ?? 'Workspace'}</p>
            </div>
          </div>
          <nav className="ml-6 hidden items-center gap-4 text-sm font-medium sm:flex">
            <NavLink
              to="/"
              end
              className={({ isActive }) => isActive ? 'text-indigo-600' : 'text-slate-600 hover:text-slate-900'}
            >
              Projects
            </NavLink>
            {auth?.user.isTenantAdmin && (
              <>
                <NavLink
                  to="/audit"
                  className={({ isActive }) => isActive ? 'text-indigo-600' : 'text-slate-600 hover:text-slate-900'}
                >
                  Audit log
                </NavLink>
                <NavLink
                  to="/security"
                  className={({ isActive }) => isActive ? 'text-indigo-600' : 'text-slate-600 hover:text-slate-900'}
                >
                  Security
                </NavLink>
              </>
            )}
          </nav>
          <div className="flex items-center gap-4">
            <div className="hidden text-right sm:block">
              <div className="flex items-center justify-end gap-2">
                <p className="text-sm font-medium text-slate-700">{auth?.user.displayName}</p>
                {auth?.user.isTenantAdmin && (
                  <span className="rounded-full bg-indigo-50 px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wide text-indigo-700">
                    Admin
                  </span>
                )}
              </div>
              <p className="text-xs text-slate-500">{auth?.user.email}</p>
            </div>
            <button
              type="button"
              onClick={() => void handleLogout()}
              className="rounded-lg border border-slate-300 px-3 py-1.5 text-sm font-medium text-slate-600 transition hover:bg-slate-50"
            >
              Sign out
            </button>
          </div>
        </div>
      </header>
      <main className="mx-auto max-w-6xl px-4 py-8">
        <Outlet />
      </main>
    </div>
  )
}
