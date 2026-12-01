# BiblioFlow Android

BiblioFlow Android is the Kotlin and Jetpack Compose member client for the BiblioFlow library platform. It connects directly to the configured Supabase project using the Supabase Kotlin SDK; member access is subject to the backend's authentication and row-level security.

## Scope and features

The app currently provides member-oriented flows:

- Email sign-up, sign-in, session persistence, and sign-out.
- Password recovery by email deep link, followed by a new-password and confirmation form.
- Catalogue search, category filtering, paginated results, availability, book details, and HTTPS cover images when the configured backend supports them.
- Reservations for unavailable titles and reservation cancellation.
- Member dashboard, active/overdue/returned loans, renewals, reservations, and active sanction notices.
- Profile name editing and system/light/dark theme selection.

This client does not provide librarian/admin management screens. Those privileges are not granted by the Android client.

## Tech stack

- Kotlin, coroutines, and `StateFlow`.
- Jetpack Compose and Material 3.
- MVVM with domain repository interfaces and a Supabase-backed data layer.
- Type-safe Navigation Compose.
- Supabase Kotlin Auth and PostgREST SDKs.
- Coil Compose for book cover images.

## Requirements

- Android Studio or a compatible JDK 17 and Android SDK installation.
- Android SDK platform/build tools for API 36.
- An existing Supabase project URL and **publishable** client key.

The configured project is the existing BiblioFlow Supabase project. Do not create a replacement project. Never put a `service_role` key, secret key, database password, or administrative credential in the Android app.

## Local configuration

Create `mobile-app/local.properties` (this file is local configuration and must not be committed) with:

```properties
SUPABASE_URL=https://xinbwmxpzmdcqbhryxrr.supabase.co
SUPABASE_PUBLISHABLE_KEY=YOUR_SUPABASE_PUBLISHABLE_KEY
BIBLIOFLOW_USE_PENDING_READ_RPCS=false
```

Use the project's public publishable key only. Do not copy a secret or `service_role` key into this file or any other Android resource.

`BIBLIOFLOW_USE_PENDING_READ_RPCS` defaults to `false` for compatibility with the deployed production schema. Enabling it makes the app call additional member catalogue/read RPCs present in later local migrations. Do not set it to `true` until those migrations have been reviewed, explicitly deployed to the intended project, and verified there.

### Password recovery redirect

The app requests recovery emails with this redirect:

```text
biblioflow://auth/reset-password
```

The Android manifest registers the `biblioflow` scheme and `auth` host. Add the exact redirect to **Supabase Dashboard → Authentication → URL Configuration → Redirect URLs**. The app's default authentication callback is `biblioflow://auth`; retain it in the allowlist if signup or other auth callbacks use it.

## Build and test

From this directory:

```sh
./gradlew test
./gradlew lintDebug
./gradlew assembleDebug
```

The debug APK is written to:

```text
app/build/outputs/apk/debug/app-debug.apk
```

The debug variant uses the application ID `com.biblioflow.mobile.debug`. Debug builds include a separate crash-diagnostics launcher for collecting sanitized startup crash reports.

## Release signing

Release builds require a private signing keystore and a local `keystore.properties` file. Start from `keystore.properties.example`, set real signing values locally, and keep both the properties file and keystore out of source control. Do not use the example placeholder passwords.

The release build cannot currently be packaged until a valid release keystore is supplied:

```sh
./gradlew assembleRelease
```

## Current status and verification limits

- Latest recorded Android validation: **104 debug/release unit tests passed**, `lintDebug` passed, and `assembleDebug` passed.
- Lint currently reports **10 dependency-version advisories**; these are not lint failures.
- Password-recovery callback ordering has a regression test, but the complete recovery email → Android deep link → Supabase password update flow still requires verification on a physical device.
- Android unit tests and a successful APK build do **not** prove connectivity to the hosted Supabase project. Live integration has not been established by those checks.
- No production migration, schema, policy, or data change is performed by these Android build/test commands.

See [`../PROGRESS.md`](../PROGRESS.md) for repository-wide status and [`../docs/DEPLOYMENT_AUDIT.md`](../docs/DEPLOYMENT_AUDIT.md) before any database deployment discussion.
