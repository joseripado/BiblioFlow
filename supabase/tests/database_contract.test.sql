CREATE EXTENSION IF NOT EXISTS pgtap WITH SCHEMA extensions;
SET search_path = extensions, public;

BEGIN;

SELECT plan(104);

INSERT INTO auth.users (id, email) VALUES
    ('10000000-0000-0000-0000-000000000001', 'staff@example.test'),
    ('10000000-0000-0000-0000-000000000002', 'borrower@example.test'),
    ('10000000-0000-0000-0000-000000000003', 'first-member@example.test'),
    ('10000000-0000-0000-0000-000000000004', 'second-member@example.test'),
    ('10000000-0000-0000-0000-000000000005', 'admin@example.test'),
    ('10000000-0000-0000-0000-000000000006', 'new-staff@example.test');

UPDATE public.profiles
SET role = 'librarian'
WHERE id = '10000000-0000-0000-0000-000000000001';

UPDATE public.profiles
SET role = 'admin'
WHERE id = '10000000-0000-0000-0000-000000000005';

INSERT INTO public.categories (id, name)
VALUES ('40000000-0000-0000-0000-000000000001', 'Test category');

INSERT INTO public.books (id, title, authors, isbn, category_id)
VALUES (
    '20000000-0000-0000-0000-000000000001',
    'Database test fixture',
    'BiblioFlow test',
    '0000000000001',
    '40000000-0000-0000-0000-000000000001'
);

INSERT INTO public.copies (id, book_id, inventory_code)
VALUES (
    '30000000-0000-0000-0000-000000000001',
    '20000000-0000-0000-0000-000000000001',
    'BF-TEST-1'
);

SELECT has_table('profiles', 'public');
SELECT has_table('categories', 'public');
SELECT has_table('books', 'public');
SELECT has_table('copies', 'public');
SELECT has_table('loans', 'public');
SELECT has_table('reservations', 'public');
SELECT has_table('sanctions', 'public');
SELECT has_column('books', 'cover_image_url', 'public');

SELECT ok(
    (SELECT bool_and(c.relrowsecurity)
     FROM pg_catalog.pg_class AS c
     JOIN pg_catalog.pg_namespace AS n ON n.oid = c.relnamespace
     WHERE n.nspname = 'public'
       AND c.relname IN ('profiles', 'categories', 'books', 'copies', 'loans', 'reservations', 'sanctions')),
    'RLS is enabled on each application table'
);

SELECT ok(has_column_privilege('authenticated', 'public.profiles', 'full_name', 'UPDATE'),
          'members may update their profile name');
SELECT ok(NOT has_column_privilege('authenticated', 'public.profiles', 'role', 'UPDATE'),
          'clients cannot update profile roles directly');
SELECT ok(NOT has_column_privilege('authenticated', 'public.profiles', 'status', 'UPDATE'),
          'clients cannot update profile status directly');
SELECT ok(NOT has_table_privilege('authenticated', 'public.loans', 'INSERT'),
          'clients cannot insert loans directly');
SELECT ok(NOT has_table_privilege('authenticated', 'public.loans', 'UPDATE'),
          'clients cannot update loan state directly');
SELECT ok(NOT has_table_privilege('authenticated', 'public.reservations', 'INSERT'),
          'clients must use the reservation RPC');
SELECT ok(NOT has_table_privilege('authenticated', 'public.reservations', 'UPDATE'),
          'clients cannot update reservation state directly');
SELECT ok(NOT has_table_privilege('authenticated', 'public.sanctions', 'INSERT'),
          'clients cannot insert sanctions directly');
SELECT ok(NOT has_table_privilege('authenticated', 'public.sanctions', 'UPDATE'),
          'clients cannot update sanction state directly');

SELECT ok(
    to_regprocedure('public.create_loan(uuid,uuid)') IS NOT NULL
    AND to_regprocedure('public.return_loan(uuid)') IS NOT NULL
    AND to_regprocedure('public.create_reservation(uuid)') IS NOT NULL
    AND to_regprocedure('public.cancel_reservation(uuid)') IS NOT NULL
    AND to_regprocedure('public.pickup_reservation(uuid)') IS NOT NULL
    AND to_regprocedure('public.renew_loan(uuid)') IS NOT NULL
    AND to_regprocedure('public.get_available_copies(uuid)') IS NOT NULL
    AND to_regprocedure('public.get_books_availability(uuid[])') IS NOT NULL
    AND to_regprocedure('public.get_member_loans()') IS NOT NULL
    AND to_regprocedure('public.get_member_catalog_page(text,integer,integer)') IS NOT NULL
    AND to_regprocedure('public.get_user_dashboard(uuid)') IS NOT NULL
    AND to_regprocedure('public.set_profile_role(uuid,public.profile_role)') IS NOT NULL,
    'the client RPC surface is implemented'
);

