// Groups a member's loans into the four columns of the loans dashboard
// (specification section 7.2): Active, Due soon, Overdue, Recently returned.

const DAY_MS = 86400000

// Loans falling due within this many days go to "Due soon" (AR-03 default: 2).
export const DUE_SOON_DAYS = 2
export const RECENT_RETURNS = 5

export function daysUntil(iso, now = new Date()) {
  return Math.ceil((new Date(iso) - now) / DAY_MS)
}

const byDueDate = (a, b) => new Date(a.due_date) - new Date(b.due_date)

export function classifyLoans(loans, now = new Date()) {
  const board = { active: [], dueSoon: [], overdue: [], returned: [] }

  for (const loan of loans) {
    if (loan.status === 'returned') {
      board.returned.push(loan)
    } else if (loan.status === 'overdue' || new Date(loan.due_date) < now) {
      // The daily job may not have run yet, so a past due date also counts as overdue.
      board.overdue.push(loan)
    } else if (daysUntil(loan.due_date, now) <= DUE_SOON_DAYS) {
      board.dueSoon.push(loan)
    } else {
      board.active.push(loan)
    }
  }

  board.active.sort(byDueDate)
  board.dueSoon.sort(byDueDate)
  board.overdue.sort(byDueDate)
  board.returned.sort((a, b) => new Date(b.return_date) - new Date(a.return_date))
  board.returned = board.returned.slice(0, RECENT_RETURNS)
  return board
}
