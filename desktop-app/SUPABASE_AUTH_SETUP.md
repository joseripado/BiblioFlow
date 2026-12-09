# Supabase Authentication Setup

BiblioFlow Desktop requires a Supabase project URL and a **public** Supabase key at startup. The desktop client uses the Supabase Auth and Data REST APIs. It does not load a `.env` file.

## Configure the application

Set these per-user environment variables in Windows before launching the application:

- `BIBLIOFLOW_SUPABASE_URL`: the HTTPS URL of the Supabase project.
- `BIBLIOFLOW_SUPABASE_PUBLIC_KEY`: the project's publishable key (`sb_publishable_...`) or legacy `anon` key.

For the current PowerShell session only:

```powershell
$env:BIBLIOFLOW_SUPABASE_URL = "https://<project-ref>.supabase.co"
$env:BIBLIOFLOW_SUPABASE_PUBLIC_KEY = "<publishable-or-anon-key>"
```

For a persistent Windows user configuration, use the Windows Environment Variables settings or run:

```powershell
[Environment]::SetEnvironmentVariable("BIBLIOFLOW_SUPABASE_URL", "https://<project-ref>.supabase.co", "User")
[Environment]::SetEnvironmentVariable("BIBLIOFLOW_SUPABASE_PUBLIC_KEY", "<publishable-or-anon-key>", "User")
```

Restart VS Code or the application after changing persistent environment variables so the new process receives them. Do not put credentials in source files or commit them. **Never configure a service-role key or a Supabase secret key in this application.** Startup rejects those key types.

The public key is not an authorization grant. Supabase Row Level Security remains authoritative for all data access.

## Session and account requirements

The application stores only the Supabase access token, refresh token, expiry, user ID, and email. On Windows, the session file is protected with DPAPI for the current Windows user in `%LOCALAPPDATA%\BiblioFlow\auth\session.dat`. Passwords are used only for the sign-in request and are not persisted.

On sign-in and session restoration, the application reads the authenticated user's own `profiles` row and requires a matching user ID, a supported role (`member`, `librarian`, or `admin`), and `active` status. Missing, inactive, or unverifiable profiles do not open the main interface.

## First administrator provisioning

New accounts receive the `member` role by default. The desktop application cannot grant or change roles. The first active administrator must be provisioned through a trusted process outside this desktop client. Do not add a service-role key or an in-app elevation flow to accomplish provisioning.

After authentication, Catalog and Copies use Supabase Data REST with the signed-in access token and remain subject to the database's RLS policies. Dashboard, Members, Loans, Reservations, Sanctions, Reports, and Settings continue to use their existing mock services.

Book copy totals are derived from physical copy records for librarians and administrators. Members cannot read those records, so the public availability RPC supplies only the available-copy count; the UI does not report a total for members. The current books table has no cover-image URL column, so cover URLs cannot be persisted by the Supabase-backed catalog.