SELECT ok(
    has_function_privilege('anon', 'public.get_member_catalog_page(text,integer,integer)', 'EXECUTE')
    AND has_function_privilege('authenticated', 'public.get_member_catalog_page(text,integer,integer)', 'EXECUTE'),
    'anonymous and authenticated clients can read the safe paged catalog'
);
SET LOCAL ROLE anon;
SELECT is(
    (SELECT COUNT(*)::INTEGER FROM public.books),
    1,
    'anonymous users can read the public catalog'
);
SELECT is(
    (SELECT COUNT(*)::INTEGER FROM public.categories),
    1,
    'anonymous users can read public categories'
);
SELECT is(
    (SELECT COUNT(*)::INTEGER FROM public.get_member_catalog_page(NULL, 30, 0)),
    1,
    'anonymous users can call the bounded catalog RPC'
);
SELECT is(
    public.get_book_availability('20000000-0000-0000-0000-000000000001'),
    1::BIGINT,
    'anonymous users can read aggregate availability'
);
SELECT throws_ok(
    'SELECT id FROM public.copies',
    '42501',
    'permission denied for table copies',
    'anonymous users cannot read physical copies'
);
RESET ROLE;
SELECT is(
    (SELECT available_copies
     FROM public.get_member_catalog_page(NULL, 30, 0)
     WHERE id = '20000000-0000-0000-0000-000000000001'),
    1::BIGINT,
    'catalog results expose availability counts without copy details'
);
SELECT throws_ok(
    'SELECT * FROM public.get_member_catalog_page(NULL, 100, 0)',
    'P0001',
    'Invalid catalog page request',
    'catalog page size is bounded'
);
SELECT throws_ok(
    'SELECT * FROM public.get_member_catalog_page(NULL, NULL, 0)',
    'P0001',
    'Invalid catalog page request',
    'catalog page limit cannot be NULL'
);
SELECT throws_ok(
    'SELECT * FROM public.get_member_catalog_page(NULL, 30, NULL)',
    'P0001',
    'Invalid catalog page request',
    'catalog page offset cannot be NULL'
);
SELECT throws_ok(
    'SELECT * FROM public.get_member_catalog_page(NULL, 0, 0)',
    'P0001',
    'Invalid catalog page request',
    'catalog page limit must be positive'
);
SELECT throws_ok(
    'SELECT * FROM public.get_member_catalog_page(NULL, 30, -1)',
    'P0001',
    'Invalid catalog page request',
    'catalog page offset cannot be negative'
);
SELECT throws_ok(
    'SELECT * FROM public.get_member_catalog_page(NULL, 30, 100001)',
    'P0001',
    'Invalid catalog page request',
    'catalog page offset is bounded'
);
SELECT is(
    (SELECT available_copies
     FROM public.get_books_availability(
         ARRAY['20000000-0000-0000-0000-000000000001']::UUID[]
     )
     WHERE book_id = '20000000-0000-0000-0000-000000000001'),
    1::BIGINT,
    'bulk availability returns only the aggregate count'
);
SELECT throws_ok(
    'SELECT * FROM public.get_books_availability(NULL::UUID[])',
    'P0001',
    'Invalid book availability request',
    'bulk availability rejects NULL arrays'
);
SELECT throws_ok(
    'SELECT * FROM public.get_books_availability(ARRAY[]::UUID[])',
    'P0001',
    'Invalid book availability request',
    'bulk availability rejects empty arrays'
);
SELECT throws_ok(
    'SELECT * FROM public.get_books_availability(array_fill(''20000000-0000-0000-0000-000000000001''::UUID, ARRAY[51]))',
    'P0001',
    'Invalid book availability request',
    'bulk availability rejects more than fifty books'
);
SELECT throws_ok(
    'SELECT * FROM public.get_books_availability(ARRAY[''20000000-0000-0000-0000-000000000001''::UUID, NULL::UUID])',
    'P0001',
    'Invalid book availability request',
    'bulk availability rejects NULL book IDs'
);
SELECT throws_ok(
    'SELECT * FROM public.get_books_availability(ARRAY[[''20000000-0000-0000-0000-000000000001''::UUID]])',
    'P0001',
    'Invalid book availability request',
    'bulk availability rejects multidimensional arrays'
);
SELECT is(
    public.get_book_availability('20000000-0000-0000-0000-000000000099'),
    0::BIGINT,
    'availability for an unknown book exposes only a zero count'
);
SELECT ok(
    pg_get_function_result('public.get_member_loans()'::regprocedure)
        NOT ILIKE '%user_id%'
    AND pg_get_function_result('public.get_member_loans()'::regprocedure)
        NOT ILIKE '%copy_id%'
    AND pg_get_function_result('public.get_member_loans()'::regprocedure)
        NOT ILIKE '%inventory_code%'
    AND pg_get_function_result('public.get_member_loans()'::regprocedure)
        NOT ILIKE '%location%',
    'member loan RPC returns no user or physical-copy fields'
);

