BEGIN;

ALTER TABLE public.loans
    ADD COLUMN IF NOT EXISTS borrower_name TEXT,
    ADD COLUMN IF NOT EXISTS book_title TEXT;

UPDATE public.loans AS l
SET borrower_name = p.full_name
FROM public.profiles AS p
WHERE p.id = l.user_id
  AND l.borrower_name IS DISTINCT FROM p.full_name;

UPDATE public.loans AS l
SET book_title = b.title
FROM public.copies AS c
JOIN public.books AS b ON b.id = c.book_id
WHERE c.id = l.copy_id
  AND l.book_title IS DISTINCT FROM b.title;

ALTER TABLE public.loans
    ALTER COLUMN borrower_name SET NOT NULL,
    ALTER COLUMN book_title SET NOT NULL;

CREATE OR REPLACE FUNCTION public.set_loan_display_names()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
BEGIN
    SELECT p.full_name
    INTO STRICT NEW.borrower_name
    FROM public.profiles AS p
    WHERE p.id = NEW.user_id;

    SELECT b.title
    INTO STRICT NEW.book_title
    FROM public.copies AS c
    JOIN public.books AS b ON b.id = c.book_id
    WHERE c.id = NEW.copy_id;

    RETURN NEW;
END;
$$;

REVOKE ALL ON FUNCTION public.set_loan_display_names()
FROM PUBLIC, anon, authenticated;

DROP TRIGGER IF EXISTS loans_set_display_names
ON public.loans;

CREATE TRIGGER loans_set_display_names
BEFORE INSERT OR UPDATE OF user_id, copy_id
ON public.loans
FOR EACH ROW
EXECUTE FUNCTION public.set_loan_display_names();

CREATE OR REPLACE FUNCTION public.sync_loan_borrower_names()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
BEGIN
    UPDATE public.loans
    SET borrower_name = NEW.full_name
    WHERE user_id = NEW.id;

    RETURN NEW;
END;
$$;

REVOKE ALL ON FUNCTION public.sync_loan_borrower_names()
FROM PUBLIC, anon, authenticated;

DROP TRIGGER IF EXISTS profiles_sync_loan_borrower_names
ON public.profiles;

CREATE TRIGGER profiles_sync_loan_borrower_names
AFTER UPDATE OF full_name
ON public.profiles
FOR EACH ROW
EXECUTE FUNCTION public.sync_loan_borrower_names();

CREATE OR REPLACE FUNCTION public.sync_loan_book_titles()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
BEGIN
    UPDATE public.loans AS l
    SET book_title = NEW.title
    FROM public.copies AS c
    WHERE c.id = l.copy_id
      AND c.book_id = NEW.id;

    RETURN NEW;
END;
$$;

REVOKE ALL ON FUNCTION public.sync_loan_book_titles()
FROM PUBLIC, anon, authenticated;

DROP TRIGGER IF EXISTS books_sync_loan_book_titles
ON public.books;

CREATE TRIGGER books_sync_loan_book_titles
AFTER UPDATE OF title
ON public.books
FOR EACH ROW
EXECUTE FUNCTION public.sync_loan_book_titles();

CREATE OR REPLACE FUNCTION public.sync_loan_book_titles_on_copy_change()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
BEGIN
    UPDATE public.loans AS l
    SET book_title = b.title
    FROM public.books AS b
    WHERE l.copy_id = NEW.id
      AND b.id = NEW.book_id;

    RETURN NEW;
END;
$$;

REVOKE ALL ON FUNCTION public.sync_loan_book_titles_on_copy_change()
FROM PUBLIC, anon, authenticated;

DROP TRIGGER IF EXISTS copies_sync_loan_book_titles
ON public.copies;

CREATE TRIGGER copies_sync_loan_book_titles
AFTER UPDATE OF book_id
ON public.copies
FOR EACH ROW
EXECUTE FUNCTION public.sync_loan_book_titles_on_copy_change();

COMMIT;
