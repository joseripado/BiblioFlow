CREATE OR REPLACE FUNCTION public.get_books_availability(p_book_ids UUID[])
RETURNS TABLE (
    book_id UUID,
    available_copies BIGINT
)
LANGUAGE plpgsql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
BEGIN
    IF p_book_ids IS NULL THEN
        RAISE EXCEPTION 'Invalid book availability request';
    END IF;

    IF array_ndims(p_book_ids) IS DISTINCT FROM 1 THEN
        RAISE EXCEPTION 'Invalid book availability request';
    END IF;

    IF cardinality(p_book_ids) NOT BETWEEN 1 AND 50 THEN
        RAISE EXCEPTION 'Invalid book availability request';
    END IF;

    IF array_position(p_book_ids, NULL::UUID) IS NOT NULL THEN
        RAISE EXCEPTION 'Invalid book availability request';
    END IF;

    RETURN QUERY
    SELECT requested.book_id, COUNT(c.id) FILTER (WHERE c.status = 'available')
    FROM (
        SELECT DISTINCT input.book_id
        FROM unnest(p_book_ids) AS input(book_id)
    ) AS requested
    JOIN public.books AS b ON b.id = requested.book_id
    LEFT JOIN public.copies AS c ON c.book_id = b.id
    GROUP BY requested.book_id
    ORDER BY requested.book_id;
END;
$$;

REVOKE ALL ON FUNCTION public.get_books_availability(UUID[])
    FROM PUBLIC, anon, authenticated;
GRANT EXECUTE ON FUNCTION public.get_books_availability(UUID[])
    TO anon, authenticated;

COMMENT ON FUNCTION public.get_books_availability(UUID[])
    IS 'Returns aggregate available-copy counts for up to 50 public book IDs without exposing copy records.';

CREATE OR REPLACE FUNCTION public.get_member_loans()
RETURNS TABLE (
    id UUID,
    loan_date TIMESTAMPTZ,
    due_date TIMESTAMPTZ,
    return_date TIMESTAMPTZ,
    renewals_count INTEGER,
    status public.loan_status,
    book_title TEXT,
    book_authors TEXT
)
LANGUAGE plpgsql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
BEGIN
    IF auth.uid() IS NULL THEN
        RAISE EXCEPTION 'Authentication required'
            USING ERRCODE = '42501';
    END IF;

    RETURN QUERY
    SELECT
        l.id,
        l.loan_date,
        l.due_date,
        l.return_date,
        l.renewals_count,
        l.status,
        b.title,
        b.authors
    FROM public.loans AS l
    JOIN public.copies AS c ON c.id = l.copy_id
    JOIN public.books AS b ON b.id = c.book_id
    WHERE l.user_id = auth.uid()
    ORDER BY l.due_date, l.id;
END;
$$;

REVOKE ALL ON FUNCTION public.get_member_loans()
    FROM PUBLIC, anon, authenticated;
GRANT EXECUTE ON FUNCTION public.get_member_loans()
    TO authenticated;

COMMENT ON FUNCTION public.get_member_loans()
    IS 'Returns a member’s own loan dates and public book details without exposing user or copy identifiers.';