SELECT ok(
    has_function_privilege('authenticated', 'public.create_reservation(uuid)', 'EXECUTE')
    AND has_function_privilege('authenticated', 'public.set_profile_role(uuid,public.profile_role)', 'EXECUTE')
    AND has_function_privilege('authenticated', 'public.get_member_loans()', 'EXECUTE')
    AND has_function_privilege('anon', 'public.get_books_availability(uuid[])', 'EXECUTE')
    AND NOT has_function_privilege('anon', 'public.create_reservation(uuid)', 'EXECUTE')
    AND NOT has_function_privilege('anon', 'public.get_member_loans()', 'EXECUTE')
    AND NOT has_function_privilege('anon', 'public.set_profile_role(uuid,public.profile_role)', 'EXECUTE'),
    'authenticated clients may call RPCs, while anonymous clients may not'
);

SELECT ok(
    NOT EXISTS (
        SELECT 1
        FROM pg_catalog.pg_proc AS p
        WHERE p.oid IN (
            'public.handle_new_user()'::regprocedure,
            'public.is_admin()'::regprocedure,
            'public.is_librarian_or_admin()'::regprocedure,
            'public.dispatch_next_reservation(uuid)'::regprocedure,
            'public.daily_library_maintenance()'::regprocedure,
            'public.create_loan(uuid,uuid)'::regprocedure,
            'public.return_loan(uuid)'::regprocedure,
            'public.create_reservation(uuid)'::regprocedure,
            'public.cancel_reservation(uuid)'::regprocedure,
            'public.pickup_reservation(uuid)'::regprocedure,
            'public.renew_loan(uuid)'::regprocedure,
            'public.get_books_availability(uuid[])'::regprocedure,
            'public.get_member_loans()'::regprocedure,
            'public.get_member_catalog_page(text,integer,integer)'::regprocedure,
            'public.get_user_dashboard(uuid)'::regprocedure,
            'public.set_profile_role(uuid,public.profile_role)'::regprocedure
        )
        AND (
            NOT p.prosecdef
            OR NOT EXISTS (
                SELECT 1
                FROM unnest(p.proconfig) AS setting
                WHERE setting LIKE 'search_path=pg_catalog,%'
                  AND setting LIKE '%pg_temp'
            )
            OR (
                p.oid = 'public.get_member_loans()'::regprocedure
                AND pg_get_function_result(p.oid) LIKE '%copy_id%'
            )
        )
    ),
    'privileged functions are SECURITY DEFINER with a fixed safe search_path'
);

SELECT ok(
    EXISTS (
        SELECT 1
        FROM cron.job
        WHERE jobname = 'biblioflow-daily-maintenance'
          AND schedule = '0 0 * * *'
    ),
    'daily maintenance is scheduled at midnight'
);

SELECT ok(
    upper(trim(current_setting('cron.timezone', true))) IN ('UTC', 'GMT', 'ETC/UTC', 'ETC/GMT'),
    'pg_cron uses the documented UTC-equivalent timezone'
);

SELECT ok(
    EXISTS (
        SELECT 1
        FROM public.profiles
        WHERE id = '10000000-0000-0000-0000-000000000003'
          AND role = 'member'
          AND status = 'active'
    ),
    'the auth trigger creates a default active member profile'
);

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000001', true);
SET LOCAL ROLE authenticated;
SELECT ok(
    public.is_librarian_or_admin() AND NOT public.is_admin(),
    'librarian role has circulation access but not admin privileges'
);
SELECT is(
    (SELECT COUNT(*)::INTEGER FROM public.copies),
    1,
    'librarian RLS permits physical-copy access'
);
SELECT throws_ok(
    'SELECT public.set_profile_role(''10000000-0000-0000-0000-000000000003'', ''admin''::public.profile_role)',
    '42501',
    'Librarians can only switch members and librarians',
    'a librarian cannot promote a user to admin'
);
SELECT is(
    (public.create_loan(
        '30000000-0000-0000-0000-000000000001',
        '10000000-0000-0000-0000-000000000002'
    )).status,
    'active'::public.loan_status,
    'a librarian can create an active loan for a member'
);
RESET ROLE;

