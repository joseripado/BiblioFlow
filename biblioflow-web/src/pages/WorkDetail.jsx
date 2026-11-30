import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { supabase } from '../lib/supabaseClient'

const STATUS_LABELS = {
  available: 'Available',
  on_loan: 'On loan',
  reserved: 'Reserved',
  under_repair: 'Under repair',
  withdrawn: 'Withdrawn',
}

export default function WorkDetail() {
  const { id } = useParams()
  const [book, setBook] = useState(null)
  const [categoryName, setCategoryName] = useState('')
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)

  useEffect(() => {
    async function load() {
      const { data, error } = await supabase
        .from('books')
        .select('*, copies(id, inventory_code, location, status)')
        .eq('id', id)
        .maybeSingle()

      if (error) {
        setError(error.message)
      } else {
        setBook(data)
        if (data?.category_id) {
          const { data: cat } = await supabase
            .from('categories')
            .select('name')
            .eq('id', data.category_id)
            .maybeSingle()
          setCategoryName(cat?.name ?? '')
        }
      }
      setLoading(false)
    }
    load()
  }, [id])

  if (loading) return <p>Loading work…</p>
  if (error) return <p className="error">Error: {error}</p>
  if (!book) {
    return (
      <p>
        Work not found. <Link to="/">Back to the catalogue</Link>
      </p>
    )
  }

  const copies = [...book.copies].sort((a, b) =>
    a.inventory_code.localeCompare(b.inventory_code)
  )
  const availableCount = copies.filter((c) => c.status === 'available').length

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

      <h2>Copies</h2>
      <p className={availableCount > 0 ? 'ok' : 'none'}>
        {availableCount} of {copies.length} copies available
      </p>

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

      <div className="reserve-box">
        {availableCount > 0 ? (
          <p>Copies are available. You can borrow one at the library desk.</p>
        ) : (
          <>
            <p>No copies are available right now.</p>
            <button disabled>Reserve this work</button>
            <p className="hint">Reservations will be enabled once login is implemented.</p>
          </>
        )}
      </div>
    </section>
  )
}