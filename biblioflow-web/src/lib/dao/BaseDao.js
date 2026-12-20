/**
 * Base class of every DAO (Data Access Object).
 * A DAO is the only place that knows how data is stored and fetched
 * (tables, columns, RPC names). Pages ask a DAO for data and never build
 * Supabase queries themselves.
 */
export class BaseDao {
  constructor(client) {
    this.client = client
  }

  // Turns a Supabase { data, error } response into plain data, or throws an Error.
  unwrap({ data, error }) {
    if (error) {
      throw error instanceof Error ? error : Object.assign(new Error(error.message), error)
    }
    return data
  }
}