UPDATE public.loans
SET id = '50000000-0000-0000-0000-000000000001'
WHERE copy_id = '30000000-0000-0000-0000-000000000001';

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000005', true);
SET LOCAL ROLE authenticated;
SELECT ok(
    public.is_admin() AND public.is_librarian_or_admin(),
    'admin role has admin and circulation privileges'
);
SELECT lives_ok(
    'SELECT public.set_profile_role(''10000000-0000-0000-0000-000000000006'', ''librarian''::public.profile_role)',
    'admin can assign an active profile a staff role'
);
SELECT throws_ok(
    'SELECT public.set_profile_role(''10000000-0000-0000-0000-000000000005'', ''member''::public.profile_role)',
    'P0001',
    'At least one active admin must remain',
    'the last active admin cannot be demoted'
);
RESET ROLE;

SELECT ok(
    (SELECT status = 'on_loan'
     FROM public.copies
     WHERE id = '30000000-0000-0000-0000-000000000001'),
    'creating a loan marks its copy on loan'
);

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000002', true);
SET LOCAL ROLE authenticated;
SELECT ok(
    NOT public.is_admin() AND NOT public.is_librarian_or_admin(),
    'member role has no staff or admin privileges'
);
SELECT is(
    (SELECT COUNT(*)::INTEGER FROM public.get_member_loans()),
    1,
    'member loan RPC returns the authenticated member loan'
);
SELECT is(
    (SELECT book_title FROM public.get_member_loans()),
    'Database test fixture',
    'member loan RPC returns public book details'
);
SELECT is(
    (SELECT COUNT(*)::INTEGER FROM public.copies),
    0,
    'member RLS hides physical copies'
);
SELECT is(
    (SELECT COUNT(*)::INTEGER FROM public.profiles WHERE id <> auth.uid()),
    0,
    'member RLS hides other profiles'
);
SELECT is(
    (SELECT COUNT(*)::INTEGER FROM public.loans WHERE user_id <> auth.uid()),
    0,
    'member RLS hides other members loans'
);
SELECT is(
    (public.get_user_dashboard()).active_loans,
    1,
    'dashboard returns the callers active-loan count'
);
SELECT is(
    (public.renew_loan((SELECT id FROM public.loans WHERE user_id = auth.uid()))).renewals_count,
    1,
    'member can renew an eligible loan'
);
RESET ROLE;
UPDATE public.loans SET renewals_count = 2 WHERE user_id = auth.uid();
SET LOCAL ROLE authenticated;
SELECT throws_ok(
    'SELECT public.renew_loan((SELECT id FROM public.loans WHERE user_id = auth.uid()))',
    'P0001',
    'Loan renewal limit reached',
    'loan renewal limit is enforced'
);
RESET ROLE;

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000003', true);
SET LOCAL ROLE authenticated;
SELECT throws_ok(
    'SELECT public.get_user_dashboard(''10000000-0000-0000-0000-000000000002'')',
    '42501',
    'You cannot view another user dashboard',
    'dashboard RPC denies another members data'
);
SELECT throws_ok(
    'SELECT public.renew_loan(''50000000-0000-0000-0000-000000000001'')',
    '42501',
    'You cannot renew this loan',
    'member cannot renew another members loan'
);
RESET ROLE;

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000003', true);
SET LOCAL ROLE authenticated;
SELECT is(
    (SELECT COUNT(*)::INTEGER FROM public.profiles),
    1,
    'member profile RLS exposes only the caller profile'
);
SELECT is(
    (SELECT COUNT(*)::INTEGER FROM public.get_member_loans()),
    0,
    'member loan RPC does not expose another member loan'
);
RESET ROLE;

UPDATE public.loans
SET loan_date = NOW() - INTERVAL '3 days',
    due_date = NOW() - INTERVAL '1 day'
WHERE copy_id = '30000000-0000-0000-0000-000000000001';

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000003', true);
SET LOCAL ROLE authenticated;
SELECT is(
    (public.create_reservation('20000000-0000-0000-0000-000000000001')).status,
    'pending'::public.reservation_status,
    'the first reservation joins the pending queue while the copy is loaned'
);
RESET ROLE;

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000004', true);
SET LOCAL ROLE authenticated;
SELECT is(
    (public.create_reservation('20000000-0000-0000-0000-000000000001')).status,
    'pending'::public.reservation_status,
    'the second reservation joins the pending queue'
);
SELECT is(
    (public.get_user_dashboard()).pending_reservations,
    1,
    'dashboard returns the callers reservation counts'
);
RESET ROLE;

