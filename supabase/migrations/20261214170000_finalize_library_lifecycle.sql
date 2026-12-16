BEGIN;

CREATE OR REPLACE FUNCTION public.refresh_profile_sanction_status(p_user_id UUID)
RETURNS void
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
BEGIN
    UPDATE public.profiles AS p
    SET status = CASE
        WHEN p.status = 'deregistered'::public.profile_status THEN p.status
        WHEN EXISTS (
            SELECT 1
            FROM public.sanctions AS s
            WHERE s.user_id = p.id
              AND s.status = 'active'
              AND s.end_date > NOW()
        ) THEN 'sanctioned'::public.profile_status
        ELSE 'active'::public.profile_status
    END
    WHERE p.id = p_user_id;
END;
$$;

REVOKE ALL ON FUNCTION public.refresh_profile_sanction_status(UUID)
FROM PUBLIC, anon, authenticated;

CREATE OR REPLACE FUNCTION public.sync_profile_sanction_status()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
DECLARE
    v_user_id UUID;
BEGIN
    v_user_id := CASE
        WHEN TG_OP = 'DELETE' THEN OLD.user_id
        ELSE NEW.user_id
    END;

    PERFORM public.refresh_profile_sanction_status(v_user_id);

    IF TG_OP = 'DELETE' THEN
        RETURN OLD;
    END IF;
    RETURN NEW;
END;
$$;

REVOKE ALL ON FUNCTION public.sync_profile_sanction_status()
FROM PUBLIC, anon, authenticated;

DROP TRIGGER IF EXISTS sanctions_sync_profile_status ON public.sanctions;
CREATE TRIGGER sanctions_sync_profile_status
AFTER INSERT OR UPDATE OF user_id, status, end_date OR DELETE
ON public.sanctions
FOR EACH ROW
EXECUTE FUNCTION public.sync_profile_sanction_status();

CREATE OR REPLACE FUNCTION public.create_reservation(p_book_id UUID)
RETURNS public.reservations
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
DECLARE
    v_profile public.profiles;
    v_reservation public.reservations;
    v_reservation_id UUID;
    v_dispatched UUID;
BEGIN
    IF auth.uid() IS NULL THEN
        RAISE EXCEPTION 'Authentication required' USING ERRCODE = '42501';
    END IF;

    PERFORM 1
    FROM public.books AS b
    WHERE b.id = p_book_id
    FOR UPDATE;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Book not found';
    END IF;

    PERFORM public.refresh_profile_sanction_status(auth.uid());

    SELECT p.*
    INTO v_profile
    FROM public.profiles AS p
    WHERE p.id = auth.uid()
    FOR UPDATE;

    IF NOT FOUND OR v_profile.role <> 'member' OR v_profile.status <> 'active' THEN
        RAISE EXCEPTION 'Only active members can create reservations'
            USING ERRCODE = '42501';
    END IF;

    IF EXISTS (
        SELECT 1
        FROM public.sanctions AS s
        WHERE s.user_id = auth.uid()
          AND s.status = 'active'
          AND s.end_date > NOW()
    ) THEN
        RAISE EXCEPTION 'Account has an active sanction and cannot create reservations'
            USING ERRCODE = '42501';
    END IF;

    IF EXISTS (
        SELECT 1
        FROM public.reservations AS r
        WHERE r.user_id = auth.uid()
          AND r.book_id = p_book_id
          AND r.status IN ('pending', 'ready_for_pickup')
    ) THEN
        RAISE EXCEPTION 'There is already an active reservation for this book';
    END IF;

    INSERT INTO public.reservations (user_id, book_id)
    VALUES (auth.uid(), p_book_id)
    RETURNING id INTO v_reservation_id;

    LOOP
        v_dispatched := public.dispatch_next_reservation(p_book_id);
        EXIT WHEN v_dispatched IS NULL;
    END LOOP;

    SELECT r.*
    INTO v_reservation
    FROM public.reservations AS r
    WHERE r.id = v_reservation_id;

    RETURN v_reservation;
END;
$$;

REVOKE ALL ON FUNCTION public.create_reservation(UUID)
FROM PUBLIC, anon;
GRANT EXECUTE ON FUNCTION public.create_reservation(UUID) TO authenticated;

CREATE OR REPLACE FUNCTION public.renew_loan(p_loan_id UUID)
RETURNS public.loans
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
DECLARE
    v_loan public.loans;
    v_profile_status public.profile_status;
    v_is_staff BOOLEAN;
    v_book_id UUID;
    v_user_id UUID;
    v_max_renewals CONSTANT INTEGER := 2;
