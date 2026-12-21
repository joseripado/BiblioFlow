package com.biblioflow.mobile.data.dao

data class LibraryDaos(
    val profile: ProfileDao,
    val category: CategoryDao,
    val book: BookDao,
    val dashboard: DashboardDao,
    val loan: LoanDao,
    val reservation: ReservationDao,
    val sanction: SanctionDao
)