SELECT ok(
    (SELECT count(*) = 2
     FROM public.reservations
     WHERE book_id = '20000000-0000-0000-0000-000000000001'
       AND status = 'pending'),
    'members can queue reservations while all copies are loaned'
);

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000001', true);
SET LOCAL ROLE authenticated;
SELECT is(
    (public.return_loan(
        (SELECT id FROM public.loans WHERE copy_id = '30000000-0000-0000-0000-000000000001')
    )).status,
    'returned'::public.loan_status,
    'returning a loan records the returned state'
);
RESET ROLE;

SELECT ok(
    EXISTS (
        SELECT 1
        FROM public.sanctions
        WHERE user_id = '10000000-0000-0000-0000-000000000002'
          AND status = 'active'
          AND end_date - start_date = INTERVAL '1 day'
    )
    AND EXISTS (
        SELECT 1
        FROM public.profiles
        WHERE id = '10000000-0000-0000-0000-000000000002'
          AND status = 'sanctioned'
    ),
    'a one-day late return creates a one-day sanction and sanctions its borrower'
);

SELECT ok(
    EXISTS (
        SELECT 1
        FROM public.reservations
        WHERE user_id = '10000000-0000-0000-0000-000000000003'
          AND status = 'ready_for_pickup'
          AND pickup_deadline > NOW()
          AND pickup_deadline <= NOW() + INTERVAL '3 days'
    ),
    'return dispatches the oldest reservation with a three-day pickup window'
);
SELECT ok(
    (SELECT status = 'reserved'
     FROM public.copies
     WHERE id = '30000000-0000-0000-0000-000000000001'),
    'the dispatched copy is marked reserved'
);
SELECT ok(
    EXISTS (
        SELECT 1
        FROM public.reservations
        WHERE user_id = '10000000-0000-0000-0000-000000000004'
          AND status = 'pending'
    ),
    'the later reservation remains pending when only one copy is available'
);

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000004', true);
SET LOCAL ROLE authenticated;
SELECT is(
    (public.cancel_reservation(
        (SELECT id FROM public.reservations
         WHERE user_id = auth.uid()
           AND status = 'pending')
    )).status,
    'cancelled'::public.reservation_status,
    'reservation owner can cancel a pending reservation'
);
RESET ROLE;

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000001', true);
SET LOCAL ROLE authenticated;
SELECT is(
    (public.pickup_reservation(
        (SELECT id FROM public.reservations
         WHERE user_id = '10000000-0000-0000-0000-000000000003')
    )).status,
    'completed'::public.reservation_status,
    'pickup completes the FIFO reservation'
);
RESET ROLE;
SELECT ok(
    (SELECT status = 'on_loan'
     FROM public.copies
     WHERE id = '30000000-0000-0000-0000-000000000001')
    AND EXISTS (
        SELECT 1
        FROM public.loans
        WHERE user_id = '10000000-0000-0000-0000-000000000003'
          AND copy_id = '30000000-0000-0000-0000-000000000001'
          AND status = 'active'
    ),
    'pickup creates a loan and marks the copy on loan'
);

SELECT set_config('request.jwt.claim.sub', '', true);
SET LOCAL ROLE anon;
SELECT ok(
    NOT has_function_privilege('anon', 'public.get_member_loans()', 'EXECUTE')
    AND NOT has_function_privilege('anon', 'public.get_user_dashboard(uuid)', 'EXECUTE')
    AND NOT has_function_privilege('anon', 'public.is_admin()', 'EXECUTE')
    AND NOT has_function_privilege('anon', 'public.is_librarian_or_admin()', 'EXECUTE'),
    'anonymous role cannot execute member, dashboard, or staff functions'
);
RESET ROLE;

INSERT INTO public.copies (id, book_id, inventory_code)
VALUES (
    '30000000-0000-0000-0000-000000000002',
    '20000000-0000-0000-0000-000000000001',
    'BF-TEST-2'
);

UPDATE public.reservations
SET requested_at = NOW() - INTERVAL '2 days',
    copy_id = '30000000-0000-0000-0000-000000000002',
    status = 'ready_for_pickup',
    pickup_deadline = NOW() - INTERVAL '1 minute'
WHERE user_id = '10000000-0000-0000-0000-000000000004'
  AND book_id = '20000000-0000-0000-0000-000000000001';

UPDATE public.copies
SET status = 'reserved'
WHERE id = '30000000-0000-0000-0000-000000000002';

INSERT INTO public.reservations (user_id, book_id, requested_at)
VALUES (
    '10000000-0000-0000-0000-000000000003',
    '20000000-0000-0000-0000-000000000001',
    NOW() - INTERVAL '1 minute'
);

