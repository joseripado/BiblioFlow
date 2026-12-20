// Test double for the Supabase client. It records every call and answers with
// the responses given by the test, so DAOs can be tested without a network.
//
//   tables: { books: { data: [...], error: null } }   answer for from('books')...
//   rpcs:   { renew_loan: { data: 1, error: null } }  answer (or function of args) for rpc(name, args)

export function createFakeClient({ tables = {}, rpcs = {} } = {}) {
  const log = []

  function builder(table) {
    const calls = []
    const query = {}
    for (const method of ['select', 'eq', 'in', 'order', 'limit', 'update', 'maybeSingle']) {
      query[method] = (...args) => {
        calls.push([method, ...args])
        return query
      }
    }
    // Makes `await query` return the prepared response, like the real builder.
    query.then = (resolve, reject) =>
      Promise.resolve(tables[table] ?? { data: null, error: null }).then(resolve, reject)
    log.push({ type: 'from', table, calls })
    return query
  }

  return {
    log,
    from: (table) => builder(table),
    rpc: (name, args) => {
      log.push({ type: 'rpc', name, args })
      const handler = rpcs[name]
      const response = typeof handler === 'function' ? handler(args) : handler
      return Promise.resolve(response ?? { data: null, error: null })
    },
  }
}

export const rpcCalls = (client, name) =>
  client.log.filter((entry) => entry.type === 'rpc' && entry.name === name)
