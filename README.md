# BiblioFlow

BiblioFlow is a library-management project focused on making library services easier to access for members and easier to operate for library teams. The repository brings together the product's database foundation and client applications.

## Project components

- **Supabase backend** — PostgreSQL schema, authentication integration, row-level security, and database functions. The maintained migration source is [`supabase/migrations/`](supabase/migrations/).
- **Android member app** — Kotlin and Jetpack Compose application for account access, catalogue discovery, and member library activity. See the [mobile app guide](mobile-app/README.md).
- **Web client** — React/Vite workspace in [`biblioflow-web/`](biblioflow-web/). It is currently a starter scaffold.

## Current project status

The Android client has a working member-oriented implementation and builds as a debug APK. Automated tests and Android lint pass. Real-device recovery-flow validation, live Supabase integration validation, and release signing remain outstanding. The web client is still a starter scaffold.

See [`PROGRESS.md`](PROGRESS.md) for recent validation results, known limitations, and next steps.

## Development

Start with the guide for the component you are working on:

- [Android setup, features, configuration, and validation](mobile-app/README.md)
- [Supabase schema and deployment audit](docs/DEPLOYMENT_AUDIT.md)
- [Database security model](docs/SECURITY.md)

Local database checks use an isolated Supabase/Docker environment. They do not prove connectivity to, or change, any hosted Supabase project. Review the deployment audit and reconcile the target project's migration history before any remote deployment.

## Security

- Never place a Supabase `service_role` key, secret key, database password, or administrative credential in a client app.
- Keep local configuration and signing credentials out of Git.
- Treat Supabase row-level security and authorized database functions as the enforcement boundary for member data and circulation operations.
- Do not deploy migrations or change hosted project configuration without reviewing the target and obtaining the required authorization.