UPDATE public.loans
SET loan_date = NOW() - INTERVAL '3 days',
    due_date = NOW() - INTERVAL '1 hour'
WHERE user_id = '10000000-0000-0000-0000-000000000003'
  AND copy_id = '30000000-0000-0000-0000-000000000001'
  AND status = 'active';

UPDATE public.sanctions
SET start_date = NOW() - INTERVAL '2 days',
    end_date = NOW() - INTERVAL '1 minute'
WHERE user_id = '10000000-0000-0000-0000-000000000002'
  AND status = 'active';

SELECT ok(
    (SELECT updated_loans = 1
            AND expired_reservations = 1
            AND released_copies = 1
            AND expired_sanctions = 1
            AND reactivated_profiles = 1
     FROM public.daily_library_maintenance()),
    'daily maintenance reports and processes overdue, expired, and released records'
);
SELECT ok(
    EXISTS (
        SELECT 1
        FROM public.loans
        WHERE user_id = '10000000-0000-0000-0000-000000000003'
          AND copy_id = '30000000-0000-0000-0000-000000000001'
          AND status = 'overdue'
    ),
    'daily maintenance marks unpaid loans overdue'
);
SELECT ok(
    EXISTS (
        SELECT 1
        FROM public.reservations
        WHERE user_id = '10000000-0000-0000-0000-000000000004'
          AND status = 'expired'
    )
    AND EXISTS (
        SELECT 1
        FROM public.reservations
        WHERE user_id = '10000000-0000-0000-0000-000000000003'
          AND copy_id = '30000000-0000-0000-0000-000000000002'
          AND status = 'ready_for_pickup'
    )
    AND (SELECT status = 'reserved'
         FROM public.copies
         WHERE id = '30000000-0000-0000-0000-000000000002'),
    'expired pickup copies are released and reassigned FIFO'
);
SELECT ok(
    EXISTS (
        SELECT 1
        FROM public.sanctions
        WHERE user_id = '10000000-0000-0000-0000-000000000002'
          AND status = 'expired'
    )
    AND EXISTS (
        SELECT 1
        FROM public.profiles
        WHERE id = '10000000-0000-0000-0000-000000000002'
          AND status = 'active'
    ),
    'maintenance expires sanctions and reactivates eligible profiles'
);

INSERT INTO public.books (id, title, authors, isbn, category_id)
VALUES
    (
        '20000000-0000-0000-0000-000000000002',
        'Pending cancellation fixture',
        'BiblioFlow test',
        '0000000000002',
        '40000000-0000-0000-0000-000000000001'
    ),
    (
        '20000000-0000-0000-0000-000000000003',
        'FIFO cancellation fixture',
        'BiblioFlow test',
        '0000000000003',
        '40000000-0000-0000-0000-000000000001'
    ),
    (
        '20000000-0000-0000-0000-000000000004',
        'Unqueued cancellation fixture',
        'BiblioFlow test',
        '0000000000004',
        '40000000-0000-0000-0000-000000000001'
    );

INSERT INTO public.copies (id, book_id, inventory_code, status)
VALUES
    (
        '30000000-0000-0000-0000-000000000003',
        '20000000-0000-0000-0000-000000000003',
        'BF-CANCEL-FIFO',
        'reserved'
    ),
    (
        '30000000-0000-0000-0000-000000000004',
        '20000000-0000-0000-0000-000000000004',
        'BF-CANCEL-AVAILABLE',
        'reserved'
    );

