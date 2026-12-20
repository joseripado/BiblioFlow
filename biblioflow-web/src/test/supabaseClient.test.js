import { describe, it, expect, vi } from 'vitest'

// vi.mock is moved above the imports, so the spy must be created with vi.hoisted.
const { createClient } = vi.hoisted(() => ({ createClient: vi.fn(() => ({ marker: 'client' })) }))
vi.mock('@supabase/supabase-js', () => ({ createClient }))

import { SupabaseConnection, supabase } from '../lib/supabaseClient'

// The client is created while the module is imported, before any test runs.
// Vitest may reset the spy between tests, so the count is read here, once.
const callsAtImport = createClient.mock.calls.length

describe('SupabaseConnection (Singleton pattern)', () => {
  it('always returns the same instance', () => {
    expect(SupabaseConnection.getInstance()).toBe(SupabaseConnection.getInstance())
  })

  it('created the Supabase client exactly once, when the module was loaded', () => {
    expect(callsAtImport).toBe(1)
  })

  it('does not create another client when the instance is requested again', () => {
    const before = createClient.mock.calls.length
    SupabaseConnection.getInstance()
    SupabaseConnection.getInstance()
    expect(createClient.mock.calls.length).toBe(before)
  })

  it('exports the client held by the single instance', () => {
    expect(supabase).toBe(SupabaseConnection.getInstance().client)
  })

  it('refuses to be built with new once the instance exists', () => {
    expect(() => new SupabaseConnection()).toThrow('getInstance')
  })
})
