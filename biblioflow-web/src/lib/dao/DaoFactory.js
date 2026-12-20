import { supabase } from '../supabaseClient'
import { BookDao } from './BookDao'
import { CategoryDao } from './CategoryDao'
import { CopyDao } from './CopyDao'
import { ReservationDao } from './ReservationDao'
import { LoanDao } from './LoanDao'
import { SanctionDao } from './SanctionDao'
import { ProfileDao } from './ProfileDao'
import { DashboardDao } from './DashboardDao'

const REGISTRY = {
  book: BookDao,
  category: CategoryDao,
  copy: CopyDao,
  reservation: ReservationDao,
  loan: LoanDao,
  sanction: SanctionDao,
  profile: ProfileDao,
  dashboard: DashboardDao,
}

const instances = new Map()

/**
 * FACTORY pattern.
 * Pages ask for a DAO by name (DaoFactory.create('book')) and never use
 * `new` or know the concrete class. The factory chooses the class, injects the
 * shared Supabase client (the Singleton) and reuses the instance it already
 * built. Replacing the storage (for example with test doubles) only means
 * changing this file.
 */
export class DaoFactory {
  static create(type) {
    const DaoClass = REGISTRY[type]
    if (!DaoClass) {
      throw new Error(`Unknown DAO type: ${type}`)
    }
    if (!instances.has(type)) {
      instances.set(type, new DaoClass(supabase))
    }
    return instances.get(type)
  }
}
