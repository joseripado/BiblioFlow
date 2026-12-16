-- Reproducible Supabase preview/concurrency contract.
-- This file must be executed only in an isolated database with controlled fixtures.
-- It does not delete or modify production data.

BEGIN;

CREATE TEMP TABLE concurrency_fixture (
    key text PRIMARY KEY,
    id uuid
);

SELECT plan(8);

SELECT is(
    (SELECT COUNT(*) FROM pg_constraint
     WHERE conrelid = 'public.loans'::regclass
       AND conname = 'loans_copy_id_fkey'),
    1,
    'loans copy foreign key is present'
);

SELECT is(
    (SELECT COUNT(*) FROM pg_indexes
     WHERE schemaname = 'public'
       AND indexname = 'uq_active_loan_per_copy'),
    1,
    'active loan copy uniqueness is present'
);

SELECT is(
    (SELECT COUNT(*) FROM pg_indexes
     WHERE schemaname = 'public'
       AND indexname = 'uq_active_reservation_per_user_book'),
    1,
    'active reservation user/book uniqueness is present'
);

SELECT is(
    (SELECT COUNT(*) FROM pg_indexes
     WHERE schemaname = 'public'
       AND indexname = 'uq_ready_reservation_per_copy'),
    1,
    'ready reservation copy uniqueness is present'
);

SELECT is(
    (SELECT COUNT(*) FROM pg_indexes
     WHERE schemaname = 'public'
       AND indexname = 'uq_active_sanction_per_loan'),
    1,
    'active sanction loan uniqueness is present'
);

SELECT is(
    (SELECT COUNT(*) FROM pg_trigger
     WHERE tgrelid = 'public.sanctions'::regclass
       AND tgname = 'sanctions_sync_profile_status'
       AND NOT tgisinternal),
    1,
    'sanction profile synchronization trigger is present'
);

SELECT is(
    (SELECT COUNT(*) FROM pg_proc p
     JOIN pg_namespace n ON n.oid = p.pronamespace
     WHERE n.nspname = 'public'
       AND p.proname = 'daily_library_maintenance'),
    1,
    'daily maintenance replacement is present'
);

SELECT is(
    (SELECT COUNT(*) FROM cron.job
     WHERE jobname = 'biblioflow-daily-maintenance'
       AND active),
    1,
    'daily maintenance cron job is active'
);

SELECT * FROM finish();
ROLLBACK;