BEGIN
    IF auth.uid() IS NULL THEN
        RAISE EXCEPTION 'Authentication required' USING ERRCODE = '42501';
    END IF;

    v_is_staff := public.is_librarian_or_admin();

    SELECT l.user_id, c.book_id
    INTO v_user_id, v_book_id
    FROM public.loans AS l
    JOIN public.copies AS c ON c.id = l.copy_id
    WHERE l.id = p_loan_id;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Loan not found';
    END IF;

    PERFORM 1
    FROM public.books AS b
    WHERE b.id = v_book_id
    FOR UPDATE;

    PERFORM public.refresh_profile_sanction_status(v_user_id);

    SELECT p.status
    INTO v_profile_status
    FROM public.profiles AS p
    WHERE p.id = v_user_id
    FOR UPDATE;

    SELECT l.*
    INTO v_loan
    FROM public.loans AS l
    WHERE l.id = p_loan_id
    FOR UPDATE;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Loan not found';
    END IF;

    IF v_loan.user_id <> auth.uid() AND NOT v_is_staff THEN
        RAISE EXCEPTION 'You cannot renew this loan' USING ERRCODE = '42501';
    END IF;

    IF NOT v_is_staff AND EXISTS (
        SELECT 1
        FROM public.sanctions AS s
        WHERE s.user_id = v_user_id
          AND s.status = 'active'
          AND s.end_date > NOW()
    ) THEN
        RAISE EXCEPTION 'Active sanction prevents renewal'
            USING ERRCODE = '42501';
    END IF;

    IF NOT v_is_staff AND v_profile_status IS DISTINCT FROM 'active' THEN
        RAISE EXCEPTION 'Only members with an active profile can renew loans'
            USING ERRCODE = '42501';
    END IF;

    IF v_loan.status <> 'active' OR v_loan.due_date <= NOW() THEN
        RAISE EXCEPTION 'Only current, non-overdue loans can be renewed';
    END IF;

    IF v_loan.renewals_count >= v_max_renewals THEN
        RAISE EXCEPTION 'Loan renewal limit reached';
    END IF;

    IF EXISTS (
        SELECT 1
        FROM public.reservations AS r
        WHERE r.book_id = v_book_id
          AND r.status IN ('pending', 'ready_for_pickup')
    ) THEN
        RAISE EXCEPTION 'Loans cannot be renewed while the book has active reservations';
    END IF;

    UPDATE public.loans
    SET due_date = due_date + INTERVAL '14 days',
        renewals_count = renewals_count + 1
    WHERE id = p_loan_id
    RETURNING * INTO v_loan;

    RETURN v_loan;
END;
$$;

REVOKE ALL ON FUNCTION public.renew_loan(UUID)
FROM PUBLIC, anon;
GRANT EXECUTE ON FUNCTION public.renew_loan(UUID) TO authenticated;

CREATE OR REPLACE FUNCTION public.daily_library_maintenance()
RETURNS TABLE (
    updated_loans INTEGER,
    expired_reservations INTEGER,
    released_copies INTEGER,
    expired_sanctions INTEGER,
    reactivated_profiles INTEGER
)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
DECLARE
    v_updated_loans INTEGER := 0;
    v_expired_reservations INTEGER := 0;
    v_released_copies INTEGER := 0;
    v_expired_sanctions INTEGER := 0;
    v_reactivated_profiles INTEGER := 0;
    v_book_id UUID;
    v_dispatched UUID;
BEGIN
    FOR v_book_id IN
        SELECT affected_books.book_id
        FROM (
            SELECT c.book_id
            FROM public.loans AS l
            JOIN public.copies AS c ON c.id = l.copy_id
            WHERE l.status = 'active'
              AND l.return_date IS NULL
              AND l.due_date < NOW()

            UNION

            SELECT c.book_id
            FROM public.reservations AS r
            JOIN public.copies AS c ON c.id = r.copy_id
            WHERE r.status = 'ready_for_pickup'
              AND r.pickup_deadline <= NOW()

            UNION

            SELECT c.book_id
            FROM public.copies AS c
            JOIN public.reservations AS r
              ON r.book_id = c.book_id
             AND r.status = 'pending'
            WHERE c.status = 'available'
        ) AS affected_books
        ORDER BY affected_books.book_id
    LOOP
        PERFORM 1
        FROM public.books AS b
        WHERE b.id = v_book_id
        FOR UPDATE;
    END LOOP;

    UPDATE public.loans
    SET status = 'overdue'
    WHERE status = 'active'
      AND return_date IS NULL
      AND due_date < NOW();
    GET DIAGNOSTICS v_updated_loans = ROW_COUNT;

    WITH expired AS (
        UPDATE public.reservations
        SET status = 'expired'
        WHERE status = 'ready_for_pickup'
          AND pickup_deadline <= NOW()
        RETURNING copy_id
    ),
    released AS (
        UPDATE public.copies AS c
        SET status = 'available'
        FROM expired AS e
        WHERE c.id = e.copy_id
          AND c.status = 'reserved'
        RETURNING c.id
    )
    SELECT
        (SELECT COUNT(*) FROM expired)::INTEGER,
        (SELECT COUNT(*) FROM released)::INTEGER
    INTO v_expired_reservations, v_released_copies;

    UPDATE public.sanctions
    SET status = 'expired'
    WHERE status = 'active'
      AND end_date <= NOW();
    GET DIAGNOSTICS v_expired_sanctions = ROW_COUNT;

    FOR v_book_id IN
        SELECT DISTINCT c.book_id
        FROM public.copies AS c
        JOIN public.reservations AS r
          ON r.book_id = c.book_id
         AND r.status = 'pending'
        WHERE c.status = 'available'
        ORDER BY c.book_id
    LOOP
        LOOP
            v_dispatched := public.dispatch_next_reservation(v_book_id);
            EXIT WHEN v_dispatched IS NULL;
        END LOOP;
    END LOOP;

    WITH reactivated AS (
        UPDATE public.profiles AS p
        SET status = 'active'
        WHERE p.status = 'sanctioned'
          AND p.status <> 'deregistered'
          AND NOT EXISTS (
              SELECT 1
              FROM public.sanctions AS s
              WHERE s.user_id = p.id
                AND s.status = 'active'
                AND s.end_date > NOW()
          )
        RETURNING p.id
    )
    SELECT COUNT(*)::INTEGER
    INTO v_reactivated_profiles
    FROM reactivated;

    RETURN QUERY
    SELECT v_updated_loans, v_expired_reservations, v_released_copies,
           v_expired_sanctions, v_reactivated_profiles;
END;
$$;

REVOKE ALL ON FUNCTION public.daily_library_maintenance()
FROM PUBLIC, anon, authenticated;

COMMIT;
