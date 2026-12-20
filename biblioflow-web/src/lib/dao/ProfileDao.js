import { BaseDao } from './BaseDao'

export class ProfileDao extends BaseDao {
  // Changes only the display name: the database grants UPDATE on full_name alone.
  async updateFullName(id, fullName) {
    const row = this.unwrap(
      await this.client
        .from('profiles')
        .update({ full_name: fullName })
        .eq('id', id)
        .select('id, full_name, email, role, status')
        .maybeSingle()
    )
    if (!row) throw new Error('The profile could not be updated.')
    return row
  }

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
