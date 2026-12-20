import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { DaoFactory } from '../lib/dao/DaoFactory'
import { useAuth } from '../lib/AuthContext'

const bookDao = DaoFactory.create('book')
const categoryDao = DaoFactory.create('category')
const copyDao = DaoFactory.create('copy')
const reservationDao = DaoFactory.create('reservation')

const STATUS_LABELS = {
  available: 'Available',
  on_loan: 'On loan',
  reserved: 'Reserved',
  under_repair: 'Under repair',
  withdrawn: 'Withdrawn',
}

export default function WorkDetail() {
  const { id } = useParams()
  const { session, profile } = useAuth()
  const [book, setBook] = useState(null)
  const [categoryName, setCategoryName] = useState('')
  const [availableCount, setAvailableCount] = useState(0)
  const [copies, setCopies] = useState([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)

  const [reserving, setReserving] = useState(false)
  const [reserveMsg, setReserveMsg] = useState(null)
  const [reserveError, setReserveError] = useState(null)
  // BR-10: a member cannot hold two active reservations for the same work.
  const [myReservation, setMyReservation] = useState(null)

  const isStaff = profile?.role === 'librarian' || profile?.role === 'admin'
  const isMember = profile?.role === 'member'

  useEffect(() => {
    async function load() {
      try {
        const data = await bookDao.findById(id)
        setBook(data)
        if (data) {
          const avail = await bookDao.fetchAvailability([data.id])
          setAvailableCount(avail[data.id] ?? 0)
          if (data.category_id) {
            // A missing category name must not break the whole page.
            setCategoryName(await categoryDao.findNameById(data.category_id).catch(() => ''))
          }
        }
      } catch (e) {
        setError(e.message)
      }
      setLoading(false)
    }
    load()
  }, [id])

  // Copy details (inventory code, location) are staff-only: RLS on `copies`.
  useEffect(() => {
    if (!isStaff) {
      setCopies([])
      return
    }
    copyDao
      .listByBook(id)
      .then(setCopies)
      .catch(() => setCopies([]))
  }, [id, isStaff])

  useEffect(() => {
    if (!isMember || !session) {
      setMyReservation(null)
      return
    }
    reservationDao
      .findActiveByUserAndBook(session.user.id, id)
      .then((row) => setMyReservation(row ?? null))
      .catch(() => setMyReservation(null))
  }, [id, isMember, session])

  async function handleReserve() {
    setReserving(true)
    setReserveError(null)
    setReserveMsg(null)
    try {
      await reservationDao.create(id)
      setReserveMsg('Reservation created. You can follow it in My account.')
      setMyReservation({ status: 'pending' })
    } catch (e) {
      setReserveError(e.message)
    }
    setReserving(false)
  }

  if (loading) return <p>Loading work…</p>
  if (error) return <p className="error">Error: {error}</p>
  if (!book) {
    return (
      <p>
        Work not found. <Link to="/">Back to the catalogue</Link>
      </p>
    )
  }

  return (
    <section>
      <Link to="/" className="back-link">← Back to the catalogue</Link>

      <h1>{book.title}</h1>
      <p className="authors">{[].concat(book.authors ?? []).join(', ')}</p>

      <dl className="meta">
        <dt>ISBN</dt><dd>{book.isbn || '—'}</dd>
        <dt>Publisher</dt><dd>{book.publisher || '—'}</dd>
        <dt>Year</dt><dd>{book.publication_year || '—'}</dd>
        <dt>Language</dt><dd>{book.language || '—'}</dd>
        <dt>Category</dt><dd>{categoryName || '—'}</dd>
      </dl>

      {book.description && <p>{book.description}</p>}

      <h2>Availability</h2>
      <p className={availableCount > 0 ? 'ok' : 'none'}>
        {availableCount > 0
          ? `${availableCount} ${availableCount === 1 ? 'copy' : 'copies'} available`
          : 'No copies available'}
      </p>

      {isStaff && (
        <>
          <h2>Copies (staff view)</h2>
          {copies.length === 0 ? (
            <p>This work has no registered copies.</p>
          ) : (
            <table className="copies-table">
              <thead>
                <tr>
                  <th>Inventory code</th>
                  <th>Location</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {copies.map((c) => (
                  <tr key={c.id}>
                    <td>{c.inventory_code}</td>
                    <td>{c.location || '—'}</td>
                    <td>
                      <span className={`badge badge-${c.status}`}>
                        {STATUS_LABELS[c.status] ?? c.status}
                      </span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </>
      )}

      <div className="reserve-box">
        {availableCount > 0 ? (
          <p>Copies are available. You can borrow one at the library desk.</p>
        ) : !session ? (
          <p>
            No copies are available right now.{' '}
            <Link to="/login" state={{ from: `/books/${id}` }}>Log in</Link> to reserve this work.
          </p>
        ) : isStaff ? (
          <p className="hint">No copies are available. Reservations are made by members.</p>
        ) : isMember && profile.status !== 'active' ? (
          <p className="error">
            Your account is {profile.status}: you cannot make new reservations.
          </p>
        ) : myReservation ? (
          <p className="ok">
            {myReservation.status === 'ready_for_pickup'
              ? 'Your reservation is ready: pick it up at the library desk.'
              : 'You are already in the queue for this work.'}{' '}
            <Link to="/account">View in My account</Link>
          </p>
        ) : (
          <>
            <p>No copies are available right now.</p>
            <button onClick={handleReserve} disabled={reserving || !isMember}>
              {reserving ? 'Reserving…' : 'Reserve this work'}
            </button>
            {reserveMsg && <p className="ok">{reserveMsg}</p>}
            {reserveError && <p className="error">{reserveError}</p>}
          </>
        )}
      </div>
    </section>
  )
}
