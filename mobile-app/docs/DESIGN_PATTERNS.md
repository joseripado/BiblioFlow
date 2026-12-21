# Patrones de diseño en BiblioFlow Mobile

Este documento describe la implementación real de Singleton, DAO y Factory en `mobile-app/`.

## Singleton

El patrón Singleton garantiza que una clase tenga una única instancia compartida durante la ejecución. En BiblioFlow evita que Auth, PostgREST y el resto de la aplicación creen clientes Supabase independientes con estados o sesiones diferentes.

Está implementado en `app/src/main/java/com/bliblioflow/mobile/data/SupabaseClientFactory.kt`. `SupabaseClientFactory.instance` utiliza `by lazy`, por lo que la creación se aplaza hasta el primer uso y Kotlin sincroniza su inicialización. `SupabaseAppContainer` obtiene `SupabaseClientFactory.instance`. `create()` se conserva para construir clientes controlados en tests.

Si se crearan varios clientes podrían aparecer sesiones, configuración de almacenamiento o estado de renovación independientes. Esto no demuestra persistencia entre reinicios por sí solo: la persistencia de sesión depende además de la configuración de Auth y del almacenamiento de la plataforma.

## DAO

DAO (Data Access Object) separa el acceso técnico a datos de la coordinación del repositorio. Los DAO de `app/src/main/java/com/bliblioflow/mobile/data/dao/` conocen Supabase, ejecutan consultas/tablas/RPC y convierten DTOs.

- `ProfileDao`: perfiles y actualización de nombre.
- `CategoryDao`: categorías.
- `BookDao`: catálogo, detalle y disponibilidad.
- `DashboardDao`: dashboard mediante RPC.
- `LoanDao`: préstamos y renovación.
- `ReservationDao`: consultas y operaciones de reservas.
- `SanctionDao`: sanciones activas.

`SupabaseLibraryRepository` implementa la interfaz existente `LibraryRepository`, coordina los DAO, conserva `OperationResult`, configura los mensajes de error y mantiene conciliaciones ambiguas. Los DAO no conocen ViewModels ni Compose. DAO y Repository no son equivalentes: el DAO hace acceso de datos; el Repository aplica coordinación y el contrato usado por la aplicación.

## Factory

`DaoFactory.kt` recibe el `SupabaseClient` compartido y construye los siete DAO necesarios. `LibraryDaos` agrupa únicamente ese conjunto creado. La fábrica centraliza la composición y evita que `SupabaseAppContainer` conozca el constructor de cada implementación.

`SupabaseAppContainer` obtiene el cliente Singleton, llama a `DaoFactory(client).create()` y pasa `LibraryDaos` a `SupabaseLibraryRepository`.

```text
SupabaseClientFactory.instance
            |
            v
         DaoFactory
            |
            v
        LibraryDaos
  +---------+---------+
  |  ProfileDao etc.  |
  +---------+---------+
            |
            v
 SupabaseLibraryRepository
            |
            v
        MemberViewModel
```

Ejemplo real:

```kotlin
private val supabaseClient = SupabaseClientFactory.instance
private val daos = DaoFactory(supabaseClient).create()
private val libraryRepository = SupabaseLibraryRepository(daos)
```

## Tabla resumida

| Patrón | Archivo | Clase o elemento | Responsabilidad |
|---|---|---|---|
| Singleton | `data/SupabaseClientFactory.kt` | `SupabaseClientFactory.instance` | Compartir una instancia SupabaseClient lazy durante la ejecución. |
| Singleton | `data/SupabaseClientFactory.kt` | `create()` | Construcción controlada para tests y otros usos explícitos. |
| DAO | `data/dao/ProfileDao.kt` | `ProfileDao` / `SupabaseProfileDao` | Acceso y actualización de perfiles. |
| DAO | `data/dao/CategoryDao.kt` | `CategoryDao` / `SupabaseCategoryDao` | Consulta de categorías. |
| DAO | `data/dao/BookDao.kt` | `BookDao` / `SupabaseBookDao` | Catálogo, libro y disponibilidad. |
| DAO | `data/dao/DashboardDao.kt` | `DashboardDao` / `SupabaseDashboardDao` | Dashboard RPC. |
| DAO | `data/dao/LoanDao.kt` | `LoanDao` / `SupabaseLoanDao` | Préstamos y renovaciones. |
| DAO | `data/dao/ReservationDao.kt` | `ReservationDao` / `SupabaseReservationDao` | Reservas y cancelaciones. |
| DAO | `data/dao/SanctionDao.kt` | `SanctionDao` / `SupabaseSanctionDao` | Sanciones activas. |
| Factory | `data/dao/DaoFactory.kt` | `DaoFactory` | Construir todos los DAO con el cliente recibido. |
| Factory | `data/dao/LibraryDaos.kt` | `LibraryDaos` | Agrupar las dependencias DAO del repository. |
| Repository | `data/repository/LibraryRepository.kt` | `SupabaseLibraryRepository` | Coordinar DAO y convertir excepciones a `OperationResult`. |
