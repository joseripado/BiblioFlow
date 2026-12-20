import { BaseDao } from './BaseDao'

export class SanctionDao extends BaseDao {
  async listByUser(userId) {
    const rows = this.unwrap(
      await this.client
        .from('sanctions')
        .select('id, start_date, end_date, reason, status')
        .eq('user_id', userId)
        .order('start_date', { ascending: false })
    )
    return rows ?? []
  }
}
