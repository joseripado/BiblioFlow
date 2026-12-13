import { useEffect, useMemo, useState } from 'react'
import { supabase } from '../lib/supabaseClient'
import { fetchAvailability } from '../lib/availability'
import { Link } from 'react-router-dom'

export default function Catalogue() {
  const [books, setBooks] = useState([])
  const [categories, setCategories] = useState([])
  const [availability, setAvailability] = useState({})
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)

  const [query, setQuery] = useState('')
  const [categoryId, setCategoryId] = useState('')
  const [onlyAvailable, setOnlyAvailable] = useState(false)
  const [language, setLanguage] = useState('')
  const [yearFrom, setYearFrom] = useState('')
  const [yearTo, setYearTo] = useState('')

  useEffect(() => {
    async function load() {
      try {
        const [booksRes, catsRes] = await Promise.all([
          supabase
            .from('books')
            .select('id, title, authors, isbn, category_id, language, publication_year')
            .order('title'),
          supabase.from('categories').select('id, name').order('name'),
        ])
        if (booksRes.error || catsRes.error) {
          throw booksRes.error || catsRes.error
        }
        setBooks(booksRes.data)
        setCategories(catsRes.data)
        setAvailability(await fetchAvailability(booksRes.data.map((b) => b.id)))
      } catch (e) {
        setError(e.message)
      }
      setLoading(false)
    }
    load()
  }, [])

  // Languages that actually exist in the catalogue, for the language filter.
  const languages = useMemo(
    () => [...new Set(books.map((b) => b.language).filter(Boolean))].sort(),
    [books]
  )

  const hasFilters = Boolean(
    query || categoryId || onlyAvailable || language || yearFrom || yearTo
  )

  function clearFilters() {
    setQuery('')
    setCategoryId('')
    setOnlyAvailable(false)
    setLanguage('')
    setYearFrom('')
    setYearTo('')
  }

  const visibleBooks = useMemo(() => {
    const q = query.trim().toLowerCase()
    return books.filter((b) => {
      const authors = [].concat(b.authors ?? []).join(', ')
      const text = `${b.title} ${authors} ${b.isbn ?? ''}`.toLowerCase()
      const available = availability[b.id] ?? 0
      return (
        (!q || text.includes(q)) &&
        (!categoryId || String(b.category_id) === categoryId) &&
        (!onlyAvailable || available > 0) &&
        (!language || b.language === language) &&
        (!yearFrom || (b.publication_year ?? 0) >= Number(yearFrom)) &&
        (!yearTo || (b.publication_year ?? 9999) <= Number(yearTo))
      )
    })
  }, [books, availability, query, categoryId, onlyAvailable, language, yearFrom, yearTo])

  if (loading) return <p>Loading catalogue…</p>
  if (error) return <p className="error">Error: {error}</p>

  return (
    <section>
      <h1>Catalogue</h1>

      <div className="filters">
        <input
          type="search"
          placeholder="Search by title, author or ISBN"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
        />
        <select value={categoryId} onChange={(e) => setCategoryId(e.target.value)}>
          <option value="">All categories</option>
          {categories.map((c) => (
            <option key={c.id} value={c.id}>{c.name}</option>
          ))}
        </select>
        <select value={language} onChange={(e) => setLanguage(e.target.value)}>
          <option value="">All languages</option>
          {languages.map((l) => (
            <option key={l} value={l}>{l}</option>
          ))}
        </select>
        <input
          type="number"
          className="year-input"
          placeholder="Year from"
          min="0"
          max="9999"
          value={yearFrom}
          onChange={(e) => setYearFrom(e.target.value)}
        />
        <input
          type="number"
          className="year-input"
          placeholder="Year to"
          min="0"
          max="9999"
          value={yearTo}
          onChange={(e) => setYearTo(e.target.value)}
        />
        <label>
          <input
            type="checkbox"
            checked={onlyAvailable}
            onChange={(e) => setOnlyAvailable(e.target.checked)}
          />{' '}
          Only available
        </label>
        {hasFilters && (
          <button type="button" className="link-button" onClick={clearFilters}>
            Clear filters
          </button>
        )}
      </div>

      {visibleBooks.length === 0 ? (
        <p>
          No works match your search.
          {hasFilters && ' Try removing some filters.'}
        </p>
      ) : (
        <ul className="book-list">
          {visibleBooks.map((b) => {
            const available = availability[b.id] ?? 0
            return (
              <li key={b.id} className="book-card">
                <h2><Link to={`/books/${b.id}`}>{b.title}</Link></h2>
                <p>{[].concat(b.authors ?? []).join(', ')}</p>
                <p className={available > 0 ? 'ok' : 'none'}>
                  {available > 0
                    ? `${available} ${available === 1 ? 'copy' : 'copies'} available`
                    : 'No copies available'}
                </p>
              </li>
            )
          })}
        </ul>
      )}
    </section>
  )
}
