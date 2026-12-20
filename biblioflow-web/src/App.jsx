import { Routes, Route, Link } from 'react-router-dom'
import { useAuth } from './lib/AuthContext'
import ProtectedRoute from './components/ProtectedRoute'
import Catalogue from './pages/Catalogue'
import WorkDetail from './pages/WorkDetail'
import Login from './pages/Login'
import MyAccount from './pages/MyAccount'
import Profile from './pages/Profile'
import AdminReports from './pages/AdminReports'

export default function App() {
  const { session, profile, loading, signOut } = useAuth()

  return (
    <>
      <header className="topbar">
        <Link to="/" className="brand">BiblioFlow</Link>
        <nav>
          <Link to="/">Catalogue</Link>
          {!loading && session && <Link to="/account">My account</Link>}
          {!loading && session && <Link to="/profile">Profile</Link>}
          {!loading && profile?.role === 'admin' && <Link to="/admin/reports">Reports</Link>}
          {!loading && !session && <Link to="/login">Log in</Link>}
          {!loading && session && (
            <>
              <span className="who">
                {profile?.full_name ?? session.user.email}
                {profile?.role && profile.role !== 'member' ? ` (${profile.role})` : ''}
              </span>
              <button type="button" className="nav-button" onClick={signOut}>
                Log out
              </button>
            </>
          )}
        </nav>
      </header>
      <main className="container">
        <Routes>
          <Route path="/" element={<Catalogue />} />
          <Route path="/books/:id" element={<WorkDetail />} />
          <Route path="/login" element={<Login />} />
          <Route
            path="/account"
            element={
              <ProtectedRoute>
                <MyAccount />
              </ProtectedRoute>
            }
          />
          <Route
            path="/profile"
            element={
              <ProtectedRoute>
                <Profile />
              </ProtectedRoute>
            }
          />
          <Route
            path="/admin/reports"
            element={
              <ProtectedRoute roles={['admin']}>
                <AdminReports />
              </ProtectedRoute>
            }
          />
        </Routes>
      </main>
    </>
  )
}
