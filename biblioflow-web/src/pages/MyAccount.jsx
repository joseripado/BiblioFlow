import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { DaoFactory } from '../lib/dao/DaoFactory'
import { useAuth } from '../lib/AuthContext'

const dashboardDao = DaoFactory.create('dashboard')
const loanDao = DaoFactory.create('loan')
const reservationDao = DaoFactory.create('reservation')
const sanctionDao = DaoFactory.create('sanction')

const fmt = (iso) => (iso ? new Date(iso).toLocaleDateString() : '—')

const LOAN_LABELS = { active: 'Active', overdue: 'Overdue', returned: 'Returned' }
const RES_LABELS = { pending: 'In queue', ready_for_pickup: 'Ready for pick-up' }

function daysUntil(iso) {
  return Math.ceil((new Date(iso) - new Date()) / 86400000)
}

export default function MyAccount() {
  const { session, profile } = useAuth()
  const userId = session.user.id

  const [summary, setSummary] = useState(null)
  const [loans, setLoans] = useState([])
  const [reservations, setReservations] = useState([])
  const [sanctions, setSanctions] = useState([])
  const [errors, setErrors] = useState({})
  const [loading, setLoading] = useState(true)
  const [actionMsg, setActionMsg] = useState(null)
  const [busyId, setBusyId] = useState(null)

  const load = useCallback(async () => {
    // allSettled: each section succeeds or fails on its own.
    const [dash, loansRes, resRes, sanRes] = await Promise.allSettled([
      dashboardDao.getSummary(),
      loanDao.listMine(),
      reservationDao.listActiveByUser(userId),
      sanctionDao.listByUser(userId),
    ])
    const valueOf = (result, fallback) =>
      result.status === 'fulfilled' ? result.value : fallback
    const messageOf = (result) =>
      result.status === 'rejected' ? (result.reason?.message ?? String(result.reason)) : undefined

    setSummary(valueOf(dash, null))
    setLoans(valueOf(loansRes, []))
    setReservations(valueOf(resRes, []))
    setSanctions(valueOf(sanRes, []))
    setErrors({
      loans: messageOf(loansRes),
      reservations: messageOf(resRes),
      sanctions: messageOf(sanRes),
    })
    setLoading(false)
  }, [userId])

  useEffect(() => {
    load()
  }, [load])

  async function runAction(id, action, okMessage) {
    setBusyId(id)
    setActionMsg(null)
    try {
      await action()
      setActionMsg({ type: 'ok', text: okMessage })
    } catch (e) {
      setActionMsg({ type: 'error', text: e.message })
    }
    setBusyId(null)
    await load()
  }

  if (loading) return <p>Loading your account…</p>

  const currentLoans = loans.filter((l) => l.status !== 'returned')
  const history = loans.filter((l) => l.status === 'returned')
  const activeSanctions = sanctions.filter((s) => s.status === 'active')

  return (
    <section>
      <h1>My account</h1>
      <p className="authors">
        {profile?.full_name} · {profile?.email}
      </p>

      {profile?.status === 'sanctioned' && (
        <p className="alert">
          Your account is sanctioned: you cannot borrow or reserve until the sanction ends.
        </p>
      )}

      {summary && (
        <ul className="stats">
          <li><strong>{summary.active_loans}</strong> active loans</li>
          <li><strong>{summary.overdue_loans}</strong> overdue</li>
          <li><strong>{summary.pending_reservations}</strong> in queue</li>
          <li><strong>{summary.ready_pickups}</strong> ready for pick-up</li>
          <li><strong>{summary.active_sanctions}</strong> active sanctions</li>
        </ul>
      )}

      {actionMsg && <p className={actionMsg.type === 'ok' ? 'ok' : 'error'}>{actionMsg.text}</p>}

      <h2>Current loans</h2>
      {errors.loans ? (
        <p className="error">Could not load loans: {errors.loans}</p>
      ) : currentLoans.length === 0 ? (
        <p>You have no current loans.</p>
      ) : (
        <table className="copies-table">
          <thead>
            <tr><th>Work</th><th>Due date</th><th>Status</th><th>Renewals</th><th /></tr>
          </thead>
          <tbody>
            {currentLoans.map((l) => {
              const left = daysUntil(l.due_date)
              const soon = l.status === 'active' && left <= 2
              return (
                <tr key={l.id}>
                  <td>{l.book_title}</td>
                  <td>{fmt(l.due_date)}</td>
                  <td>
                    <span className={`badge badge-loan-${soon ? 'soon' : l.status}`}>
                      {soon ? 'Due soon' : LOAN_LABELS[l.status] ?? l.status}
                    </span>
                  </td>
                  <td>{l.renewals_count}</td>
                  <td>
                    {l.status === 'active' && (
                      <button
                        disabled={busyId === l.id}
                        onClick={() =>
                          runAction(l.id, () => loanDao.renew(l.id), 'Loan renewed.')
                        }
                      >
                        Renew
                      </button>
                    )}
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      )}

      <h2>Reservations</h2>
      {errors.reservations ? (
        <p className="error">Could not load reservations: {errors.reservations}</p>
      ) : reservations.length === 0 ? (
        <p>You have no active reservations.</p>
      ) : (
        <table className="copies-table">
          <thead>
            <tr><th>Work</th><th>Requested</th><th>Status</th><th>Pick up before</th><th /></tr>
          </thead>
          <tbody>
            {reservations.map((r) => (
              <tr key={r.id}>
                <td><Link to={`/books/${r.book_id}`}>{r.books?.title ?? 'Work'}</Link></td>
                <td>{fmt(r.requested_at)}</td>
                <td>
                  <span className={`badge badge-res-${r.status}`}>
                    {RES_LABELS[r.status] ?? r.status}
                  </span>
                </td>
                <td>{fmt(r.pickup_deadline)}</td>
                <td>
                  <button
                    disabled={busyId === r.id}
                    onClick={() =>
                      runAction(
                        r.id,
                        () => reservationDao.cancel(r.id),
                        'Reservation cancelled.'
                      )
                    }
                  >
                    Cancel
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      <h2>Sanctions</h2>
      {errors.sanctions ? (
        <p className="error">Could not load sanctions: {errors.sanctions}</p>
      ) : sanctions.length === 0 ? (
        <p>You have no sanctions.</p>
      ) : (
        <>
          {activeSanctions.length > 0 && (
            <p className="alert">
              You cannot borrow until {fmt(activeSanctions[0].end_date)}.
            </p>
          )}
          <table className="copies-table">
            <thead>
              <tr><th>Start</th><th>End</th><th>Reason</th><th>Status</th></tr>
            </thead>
            <tbody>
              {sanctions.map((s) => (
                <tr key={s.id}>
                  <td>{fmt(s.start_date)}</td>
                  <td>{fmt(s.end_date)}</td>
                  <td>{s.reason}</td>
                  <td>{s.status}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}

      <h2>Loan history</h2>
      {history.length === 0 ? (
        <p>No returned loans yet.</p>
      ) : (
        <table className="copies-table">
          <thead>
            <tr><th>Work</th><th>Borrowed</th><th>Returned</th></tr>
          </thead>
          <tbody>
            {history.map((l) => (
              <tr key={l.id}>
                <td>{l.book_title}</td>
                <td>{fmt(l.loan_date)}</td>
                <td>{fmt(l.return_date)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  )
}
