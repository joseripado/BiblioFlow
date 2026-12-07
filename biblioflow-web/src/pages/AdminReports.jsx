import { useEffect, useMemo, useState } from 'react'
import { Link } from 'react-router-dom'
import { supabase } from '../lib/supabaseClient'

const PERIODS = [
  { value: '30', label: 'Last 30 days' },
  { value: '90', label: 'Last 90 days' },
  { value: '365', label: 'Last 12 months' },
  { value: 'all', label: 'All time' },
]

const fmt = (iso) => (iso ? new Date(iso).toLocaleDateString() : '—')

function BarList({ items, emptyText }) {
  if (items.length === 0) return <p>{emptyText}</p>
  const max = Math.max(...items.map((i) => i.value), 1)
  return (
    <ul className="bars">
      {items.map((i) => (
        <li key={i.key}>
          <span className="bar-label">{i.label}</span>
          <span className="bar-track">
            <span className="bar-fill" style={{ width: `${(i.value / max) * 100}%` }} />
          </span>
          <span className="bar-value">{i.value}</span>
        </li>
      ))}
    </ul>
  )
}

export default function AdminReports() {
  const [loans, setLoans] = useState([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)
  const [period, setPeriod] = useState('90')

  useEffect(() => {
    async function load() {
      // Staff can read all loans, copies and profiles through RLS.
      const { data, error } = await supabase
        .from('loans')
        .select('id, loan_date, due_date, return_date, status, copies(book_id, books(title)), profiles(full_name)')
        .order('loan_date', { ascending: false })
        .limit(5000)
      if (error) setError(error.message)
      else setLoans(data)
      setLoading(false)
    }
    load()
  }, [])

  const inPeriod = useMemo(() => {
    if (period === 'all') return loans
    const since = Date.now() - Number(period) * 86400000
    return loans.filter((l) => new Date(l.loan_date).getTime() >= since)
  }, [loans, period])

  const stats = useMemo(() => {
    const count = (s) => inPeriod.filter((l) => l.status === s).length
    return {
      total: inPeriod.length,
      active: count('active'),
      overdue: count('overdue'),
      returned: count('returned'),
    }
  }, [inPeriod])

  const topWorks = useMemo(() => {
    const byBook = new Map()
    inPeriod.forEach((l) => {
      const id = l.copies?.book_id
      if (!id) return
      const entry = byBook.get(id) ?? { key: id, label: l.copies.books?.title ?? 'Unknown', value: 0 }
      entry.value += 1
      byBook.set(id, entry)
    })
    return [...byBook.values()].sort((a, b) => b.value - a.value).slice(0, 10)
  }, [inPeriod])

  const perMonth = useMemo(() => {
    const byMonth = new Map()
    inPeriod.forEach((l) => {
      const d = new Date(l.loan_date)
      const key = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`
      byMonth.set(key, (byMonth.get(key) ?? 0) + 1)
    })
    return [...byMonth.entries()]
      .sort(([a], [b]) => a.localeCompare(b))
      .map(([key, value]) => ({ key, label: key, value }))
  }, [inPeriod])

  // Overdue loans are always shown in full, regardless of the period filter.
  const overdue = useMemo(
    () =>
      loans
        .filter((l) => l.status === 'overdue')
        .sort((a, b) => new Date(a.due_date) - new Date(b.due_date)),
    [loans]
  )

  if (loading) return <p>Loading reports…</p>
  if (error) return <p className="error">Error: {error}</p>

  return (
    <section>
      <h1>Reports</h1>

      <div className="filters">
        <label>
          Period:{' '}
          <select value={period} onChange={(e) => setPeriod(e.target.value)}>
            {PERIODS.map((p) => (
              <option key={p.value} value={p.value}>{p.label}</option>
            ))}
          </select>
        </label>
      </div>

      <ul className="stats">
        <li><strong>{stats.total}</strong> loans in period</li>
        <li><strong>{stats.active}</strong> active</li>
        <li><strong>{stats.overdue}</strong> overdue</li>
        <li><strong>{stats.returned}</strong> returned</li>
      </ul>

      <h2>Most borrowed works</h2>
      <BarList items={topWorks} emptyText="No loans in this period." />

      <h2>Loans per month</h2>
      <BarList items={perMonth} emptyText="No loans in this period." />

      <h2>Overdue loans</h2>
      {overdue.length === 0 ? (
        <p>There are no overdue loans.</p>
      ) : (
        <table className="copies-table">
          <thead>
            <tr><th>Work</th><th>Member</th><th>Due date</th><th>Days late</th></tr>
          </thead>
          <tbody>
            {overdue.map((l) => (
              <tr key={l.id}>
                <td>
                  <Link to={`/books/${l.copies?.book_id}`}>{l.copies?.books?.title ?? 'Unknown'}</Link>
                </td>
                <td>{l.profiles?.full_name ?? '—'}</td>
                <td>{fmt(l.due_date)}</td>
                <td>{Math.max(0, Math.floor((Date.now() - new Date(l.due_date)) / 86400000))}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  )
}
