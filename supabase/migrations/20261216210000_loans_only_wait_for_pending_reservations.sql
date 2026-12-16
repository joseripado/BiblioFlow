-- ============================================================
-- BiblioFlow
-- Migration: New loans only yield to reservations that are still waiting for a copy
-- ============================================================
--
-- create_loan used to refuse a loan for every copy of a book while that book had any
-- 'pending' OR 'ready_for_pickup' reservation. A ready_for_pickup reservation already has
-- its own copy set aside (status 'reserved'), so that rule also blocked every other copy of
-- the book, including copies added afterwards: "I just added a copy and cannot lend it".
--
-- Now only 'pending' reservations (people still waiting for a copy) take priority. Since
-- 20261216200000, a copy that becomes available is handed to a pending reservation at once,
-- so an available copy next to a pending reservation only exists for an instant.
--
-- The borrower's sanction status is refreshed first, like create_reservation and
-- renew_loan do, so a sanction that ended today no longer blocks the loan.
-- Lock order is unchanged: book -> profile -> copy.

CREATE OR REPLACE FUNCTION public.create_loan(
    p_copy_id UUID,
    p_user_id UUID DEFAULT NULL
)
RETURNS public.loans
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
DECLARE
    v_user_id UUID := COALESCE(p_user_id, auth.uid());
    v_user_status public.profile_status;
    v_copy_status public.copy_status;
    v_book_id UUID;
    v_loan public.loans;
BEGIN
    IF auth.uid() IS NULL OR NOT public.is_librarian_or_admin() THEN
        RAISE EXCEPTION 'Only authenticated librarians or admins can create loans'
            USING ERRCODE = '42501';
    END IF;

    SELECT c.book_id
    INTO v_book_id
    FROM public.copies AS c
    WHERE c.id = p_copy_id;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Copy not found';
    END IF;

    PERFORM 1
    FROM public.books AS b
    WHERE b.id = v_book_id
    FOR UPDATE;

    PERFORM public.refresh_profile_sanction_status(v_user_id);

    SELECT p.status
    INTO v_user_status
    FROM public.profiles AS p
    WHERE p.id = v_user_id
    FOR UPDATE;

    IF NOT FOUND OR v_user_status <> 'active' THEN
        RAISE EXCEPTION 'Borrower must have an active profile';
    END IF;

    SELECT c.status, c.book_id
    INTO v_copy_status, v_book_id
    FROM public.copies AS c
    WHERE c.id = p_copy_id
    FOR UPDATE;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Copy not found';
    END IF;

    IF v_copy_status <> 'available' THEN
        RAISE EXCEPTION 'Copy is not available for loan';
    END IF;

    IF EXISTS (
        SELECT 1
        FROM public.reservations AS r
        WHERE r.book_id = v_book_id
          AND r.status = 'pending'
    ) THEN
        RAISE EXCEPTION 'Outstanding reservations have priority over a new loan';
    END IF;

    INSERT INTO public.loans (user_id, copy_id, due_date)
    VALUES (v_user_id, p_copy_id, NOW() + INTERVAL '14 days')
    RETURNING * INTO v_loan;

    UPDATE public.copies
    SET status = 'on_loan'
    WHERE id = p_copy_id;

    RETURN v_loan;
END;
$$;

REVOKE ALL ON FUNCTION public.create_loan(UUID, UUID) FROM PUBLIC, anon, authenticated;
GRANT EXECUTE ON FUNCTION public.create_loan(UUID, UUID) TO authenticated;
