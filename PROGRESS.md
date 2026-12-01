# BiblioFlow Progress

## Current overview

- The repository contains the Supabase database foundation, an Android member app, and a React/Vite web starter.
- `supabase/migrations/` is the maintained migration source.
- The Android app is implemented for member-facing workflows and produces a debug APK. It has not yet been verified end-to-end on a physical Android device or against the hosted Supabase project in the latest validation.
- The web client remains a starter scaffold; staff/admin client workflows are not implemented here.

## Android app

Implemented member workflows include sign-up/sign-in/sign-out, session persistence, password recovery, catalogue search and category filters, availability, book details, reservations and cancellation, loans and renewals, profile editing, dashboard summaries, and theme preferences.

Latest validation:

- `./gradlew test lintDebug assembleDebug --no-daemon --max-workers=1` — **passed**.
- Debug and release unit tests: **104 passed, 0 failures**.
- `lintDebug` completes successfully with **10 dependency-version advisories**.
- Debug APK: `mobile-app/app/build/outputs/apk/debug/app-debug.apk`.
- Password-recovery callback handling now waits before normal authenticated navigation, preventing the restored session from immediately routing to Home before the recovery callback is classified. This change is covered by unit tests, but still needs a real email-link test on a device.
- `assembleRelease` currently fails because `mobile-app/keystore.properties` (and its configured release keystore) is not present. No release-signed APK is available.
- The local Android setting `BIBLIOFLOW_USE_PENDING_READ_RPCS` is `false`; keep it disabled until the matching database migrations are deliberately deployed and verified.

See [`mobile-app/README.md`](mobile-app/README.md) for setup, operations, and the Android-specific validation boundary.

## Supabase database

- PostgreSQL/Supabase migrations, RLS policies, functions, local CLI configuration, seed file, and SQL contract tests are checked in.
- The local migrations include later member-read/catalogue RPC changes. The project state reported by the owner has migrations 1–8 deployed remotely; later local migrations must not be assumed to exist in production.
- Do not link, push, or otherwise modify a hosted database as part of local validation. Read [`docs/DEPLOYMENT_AUDIT.md`](docs/DEPLOYMENT_AUDIT.md) before any proposed deployment.
- Earlier local database validation is documented in the deployment audit. It is not evidence of live Supabase connectivity.

## Remaining work

1. Install the current debug APK on a physical Android device and verify recovery from a newly issued email link through successful password update and subsequent login.
2. Perform an explicitly authorized integration test against the existing hosted Supabase project using synthetic accounts and non-destructive reads first.
3. Configure and protect a release signing keystore before attempting a signed Play release.
4. Review dependency advisory updates separately for compatibility; do not upgrade versions solely to silence lint.
5. Decide the scope and implementation plan for web and staff/admin clients.

## Validation and deployment principle

Unit tests, lint, APK assembly, and isolated local database tests are separate from physical-device testing and hosted-project integration. Report each boundary accurately. No remote migration deployment should be inferred from local results.
