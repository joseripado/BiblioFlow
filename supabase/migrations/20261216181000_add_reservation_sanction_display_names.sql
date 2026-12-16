BEGIN;

ALTER TABLE public.reservations
    ADD COLUMN IF NOT EXISTS borrower_name TEXT,
    ADD COLUMN IF NOT EXISTS book_title TEXT;

ALTER TABLE public.sanctions
    ADD COLUMN IF NOT EXISTS borrower_name TEXT,
    ADD COLUMN IF NOT EXISTS book_title TEXT;

UPDATE public.reservations AS r
SET borrower_name = p.full_name,
    book_title = b.title
FROM public.profiles AS p,
     public.books AS b
WHERE p.id = r.user_id
  AND b.id = r.book_id
  AND (
      r.borrower_name IS DISTINCT FROM p.full_name
      OR r.book_title IS DISTINCT FROM b.title
  );

UPDATE public.sanctions AS s
SET borrower_name = p.full_name,
    book_title = b.title
FROM public.profiles AS p
LEFT JOIN public.loans AS l ON l.user_id = p.id
LEFT JOIN public.copies AS c ON c.id = l.copy_id
LEFT JOIN public.books AS b ON b.id = c.book_id
WHERE p.id = s.user_id
  AND l.id = s.loan_id
  AND (
      s.borrower_name IS DISTINCT FROM p.full_name
      OR s.book_title IS DISTINCT FROM b.title
  );

ALTER TABLE public.reservations
    ALTER COLUMN borrower_name SET NOT NULL,
    ALTER COLUMN book_title SET NOT NULL;

ALTER TABLE public.sanctions
    ALTER COLUMN borrower_name SET NOT NULL;

CREATE OR REPLACE FUNCTION public.set_reservation_display_names()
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
    FROM public.books AS b
    WHERE b.id = NEW.book_id;

    RETURN NEW;
END;
$$;

REVOKE ALL ON FUNCTION public.set_reservation_display_names()
FROM PUBLIC, anon, authenticated;

DROP TRIGGER IF EXISTS reservations_set_display_names
ON public.reservations;

CREATE TRIGGER reservations_set_display_names
BEFORE INSERT OR UPDATE OF user_id, book_id
ON public.reservations
FOR EACH ROW
EXECUTE FUNCTION public.set_reservation_display_names();

CREATE OR REPLACE FUNCTION public.set_sanction_display_names()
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
    INTO NEW.book_title
    FROM public.loans AS l
    LEFT JOIN public.copies AS c ON c.id = l.copy_id
    LEFT JOIN public.books AS b ON b.id = c.book_id
    WHERE l.id = NEW.loan_id;

    RETURN NEW;
END;
$$;

REVOKE ALL ON FUNCTION public.set_sanction_display_names()
FROM PUBLIC, anon, authenticated;

DROP TRIGGER IF EXISTS sanctions_set_display_names
ON public.sanctions;

CREATE TRIGGER sanctions_set_display_names
BEFORE INSERT OR UPDATE OF user_id, loan_id
ON public.sanctions
FOR EACH ROW
EXECUTE FUNCTION public.set_sanction_display_names();

CREATE OR REPLACE FUNCTION public.sync_profile_circulation_borrower_names()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
BEGIN
    UPDATE public.reservations
    SET borrower_name = NEW.full_name
    WHERE user_id = NEW.id;

    UPDATE public.sanctions
    SET borrower_name = NEW.full_name
    WHERE user_id = NEW.id;

    RETURN NEW;
END;
$$;

REVOKE ALL ON FUNCTION public.sync_profile_circulation_borrower_names()
FROM PUBLIC, anon, authenticated;

DROP TRIGGER IF EXISTS profiles_sync_reservation_sanction_borrower_names
ON public.profiles;

CREATE TRIGGER profiles_sync_reservation_sanction_borrower_names
AFTER UPDATE OF full_name
ON public.profiles
FOR EACH ROW
EXECUTE FUNCTION public.sync_profile_circulation_borrower_names();

CREATE OR REPLACE FUNCTION public.sync_reservation_sanction_book_titles()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
BEGIN
    UPDATE public.reservations
    SET book_title = NEW.title
    WHERE book_id = NEW.id;

    UPDATE public.sanctions AS s
    SET book_title = NEW.title
    FROM public.loans AS l
    JOIN public.copies AS c ON c.id = l.copy_id
    WHERE s.loan_id = l.id
      AND c.book_id = NEW.id;

    RETURN NEW;
END;
$$;

REVOKE ALL ON FUNCTION public.sync_reservation_sanction_book_titles()
FROM PUBLIC, anon, authenticated;

DROP TRIGGER IF EXISTS books_sync_reservation_sanction_book_titles
ON public.books;

CREATE TRIGGER books_sync_reservation_sanction_book_titles
AFTER UPDATE OF title
ON public.books
FOR EACH ROW
EXECUTE FUNCTION public.sync_reservation_sanction_book_titles();

CREATE OR REPLACE FUNCTION public.sync_sanction_book_titles_on_loan_change()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
BEGIN
    UPDATE public.sanctions AS s
    SET book_title = b.title
    FROM public.copies AS c
    LEFT JOIN public.books AS b ON b.id = c.book_id
    WHERE s.loan_id = NEW.id
      AND c.id = NEW.copy_id;

    RETURN NEW;
END;
$$;

REVOKE ALL ON FUNCTION public.sync_sanction_book_titles_on_loan_change()
FROM PUBLIC, anon, authenticated;

DROP TRIGGER IF EXISTS loans_sync_sanction_book_titles
ON public.loans;

CREATE TRIGGER loans_sync_sanction_book_titles
AFTER UPDATE OF copy_id
ON public.loans
FOR EACH ROW
EXECUTE FUNCTION public.sync_sanction_book_titles_on_loan_change();

CREATE OR REPLACE FUNCTION public.sync_sanction_book_titles_on_copy_change()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $$
BEGIN
    UPDATE public.sanctions AS s
    SET book_title = b.title
    FROM public.loans AS l
    LEFT JOIN public.books AS b ON b.id = NEW.book_id
    WHERE s.loan_id = l.id
      AND l.copy_id = NEW.id;

    RETURN NEW;
END;
$$;

REVOKE ALL ON FUNCTION public.sync_sanction_book_titles_on_copy_change()
FROM PUBLIC, anon, authenticated;

DROP TRIGGER IF EXISTS copies_sync_sanction_book_titles
ON public.copies;

CREATE TRIGGER copies_sync_sanction_book_titles
AFTER UPDATE OF book_id
ON public.copies
FOR EACH ROW
EXECUTE FUNCTION public.sync_sanction_book_titles_on_copy_change();

NOTIFY pgrst, 'reload schema';

COMMIT;
