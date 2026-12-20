import { describe, it, expect } from 'vitest'
import { BaseDao } from '../lib/dao/BaseDao'

describe('BaseDao.unwrap', () => {
  const dao = new BaseDao({})

  it('returns the data when there is no error', () => {
    expect(dao.unwrap({ data: [1, 2], error: null })).toEqual([1, 2])
  })

  it('throws a real Error with the database message', () => {
    expect(() => dao.unwrap({ data: null, error: { message: 'boom', code: '42501' } })).toThrow(
      'boom'
    )
  })

  it('keeps the original error fields on the thrown Error', () => {
    try {
      dao.unwrap({ data: null, error: { message: 'boom', code: '42501' } })
      throw new Error('unwrap should have thrown')
    } catch (err) {
      expect(err).toBeInstanceOf(Error)
      expect(err.code).toBe('42501')
    }
  })

  it('rethrows an Error instance as it is', () => {
    const original = new Error('network down')
    try {
      dao.unwrap({ data: null, error: original })
      throw new Error('unwrap should have thrown')
    } catch (err) {
      expect(err).toBe(original)
    }
  })
})
