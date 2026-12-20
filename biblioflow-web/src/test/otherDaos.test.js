import { describe, it, expect } from 'vitest'
import { ReservationDao } from '../lib/dao/ReservationDao'
import { LoanDao } from '../lib/dao/LoanDao'
import { ProfileDao } from '../lib/dao/ProfileDao'
import { createFakeClient, rpcCalls } from './fakeClient'

describe('ReservationDao', () => {
  it('create and cancel call the database functions with the right arguments', async () => {
    const client = createFakeClient({
      rpcs: { create_reservation: { data: 'r1', error: null }, cancel_reservation: { data: null, error: null } },
    })
    const dao = new ReservationDao(client)

    expect(await dao.create('book-1')).toBe('r1')
    await dao.cancel('r1')

    expect(rpcCalls(client, 'create_reservation')[0].args).toEqual({ p_book_id: 'book-1' })
    expect(rpcCalls(client, 'cancel_reservation')[0].args).toEqual({ p_reservation_id: 'r1' })
  })

  it('shows the database message when a business rule rejects the reservation', async () => {
    const client = createFakeClient({
      rpcs: { create_reservation: { data: null, error: { message: 'You already have a reservation' } } },
    })
    await expect(new ReservationDao(client).create('b')).rejects.toThrow('already have a reservation')
  })

  it('listActiveByUser returns an empty array when there is no data', async () => {
    const client = createFakeClient({ tables: { reservations: { data: null, error: null } } })
    expect(await new ReservationDao(client).listActiveByUser('u1')).toEqual([])
  })

  it('findActiveByUserAndBook filters by user, book and active statuses', async () => {
    const client = createFakeClient({ tables: { reservations: { data: null, error: null } } })
    await new ReservationDao(client).findActiveByUserAndBook('u1', 'b1')

    const calls = client.log[0].calls
    expect(calls).toContainEqual(['eq', 'user_id', 'u1'])
    expect(calls).toContainEqual(['eq', 'book_id', 'b1'])
    expect(calls).toContainEqual(['in', 'status', ['pending', 'ready_for_pickup']])
  })
})

describe('LoanDao', () => {
  it('listMine returns an empty array when the member has no loans', async () => {
    const client = createFakeClient({ rpcs: { get_member_loans: { data: null, error: null } } })
    expect(await new LoanDao(client).listMine()).toEqual([])
  })

  it('renew sends the loan id', async () => {
    const client = createFakeClient({ rpcs: { renew_loan: { data: null, error: null } } })
    await new LoanDao(client).renew('l1')
    expect(rpcCalls(client, 'renew_loan')[0].args).toEqual({ p_loan_id: 'l1' })
  })

  it('listForReports applies the row limit', async () => {
    const client = createFakeClient({ tables: { loans: { data: [], error: null } } })
    await new LoanDao(client).listForReports(500)
    expect(client.log[0].calls).toContainEqual(['limit', 500])
  })
})

describe('ProfileDao', () => {
  const row = { id: 'u1', full_name: 'Ana', email: 'a@x.com', role: 'member', status: 'active' }

  it('updateFullName sends only the name and returns the updated row', async () => {
    const client = createFakeClient({ tables: { profiles: { data: row, error: null } } })
    expect(await new ProfileDao(client).updateFullName('u1', 'Ana')).toEqual(row)

    const calls = client.log[0].calls
    expect(calls).toContainEqual(['update', { full_name: 'Ana' }])
    expect(calls).toContainEqual(['eq', 'id', 'u1'])
  })

  it('updateFullName throws when no row was updated', async () => {
    const client = createFakeClient({ tables: { profiles: { data: null, error: null } } })
    await expect(new ProfileDao(client).updateFullName('u1', 'Ana')).rejects.toThrow(
      'could not be updated'
    )
  })

  it('findById returns null when the profile does not exist', async () => {
    const client = createFakeClient({ tables: { profiles: { data: null, error: null } } })
    expect(await new ProfileDao(client).findById('nobody')).toBeNull()
  })
})
