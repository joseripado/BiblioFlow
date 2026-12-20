import { describe, it, expect } from 'vitest'
import { classifyLoans, daysUntil, DUE_SOON_DAYS, RECENT_RETURNS } from '../lib/loanBoard'

const NOW = new Date('2026-12-20T12:00:00Z')
const inDays = (n) => new Date(NOW.getTime() + n * 86400000).toISOString()
const loan = (id, status, dueInDays, extra = {}) => ({
  id,
  status,
  due_date: inDays(dueInDays),
  ...extra,
})

describe('daysUntil', () => {
  it('counts whole days, rounding up', () => {
    expect(daysUntil(inDays(3), NOW)).toBe(3)
    expect(daysUntil(inDays(0.2), NOW)).toBe(1)
    expect(daysUntil(inDays(-2), NOW)).toBe(-2)
  })
})

describe('classifyLoans', () => {
  it('returns four empty columns for no loans', () => {
    expect(classifyLoans([], NOW)).toEqual({ active: [], dueSoon: [], overdue: [], returned: [] })
  })

  it('puts a loan far from its due date in Active', () => {
    const board = classifyLoans([loan('a', 'active', 10)], NOW)
    expect(board.active.map((l) => l.id)).toEqual(['a'])
  })

  it('uses the 2-day default of the specification (AR-03) as the Due soon threshold', () => {
    expect(DUE_SOON_DAYS).toBe(2)
  })

  it('puts a loan due within 2 days in Due soon, including the limit day', () => {
    const board = classifyLoans([loan('a', 'active', 2), loan('b', 'active', 3)], NOW)
    expect(board.dueSoon.map((l) => l.id)).toEqual(['a'])
    expect(board.active.map((l) => l.id)).toEqual(['b'])
  })

  it('puts overdue loans in Overdue, by status or by a past due date', () => {
    const board = classifyLoans(
      [loan('flagged', 'overdue', 5), loan('late', 'active', -1)],
      NOW
    )
    expect(board.overdue.map((l) => l.id).sort()).toEqual(['flagged', 'late'])
    expect(board.active).toHaveLength(0)
  })

  it('never puts a returned loan in another column, even with a past due date', () => {
    const board = classifyLoans([loan('r', 'returned', -30, { return_date: inDays(-31) })], NOW)
    expect(board.returned.map((l) => l.id)).toEqual(['r'])
    expect(board.overdue).toHaveLength(0)
  })

  it('sorts open loans by due date, earliest first', () => {
    const board = classifyLoans([loan('later', 'active', 20), loan('sooner', 'active', 8)], NOW)
    expect(board.active.map((l) => l.id)).toEqual(['sooner', 'later'])
  })

  it('keeps only the most recent returns, newest first', () => {
    const returned = Array.from({ length: RECENT_RETURNS + 3 }, (_, i) =>
      loan(`r${i}`, 'returned', -10, { return_date: inDays(-i - 1) })
    )
    const board = classifyLoans(returned, NOW)
    expect(board.returned).toHaveLength(RECENT_RETURNS)
    expect(board.returned[0].id).toBe('r0')
    expect(board.returned[RECENT_RETURNS - 1].id).toBe(`r${RECENT_RETURNS - 1}`)
  })

  it('does not modify the list it receives', () => {
    const input = [loan('b', 'active', 20), loan('a', 'active', 8)]
    classifyLoans(input, NOW)
    expect(input.map((l) => l.id)).toEqual(['b', 'a'])
  })
})
