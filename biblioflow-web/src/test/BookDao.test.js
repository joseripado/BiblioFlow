import { describe, it, expect } from 'vitest'
import { BookDao } from '../lib/dao/BookDao'
import { createFakeClient, rpcCalls } from './fakeClient'

const ids = (n) => Array.from({ length: n }, (_, i) => `book-${i}`)
const batchAnswer = ({ p_book_ids }) => ({
  data: p_book_ids.map((id) => ({ book_id: id, available_copies: '2' })),
  error: null,
})

describe('BookDao.fetchAvailability', () => {
  it('splits the ids into batches of at most 50', async () => {
    const client = createFakeClient({ rpcs: { get_books_availability: batchAnswer } })
    const result = await new BookDao(client).fetchAvailability(ids(120))

    const sizes = rpcCalls(client, 'get_books_availability').map((c) => c.args.p_book_ids.length)
    expect(sizes).toEqual([50, 50, 20])
    expect(Object.keys(result)).toHaveLength(120)
  })

  it('converts the counts to numbers', async () => {
    const client = createFakeClient({ rpcs: { get_books_availability: batchAnswer } })
    const result = await new BookDao(client).fetchAvailability(['book-0'])
    expect(result['book-0']).toBe(2)
  })

  it('makes no call for an empty list', async () => {
    const client = createFakeClient()
    expect(await new BookDao(client).fetchAvailability([])).toEqual({})
    expect(client.log).toHaveLength(0)
  })

  it('falls back to one call per book when the batch function fails', async () => {
    const client = createFakeClient({
      rpcs: {
        get_books_availability: { data: null, error: { message: 'function not found' } },
        get_book_availability: { data: 3, error: null },
      },
    })
    const result = await new BookDao(client).fetchAvailability(['a', 'b'])

    expect(rpcCalls(client, 'get_book_availability')).toHaveLength(2)
    expect(result).toEqual({ a: 3, b: 3 })
  })

  it('throws when the fallback also fails', async () => {
    const client = createFakeClient({
      rpcs: {
        get_books_availability: { data: null, error: { message: 'missing' } },
        get_book_availability: { data: null, error: new Error('no access') },
      },
    })
    await expect(new BookDao(client).fetchAvailability(['a'])).rejects.toThrow('no access')
  })
})

describe('BookDao queries', () => {
  it('listCatalogue reads the books table ordered by title', async () => {
    const rows = [{ id: '1', title: 'A' }]
    const client = createFakeClient({ tables: { books: { data: rows, error: null } } })
    expect(await new BookDao(client).listCatalogue()).toEqual(rows)

    const entry = client.log[0]
    expect(entry.table).toBe('books')
    expect(entry.calls.some(([method, column]) => method === 'order' && column === 'title')).toBe(
      true
    )
  })

  it('findById returns null for an unknown id', async () => {
    const client = createFakeClient({ tables: { books: { data: null, error: null } } })
    expect(await new BookDao(client).findById('missing')).toBeNull()
  })

  it('listCatalogue throws the database error', async () => {
    const client = createFakeClient({
      tables: { books: { data: null, error: { message: 'permission denied' } } },
    })
    await expect(new BookDao(client).listCatalogue()).rejects.toThrow('permission denied')
  })
})
