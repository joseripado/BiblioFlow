import { BaseDao } from './BaseDao'

export class DashboardDao extends BaseDao {
  // One summary row (counters), or null.
  async getSummary() {
    const rows = this.unwrap(await this.client.rpc('get_user_dashboard'))
    return rows?.[0] ?? null
  }
}
