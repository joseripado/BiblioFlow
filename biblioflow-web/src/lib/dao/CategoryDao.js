import { BaseDao } from './BaseDao'

export class CategoryDao extends BaseDao {
  async listAll() {
    return this.unwrap(await this.client.from('categories').select('id, name').order('name'))
  }

  // Returns the category name, or '' when it does not exist.
  async findNameById(id) {
    const row = this.unwrap(
      await this.client.from('categories').select('name').eq('id', id).maybeSingle()
    )
    return row?.name ?? ''
  }
}
