import { supabase } from './supabaseClient'

const CHUNK = 50 // get_books_availability accepts at most 50 ids per call

// Returns { [bookId]: number of available copies }.
// Members and visitors cannot read the `copies` table (staff-only RLS), so
// availability always comes from SECURITY DEFINER functions that expose only a count.
export async function fetchAvailability(bookIds) {
  const result = {}
  for (let i = 0; i < bookIds.length; i += CHUNK) {
    const ids = bookIds.slice(i, i + CHUNK)
    const { data, error } = await supabase.rpc('get_books_availability', { p_book_ids: ids })
    if (!error) {
      data.forEach((row) => {
        result[row.book_id] = Number(row.available_copies)
      })
      continue
    }
    // Fallback while the batch function is not deployed yet: one call per book.
    await Promise.all(
      ids.map(async (id) => {
        const res = await supabase.rpc('get_book_availability', { p_book_id: id })
        if (res.error) throw res.error
        result[id] = Number(res.data)
      })
    )
  }
  return result
}
