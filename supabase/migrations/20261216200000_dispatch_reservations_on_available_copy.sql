-- ============================================================
-- BiblioFlow
-- Migration: Immediate reservation dispatch and consistent circulation locking
-- ============================================================
--
-- Lock order used by every circulation write (create_loan, return_loan, renew_loan,
-- create_reservation, cancel_reservation, pickup_reservation, dispatch_next_reservation):
--
--     books -> profiles -> loans / reservations -> copies
--
-- Anything that locks a copy first and a book afterwards can deadlock against those RPCs.
-- This migration removes the remaining paths that did so:
--   * staff copy edits now go through update_copy() (books first) instead of a direct PATCH;
--   (daily_library_maintenance() already locks every affected book first since
--   20261214170000_finalize_library_lifecycle.sql.)
--
-- It also hands a copy that becomes available to the next pending reservation for its book
-- straight away. Before, a new copy of a book with a pending reservation stayed "available"
-- but could not be loaned (create_loan gives reservations priority) and the reservation
-- stayed pending until the midnight maintenance job.

-- ------------------------------------------------------------
-- 1. Dispatch reservations as soon as a copy becomes available
-- ------------------------------------------------------------
-- Callers that already loop over dispatch_next_reservation (return_loan, cancel_reservation,
-- create_reservation, daily_library_maintenance) keep working: their loop simply finds
-- nothing left to dispatch.

CREATE OR REPLACE FUNCTION public.dispatch_reservations_on_available_copy()
RETURNS TRIGGER
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
DECLARE
    v_dispatched UUID;
BEGIN
    IF NEW.status = 'available'
       AND (TG_OP = 'INSERT'
            OR OLD.status IS DISTINCT FROM NEW.status
            OR OLD.book_id IS DISTINCT FROM NEW.book_id) THEN
        LOOP
            v_dispatched := public.dispatch_next_reservation(NEW.book_id);
            EXIT WHEN v_dispatched IS NULL;
        END LOOP;
    END IF;

    RETURN NULL;
END;
$$;

REVOKE ALL ON FUNCTION public.dispatch_reservations_on_available_copy()
    FROM PUBLIC, anon, authenticated;

DROP TRIGGER IF EXISTS copies_dispatch_reservations ON public.copies;

CREATE TRIGGER copies_dispatch_reservations
AFTER INSERT OR UPDATE OF status, book_id ON public.copies
FOR EACH ROW
WHEN (NEW.status = 'available')
EXECUTE FUNCTION public.dispatch_reservations_on_available_copy();

-- ------------------------------------------------------------
-- 2. Staff copy edits go through an RPC that locks books first
-- ------------------------------------------------------------

CREATE OR REPLACE FUNCTION public.update_copy(
    p_copy_id UUID,
    p_expected_status public.copy_status,
    p_book_id UUID,
    p_inventory_code TEXT,
    p_location TEXT,
    p_status public.copy_status
)
RETURNS public.copies
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
DECLARE
    v_old_book_id UUID;
    v_copy public.copies;
