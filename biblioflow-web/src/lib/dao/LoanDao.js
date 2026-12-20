import { BaseDao } from './BaseDao'

export class LoanDao extends BaseDao {
  // The logged-in member's own loans.
  async listMine() {
    return (this.unwrap(await this.client.rpc('get_member_loans'))) ?? []
  }

  async renew(loanId) {
    return this.unwrap(await this.client.rpc('renew_loan', { p_loan_id: loanId }))
  }

  // Staff query for the admin reports (RLS lets staff read every loan).
  async listForReports(limit) {
    return this.unwrap(
      await this.client
        .from('loans')
        .select(
          'id, loan_date, due_date, return_date, status, copies(book_id, books(title)), profiles(full_name)'
        )
        .order('loan_date', { ascending: false })
        .limit(limit)
    )
  }
}
