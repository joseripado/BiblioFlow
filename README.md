# BiblioFlow

BiblioFlow is a Supabase-first library-management project. Its clients are intended to connect directly to Supabase Auth and Postgres; security and circulation rules are enforced in the database, not in an intermediate application backend.

## Android member experience

The member app provides Home, Explore, My Library, and Profile areas, with a saved light, dark, or system theme preference. Catalog access uses the deployed `books` and `categories` tables plus the aggregate `get_book_availability(UUID)` RPC. Member screens do not query physical copies.

The production database currently has migrations 1–8. Cover-image fields and the pending member-read RPCs are not assumed by the app. In particular, current member loan reads do not provide book titles; the app tells members when a title is unavailable rather than guessing.

Push notifications are not enabled. A real reminder feature needs a push provider such as Firebase Cloud Messaging, server-side scheduling or event delivery, device-token registration with appropriate access controls, member consent, and Android notification channels and permission handling. The app does not generate simulated notification success.