BEGIN
    IF auth.uid() IS NULL OR NOT public.is_librarian_or_admin() THEN
        RAISE EXCEPTION 'Only authenticated librarians or admins can update copies'
            USING ERRCODE = '42501';
    END IF;

    IF p_inventory_code IS NULL OR btrim(p_inventory_code) = '' THEN
        RAISE EXCEPTION 'Inventory code is required';
    END IF;

    IF p_location IS NULL OR btrim(p_location) = '' THEN
        RAISE EXCEPTION 'Copy location is required';
    END IF;

    SELECT c.book_id
    INTO v_old_book_id
    FROM public.copies AS c
    WHERE c.id = p_copy_id;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Copy not found';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM public.books AS b WHERE b.id = p_book_id) THEN
        RAISE EXCEPTION 'Book not found';
    END IF;

    -- Books first (in id order when two are involved), then the copy.
    PERFORM 1
    FROM public.books AS b
    WHERE b.id IN (v_old_book_id, p_book_id)
    ORDER BY b.id
    FOR UPDATE;

    SELECT c.*
    INTO v_copy
    FROM public.copies AS c
    WHERE c.id = p_copy_id
    FOR UPDATE;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Copy not found';
    END IF;

    IF v_copy.book_id <> v_old_book_id OR v_copy.status <> p_expected_status THEN
        RAISE EXCEPTION 'Copy changed while it was being edited';
    END IF;

    IF p_status <> v_copy.status
       AND (p_status IN ('on_loan', 'reserved') OR v_copy.status IN ('on_loan', 'reserved')) THEN
        RAISE EXCEPTION 'Loan and reservation copy statuses are managed by circulation';
    END IF;

    IF p_book_id <> v_copy.book_id THEN
        IF v_copy.status IN ('on_loan', 'reserved') THEN
            RAISE EXCEPTION 'Copies on loan or reserved cannot change book';
        END IF;

        IF EXISTS (SELECT 1 FROM public.reservations AS r WHERE r.copy_id = p_copy_id) THEN
            RAISE EXCEPTION 'Copies with reservation history cannot change book';
        END IF;
    END IF;

    -- book_id is only written when it changes: the display-name triggers fire on
    -- UPDATE OF book_id and would otherwise rewrite every loan and sanction of the copy.
    IF p_book_id <> v_copy.book_id THEN
        UPDATE public.copies
        SET book_id = p_book_id,
            inventory_code = btrim(p_inventory_code),
            location = btrim(p_location),
            status = p_status
        WHERE id = p_copy_id
        RETURNING * INTO v_copy;
    ELSE
        UPDATE public.copies
        SET inventory_code = btrim(p_inventory_code),
            location = btrim(p_location),
            status = p_status
        WHERE id = p_copy_id
        RETURNING * INTO v_copy;
    END IF;

    -- Re-read: if the copy became available, copies_dispatch_reservations may already have
    -- handed it to a waiting reservation (status 'reserved').
    SELECT c.*
    INTO v_copy
    FROM public.copies AS c
    WHERE c.id = p_copy_id;

    RETURN v_copy;
END;
$$;

REVOKE ALL ON FUNCTION public.update_copy(UUID, public.copy_status, UUID, TEXT, TEXT, public.copy_status)
    FROM PUBLIC, anon, authenticated;
GRANT EXECUTE ON FUNCTION public.update_copy(UUID, public.copy_status, UUID, TEXT, TEXT, public.copy_status)
    TO authenticated;

COMMENT ON FUNCTION public.update_copy(UUID, public.copy_status, UUID, TEXT, TEXT, public.copy_status)
    IS 'Staff copy edit with optimistic status check. Locks books before the copy, like every circulation RPC.';

-- Direct updates would lock the copy before its book; only the RPCs may update copies.
REVOKE UPDATE ON public.copies FROM authenticated;
DROP POLICY IF EXISTS copies_update_staff ON public.copies;

-- New copies cannot start out loaned or reserved: those states belong to circulation.
CREATE OR REPLACE FUNCTION public.guard_copy_insert_status()
RETURNS TRIGGER
LANGUAGE plpgsql
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF NEW.status IN ('on_loan', 'reserved')
       AND current_user IN ('authenticated', 'anon') THEN
        RAISE EXCEPTION 'Loan and reservation copy statuses are managed by circulation';
    END IF;

    RETURN NEW;
END;
$$;

REVOKE ALL ON FUNCTION public.guard_copy_insert_status()
    FROM PUBLIC, anon, authenticated;

DROP TRIGGER IF EXISTS copies_guard_insert_status ON public.copies;

CREATE TRIGGER copies_guard_insert_status
BEFORE INSERT ON public.copies
FOR EACH ROW
EXECUTE FUNCTION public.guard_copy_insert_status();

-- ------------------------------------------------------------
-- 3. Hand out copies already stuck as available behind pending reservations
-- ------------------------------------------------------------

DO $$
DECLARE
    v_book_id UUID;
    v_dispatched UUID;
BEGIN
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
END;
$$;
