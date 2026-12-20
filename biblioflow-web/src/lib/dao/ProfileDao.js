import { BaseDao } from './BaseDao'

export class ProfileDao extends BaseDao {
  // Role and status come from the database, never from the browser.
  async findById(id) {
    return this.unwrap(
      await this.client
        .from('profiles')
        .select('id, full_name, email, role, status')
        .eq('id', id)
        .maybeSingle()
    )
  }
}
