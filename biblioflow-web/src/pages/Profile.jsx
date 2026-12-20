import { useState } from 'react'
import { DaoFactory } from '../lib/dao/DaoFactory'
import { useAuth } from '../lib/AuthContext'

const profileDao = DaoFactory.create('profile')
const MAX_NAME_LENGTH = 100

// Lets any logged-in user change their display name. Role and status are shown
// read-only: the database only grants UPDATE on profiles.full_name.
export default function Profile() {
  const { session, profile, refreshProfile } = useAuth()
  const [fullName, setFullName] = useState(profile?.full_name ?? '')
  const [busy, setBusy] = useState(false)
  const [msg, setMsg] = useState(null)

  const trimmed = fullName.trim()
  const unchanged = trimmed === (profile?.full_name ?? '')

  async function handleSubmit(e) {
    e.preventDefault()
    if (!trimmed) {
      setMsg({ type: 'error', text: 'The name cannot be empty.' })
      return
    }
    setBusy(true)
    setMsg(null)
    try {
      await profileDao.updateFullName(session.user.id, trimmed)
      await refreshProfile()
      setMsg({ type: 'ok', text: 'Name updated.' })
    } catch (err) {
      setMsg({ type: 'error', text: err.message })
    }
    setBusy(false)
  }

  if (!profile) return <p className="error">Your profile could not be loaded.</p>

  return (
    <section className="profile-box">
      <h1>My profile</h1>

      <dl className="meta">
        <dt>Email</dt><dd>{profile.email}</dd>
        <dt>Role</dt><dd>{profile.role}</dd>
        <dt>Status</dt><dd>{profile.status}</dd>
      </dl>

      <form onSubmit={handleSubmit}>
        <label>
          Full name
          <input
            type="text"
            required
            maxLength={MAX_NAME_LENGTH}
            value={fullName}
            onChange={(e) => setFullName(e.target.value)}
          />
        </label>
        {msg && <p className={msg.type === 'ok' ? 'ok' : 'error'}>{msg.text}</p>}
        <button type="submit" disabled={busy || unchanged}>
          {busy ? 'Saving…' : 'Save'}
        </button>
      </form>
    </section>
  )
}
