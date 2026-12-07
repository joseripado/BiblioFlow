import { Navigate, useLocation } from 'react-router-dom'
import { useAuth } from '../lib/AuthContext'

// roles: optional list of allowed roles, e.g. ['librarian', 'admin'].
// This only improves the UX; the real enforcement is RLS / RPC checks in Supabase.
export default function ProtectedRoute({ roles, children }) {
  const { session, role, loading } = useAuth()
  const location = useLocation()

  if (loading) return <p>Loading…</p>
  if (!session) return <Navigate to="/login" replace state={{ from: location.pathname }} />
  if (roles && !roles.includes(role)) {
    return <p className="error">You do not have permission to view this page.</p>
  }
  return children
}
