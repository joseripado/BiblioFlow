import { useMemo } from 'react'
import { classifyLoans } from '../lib/loanBoard'

const fmt = (iso) => (iso ? new Date(iso).toLocaleDateString() : '—')

const COLUMNS = [
  { key: 'active', title: 'Active', empty: 'No active loans.', canRenew: true },
  { key: 'dueSoon', title: 'Due soon', empty: 'Nothing falls due soon.', canRenew: true },
  { key: 'overdue', title: 'Overdue', empty: 'No overdue loans.', canRenew: false },
  { key: 'returned', title: 'Recently returned', empty: 'No returns yet.', canRenew: false },
]

// Four-column loans dashboard (FR-22). The member can renew from the cards.
export default function LoanBoard({ loans, busyId, onRenew }) {
  const board = useMemo(() => classifyLoans(loans), [loans])

  return (
    <div className="board">
      {COLUMNS.map((col) => (
        <div key={col.key} className={`board-col board-${col.key}`}>
          <h3>
            {col.title} <span className="count">{board[col.key].length}</span>
          </h3>
          {board[col.key].length === 0 ? (
            <p className="hint">{col.empty}</p>
          ) : (
            <ul>
              {board[col.key].map((loan) => (
                <li key={loan.id} className="loan-card">
                  <strong>{loan.book_title}</strong>
                  {col.key === 'returned' ? (
                    <span>Returned {fmt(loan.return_date)}</span>
                  ) : (
                    <>
                      <span>Due {fmt(loan.due_date)}</span>
                      <span className="hint">Renewals: {loan.renewals_count}</span>
                    </>
                  )}
                  {col.canRenew && loan.status === 'active' && (
                    <button disabled={busyId === loan.id} onClick={() => onRenew(loan)}>
                      Renew
                    </button>
                  )}
                </li>
              ))}
            </ul>
          )}
        </div>
      ))}
    </div>
  )
}
