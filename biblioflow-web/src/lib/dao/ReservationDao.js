import { BaseDao } from './BaseDao'

const ACTIVE = ['pending', 'ready_for_pickup']

export class ReservationDao extends BaseDao {
  // Business rules live in the database function, not in the web app.
  async create(bookId) {
    return this.unwrap(await this.client.rpc('create_reservation', { p_book_id: bookId }))
  }

  async cancel(reservationId) {
    return this.unwrap(
      await this.client.rpc('cancel_reservation', { p_reservation_id: reservationId })
    )
  }

  // The member's active reservation for one work, or null.
  async findActiveByUserAndBook(userId, bookId) {
    return this.unwrap(
      await this.client
        .from('reservations')
        .select('id, status, pickup_deadline')
        .eq('user_id', userId)
        .eq('book_id', bookId)
        .in('status', ACTIVE)
        .maybeSingle()
    )
  }

  async listActiveByUser(userId) {
    const rows = this.unwrap(
      await this.client
        .from('reservations')
        .select('id, status, requested_at, pickup_deadline, book_id, books(title)')
        .eq('user_id', userId)
        .in('status', ACTIVE)
        .order('requested_at')
    )
    return rows ?? []
  }
}
