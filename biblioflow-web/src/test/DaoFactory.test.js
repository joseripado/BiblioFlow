import { describe, it, expect, vi } from 'vitest'

// The real module would create a network client; the factory only needs a marker.
vi.mock('../lib/supabaseClient', () => ({ supabase: { marker: 'shared-client' } }))

import { DaoFactory } from '../lib/dao/DaoFactory'
import { BookDao } from '../lib/dao/BookDao'
import { LoanDao } from '../lib/dao/LoanDao'

describe('DaoFactory (Factory pattern)', () => {
  it('builds the DAO that matches the requested name', () => {
    expect(DaoFactory.create('book')).toBeInstanceOf(BookDao)
    expect(DaoFactory.create('loan')).toBeInstanceOf(LoanDao)
  })

  it('knows the eight DAOs used by the pages', () => {
    for (const type of ['book', 'category', 'copy', 'reservation', 'loan', 'sanction', 'profile', 'dashboard']) {
      expect(DaoFactory.create(type)).toBeDefined()
    }
  })

  it('reuses the instance it already built', () => {
    expect(DaoFactory.create('book')).toBe(DaoFactory.create('book'))
  })

  it('injects the shared Supabase client into the DAOs', () => {
    expect(DaoFactory.create('book').client.marker).toBe('shared-client')
    expect(DaoFactory.create('loan').client).toBe(DaoFactory.create('book').client)
  })

  it('rejects an unknown type with a clear message', () => {
    expect(() => DaoFactory.create('spaceship')).toThrow('Unknown DAO type: spaceship')
  })
})
