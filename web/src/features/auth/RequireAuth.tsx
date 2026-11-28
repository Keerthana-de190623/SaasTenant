import { Navigate, Outlet } from 'react-router-dom'
import { useAuth } from './AuthProvider'

export function RequireAuth() {
  const { auth, isLoading } = useAuth()

  if (isLoading) {
    return (
      <div className="flex min-h-screen items-center justify-center text-sm text-slate-500">
        Restoring your session…
      </div>
    )
  }

  return auth ? <Outlet /> : <Navigate to="/login" replace />
}