INSERT INTO public.reservations (
    id, user_id, book_id, copy_id, requested_at, pickup_deadline, status
)
VALUES
    (
        '50000000-0000-0000-0000-000000000001',
        '10000000-0000-0000-0000-000000000003',
        '20000000-0000-0000-0000-000000000002',
        NULL, NOW(), NULL, 'pending'
    ),
    (
        '50000000-0000-0000-0000-000000000002',
        '10000000-0000-0000-0000-000000000004',
        '20000000-0000-0000-0000-000000000002',
        NULL, NOW(), NULL, 'pending'
    ),
    (
        '50000000-0000-0000-0000-000000000003',
        '10000000-0000-0000-0000-000000000003',
        '20000000-0000-0000-0000-000000000003',
        '30000000-0000-0000-0000-000000000003',
        NOW() - INTERVAL '30 minutes',
        NOW() + INTERVAL '2 days',
        'ready_for_pickup'
    ),
    (
        '50000000-0000-0000-0000-000000000004',
        '10000000-0000-0000-0000-000000000004',
        '20000000-0000-0000-0000-000000000003',
        NULL,
        NOW() - INTERVAL '20 minutes',
        NULL,
        'pending'
    ),
    (
        '50000000-0000-0000-0000-000000000005',
        '10000000-0000-0000-0000-000000000002',
        '20000000-0000-0000-0000-000000000003',
        NULL,
        NOW() - INTERVAL '10 minutes',
        NULL,
        'pending'
    ),
    (
        '50000000-0000-0000-0000-000000000006',
        '10000000-0000-0000-0000-000000000003',
        '20000000-0000-0000-0000-000000000004',
        '30000000-0000-0000-0000-000000000004',
        NOW(),
        NOW() + INTERVAL '2 days',
        'ready_for_pickup'
    );

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000003', true);
SET LOCAL ROLE authenticated;
SELECT is(
    (public.cancel_reservation('50000000-0000-0000-0000-000000000001')).status,
    'cancelled'::public.reservation_status,
    'a member can cancel their own pending reservation'
);
RESET ROLE;

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000002', true);
SET LOCAL ROLE authenticated;
SELECT throws_ok(
    $$SELECT public.cancel_reservation('50000000-0000-0000-0000-000000000002')$$,
    '42501',
    'You cannot cancel this reservation',
    'a member cannot cancel another member reservation'
);
RESET ROLE;

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000003', true);
SET LOCAL ROLE authenticated;
SELECT is(
    (public.cancel_reservation('50000000-0000-0000-0000-000000000003')).status,
    'cancelled'::public.reservation_status,
    'a member can cancel their own ready-for-pickup reservation'
);
RESET ROLE;
SELECT ok(
    EXISTS (
        SELECT 1
        FROM public.reservations
        WHERE id = '50000000-0000-0000-0000-000000000004'
          AND status = 'ready_for_pickup'
          AND copy_id = '30000000-0000-0000-0000-000000000003'
          AND pickup_deadline > NOW()
          AND pickup_deadline <= NOW() + INTERVAL '3 days'
    ),
    'cancelling a ready reservation gives the released copy and a new deadline to the oldest pending request'
);
SELECT ok(
    EXISTS (
        SELECT 1
        FROM public.reservations
        WHERE id = '50000000-0000-0000-0000-000000000005'
          AND status = 'pending'
          AND copy_id IS NULL
          AND pickup_deadline IS NULL
    ),
    'later FIFO reservations remain pending after the released copy is reassigned'
);

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000003', true);
SET LOCAL ROLE authenticated;
SELECT is(
    (public.cancel_reservation('50000000-0000-0000-0000-000000000006')).status,
    'cancelled'::public.reservation_status,
    'a member can cancel a ready reservation when no other request is queued'
);
RESET ROLE;
SELECT is(
    (SELECT status
     FROM public.copies
     WHERE id = '30000000-0000-0000-0000-000000000004'),
    'available'::public.copy_status,
    'a released copy remains available when no reservation is waiting'
);

-- Copies that become available are dispatched to waiting reservations at once, and staff
-- copy edits go through update_copy() so that books are always locked before copies.
SELECT ok(
    NOT has_table_privilege('authenticated', 'public.copies', 'UPDATE'),
    'authenticated users cannot update copies directly; update_copy() is the only path'
);

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000001', true);
SET LOCAL ROLE authenticated;
INSERT INTO public.copies (id, book_id, inventory_code)
VALUES (
    '30000000-0000-0000-0000-000000000005',
    '20000000-0000-0000-0000-000000000002',
    'BF-DISPATCH-NEW'
);
SELECT throws_ok(
    $$INSERT INTO public.copies (book_id, inventory_code, status)
      VALUES ('20000000-0000-0000-0000-000000000002', 'BF-GUARD-ON-LOAN', 'on_loan')$$,
    'P0001',
    'Loan and reservation copy statuses are managed by circulation',
    'staff cannot create a copy that is already on loan'
);
RESET ROLE;
SELECT ok(
    EXISTS (
        SELECT 1
        FROM public.reservations
        WHERE id = '50000000-0000-0000-0000-000000000002'
          AND status = 'ready_for_pickup'
          AND copy_id = '30000000-0000-0000-0000-000000000005'
    )
    AND (SELECT status = 'reserved'
         FROM public.copies
         WHERE id = '30000000-0000-0000-0000-000000000005'),
    'a new copy is assigned immediately to the oldest pending reservation of its book'
);

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000001', true);
SET LOCAL ROLE authenticated;
SELECT throws_ok(
    $$SELECT public.update_copy(
        '30000000-0000-0000-0000-000000000004', 'available',
        '20000000-0000-0000-0000-000000000004', 'BF-CANCEL-AVAILABLE', 'general', 'on_loan')$$,
    'P0001',
    'Loan and reservation copy statuses are managed by circulation',
    'update_copy rejects manual changes to on-loan status'
);
SELECT throws_ok(
    $$SELECT public.update_copy(
        '30000000-0000-0000-0000-000000000004', 'under_repair',
        '20000000-0000-0000-0000-000000000004', 'BF-CANCEL-AVAILABLE', 'general', 'withdrawn')$$,
    'P0001',
    'Copy changed while it was being edited',
    'update_copy rejects edits based on a stale status'
);
SELECT is(
    (public.update_copy(
        '30000000-0000-0000-0000-000000000004', 'available',
        '20000000-0000-0000-0000-000000000004', 'BF-CANCEL-AVAILABLE', 'Repair desk', 'under_repair')).status,
    'under_repair'::public.copy_status,
    'staff can send an available copy to repair through update_copy'
);
RESET ROLE;

