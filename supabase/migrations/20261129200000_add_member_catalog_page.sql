ALTER TABLE public.books
    ADD COLUMN cover_image_url TEXT
    CHECK (
        cover_image_url IS NULL
        OR (
            length(cover_image_url) <= 2048
            AND cover_image_url ~ '^https://[^[:space:]]+$'
        )
    );

CREATE OR REPLACE FUNCTION public.get_member_catalog_page(
    p_search TEXT DEFAULT NULL,
    p_limit INTEGER DEFAULT 30,
    p_offset INTEGER DEFAULT 0
)
RETURNS TABLE (
    id UUID,
    title TEXT,
    authors TEXT,
    isbn TEXT,
    publisher TEXT,
    publication_year INTEGER,
    category_id UUID,
    language TEXT,
    description TEXT,
    cover_image_url TEXT,
    created_at TIMESTAMPTZ,
    updated_at TIMESTAMPTZ,
    available_copies BIGINT
)
LANGUAGE plpgsql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF p_limit IS NULL
       OR p_offset IS NULL
       OR p_limit < 1
       OR p_limit > 50
       OR p_offset < 0
       OR p_offset > 100000 THEN
        RAISE EXCEPTION 'Invalid catalog page request';
    END IF;

    RETURN QUERY
    WITH catalog_page AS (
        SELECT
            b.id,
            b.title,
            b.authors,
            b.isbn,
            b.publisher,
            b.publication_year,
            b.category_id,
            b.language,
            b.description,
            b.cover_image_url,
            b.created_at,
            b.updated_at
        FROM public.books AS b
        WHERE NULLIF(BTRIM(p_search), '') IS NULL
           OR b.title ILIKE '%' || BTRIM(p_search) || '%'
           OR b.authors ILIKE '%' || BTRIM(p_search) || '%'
           OR b.isbn ILIKE '%' || BTRIM(p_search) || '%'
        ORDER BY b.title, b.id
        LIMIT p_limit
        OFFSET p_offset
    ),
    page_availability AS (
        SELECT
            c.book_id,
            COUNT(*) FILTER (WHERE c.status = 'available') AS available_copies
        FROM public.copies AS c
        JOIN catalog_page AS p ON p.id = c.book_id
        GROUP BY c.book_id
    )
    SELECT
        p.id,
        p.title,
        p.authors,
        p.isbn,
        p.publisher,
        p.publication_year,
        p.category_id,
        p.language,
        p.description,
        p.cover_image_url,
        p.created_at,
        p.updated_at,
        COALESCE(a.available_copies, 0)::BIGINT AS available_copies
    FROM catalog_page AS p
    LEFT JOIN page_availability AS a ON a.book_id = p.id
    ORDER BY p.title, p.id;
END;
$$;

REVOKE ALL ON FUNCTION public.get_member_catalog_page(TEXT, INTEGER, INTEGER)
    FROM PUBLIC, anon, authenticated;
GRANT EXECUTE ON FUNCTION public.get_member_catalog_page(TEXT, INTEGER, INTEGER)
    TO anon, authenticated;

COMMENT ON FUNCTION public.get_member_catalog_page(TEXT, INTEGER, INTEGER)
    IS 'Returns a paginated public catalog with available-copy counts without exposing copy inventory details.';
