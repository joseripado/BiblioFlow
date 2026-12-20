import { BaseDao } from './BaseDao'

export class CopyDao extends BaseDao {
  // Staff only: RLS on `copies` hides inventory codes and locations from members.
  async listByBook(bookId) {
    const rows = this.unwrap(
      await this.client
        .from('copies')
        .select('id, inventory_code, location, status')
        .eq('book_id', bookId)
        .order('inventory_code')
    )
    return rows ?? []
  }
}
