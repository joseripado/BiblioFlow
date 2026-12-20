import { createClient } from '@supabase/supabase-js'

/**
 * SINGLETON pattern.
 * The whole web app shares one Supabase connection: it keeps the logged-in
 * session, the token refresh timer and the auth listeners. Creating a second
 * client would split that state, so the constructor refuses a second instance
 * and every caller goes through SupabaseConnection.getInstance().
 */
export class SupabaseConnection {
  static #instance = null
  #client

  constructor() {
    if (SupabaseConnection.#instance) {
      throw new Error('Use SupabaseConnection.getInstance() instead of new.')
    }
    this.#client = createClient(
      import.meta.env.VITE_SUPABASE_URL,
      import.meta.env.VITE_SUPABASE_PUBLISHABLE_KEY
    )
  }

  static getInstance() {
    if (!SupabaseConnection.#instance) {
      SupabaseConnection.#instance = new SupabaseConnection()
    }
    return SupabaseConnection.#instance
  }

  get client() {
    return this.#client
  }
}

// Same export name as before, so existing imports keep working.
export const supabase = SupabaseConnection.getInstance().client