INSERT INTO public.reservations (id, user_id, book_id, requested_at, status)
VALUES (
    '50000000-0000-0000-0000-000000000007',
    '10000000-0000-0000-0000-000000000002',
    '20000000-0000-0000-0000-000000000004',
    NOW(),
    'pending'
);

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000001', true);
SET LOCAL ROLE authenticated;
SELECT public.update_copy(
    '30000000-0000-0000-0000-000000000004', 'under_repair',
    '20000000-0000-0000-0000-000000000004', 'BF-CANCEL-AVAILABLE', 'general', 'available');
RESET ROLE;
SELECT ok(
    EXISTS (
        SELECT 1
        FROM public.reservations
        WHERE id = '50000000-0000-0000-0000-000000000007'
          AND status = 'ready_for_pickup'
          AND copy_id = '30000000-0000-0000-0000-000000000004'
    ),
    'a repaired copy made available is assigned immediately to the waiting reservation'
);

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000003', true);
SET LOCAL ROLE authenticated;
SELECT throws_ok(
    $$SELECT public.update_copy(
        '30000000-0000-0000-0000-000000000005', 'reserved',
        '20000000-0000-0000-0000-000000000002', 'BF-DISPATCH-NEW', 'general', 'reserved')$$,
    '42501',
    'Only authenticated librarians or admins can update copies',
    'members cannot update copies'
);
RESET ROLE;

-- A ready_for_pickup reservation already has its own copy: extra copies of the same book,
-- including ones added afterwards, can still be loaned (the failure seen in the demo).
INSERT INTO public.copies (id, book_id, inventory_code)
VALUES (
    '30000000-0000-0000-0000-000000000006',
    '20000000-0000-0000-0000-000000000004',
    'BF-EXTRA-COPY'
);

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000001', true);
SET LOCAL ROLE authenticated;
SELECT is(
    (public.create_loan(
        '30000000-0000-0000-0000-000000000006',
        '10000000-0000-0000-0000-000000000004'
    )).status,
    'active'::public.loan_status,
    'a new copy can be loaned while another copy of its book waits for pickup'
);
RESET ROLE;

-- Librarians can switch profiles between member and librarian, but never touch admins,
-- assign the admin role or change their own role.
SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000001', true);
SET LOCAL ROLE authenticated;
SELECT lives_ok(
    'SELECT public.set_profile_role(''10000000-0000-0000-0000-000000000003'', ''librarian''::public.profile_role)',
    'a librarian can make a member a librarian'
);
SELECT lives_ok(
    'SELECT public.set_profile_role(''10000000-0000-0000-0000-000000000003'', ''member''::public.profile_role)',
    'a librarian can make a librarian a member'
);
SELECT throws_ok(
    'SELECT public.set_profile_role(''10000000-0000-0000-0000-000000000005'', ''librarian''::public.profile_role)',
    '42501',
    'Librarians can only switch members and librarians',
    'a librarian cannot change the role of an admin'
);
SELECT throws_ok(
    'SELECT public.set_profile_role(''10000000-0000-0000-0000-000000000001'', ''member''::public.profile_role)',
    'P0001',
    'You cannot change your own role',
    'a librarian cannot change their own role'
);
RESET ROLE;

SELECT set_config('request.jwt.claim.sub', '10000000-0000-0000-0000-000000000002', true);
SET LOCAL ROLE authenticated;
SELECT throws_ok(
    'SELECT public.set_profile_role(''10000000-0000-0000-0000-000000000003'', ''librarian''::public.profile_role)',
    '42501',
    'Only active library staff can change profile roles',
    'a member cannot change roles'
);
RESET ROLE;

SELECT * FROM finish();
ROLLBACK;
