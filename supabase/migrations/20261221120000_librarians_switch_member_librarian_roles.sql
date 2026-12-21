-- ============================================================
-- BiblioFlow
-- Migration: Librarians can switch profiles between member and librarian
-- ============================================================
--
-- Admins keep every ability they had (any role, last-admin protection).
-- Active librarians can now change a profile between 'member' and 'librarian' only:
--   * they cannot assign the admin role;
--   * they cannot change the role of an admin;
--   * they cannot change their own role (they would lose staff access mid-session).
-- Staff roles still require an active profile. Role changes stay serialized by the same
-- transaction-level advisory lock as before.

CREATE OR REPLACE FUNCTION public.set_profile_role(
    p_user_id UUID,
    p_role public.profile_role
)
RETURNS VOID
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, auth, pg_temp
AS $function$
DECLARE
    v_is_admin BOOLEAN;
    v_old_role public.profile_role;
    v_target_status public.profile_status;
    v_other_active_admins BIGINT;
BEGIN
    -- Serialize all role changes.
    PERFORM pg_catalog.pg_advisory_xact_lock(20261116, 1);

    IF auth.uid() IS NULL OR NOT public.is_librarian_or_admin() THEN
        RAISE EXCEPTION 'Only active library staff can change profile roles'
            USING ERRCODE = '42501';
    END IF;

    v_is_admin := public.is_admin();

    SELECT p.role, p.status
    INTO v_old_role, v_target_status
    FROM public.profiles AS p
    WHERE p.id = p_user_id
    FOR UPDATE;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Profile not found';
    END IF;

    IF NOT v_is_admin THEN
        IF p_user_id = auth.uid() THEN
            RAISE EXCEPTION 'You cannot change your own role';
        END IF;

        IF p_role NOT IN ('member', 'librarian')
           OR v_old_role NOT IN ('member', 'librarian') THEN
            RAISE EXCEPTION 'Librarians can only switch members and librarians'
                USING ERRCODE = '42501';
        END IF;
    END IF;

    -- Staff roles can only be assigned to active profiles.
    IF p_role IN ('librarian', 'admin')
       AND v_target_status <> 'active' THEN
        RAISE EXCEPTION 'Only active profiles can be assigned a staff role';
    END IF;

    -- Never allow the last active administrator to be demoted.
    IF v_old_role = 'admin' AND p_role <> 'admin' THEN
        SELECT COUNT(*)
        INTO v_other_active_admins
        FROM public.profiles AS p
        WHERE p.role = 'admin'
          AND p.status = 'active'
          AND p.id <> p_user_id;

        IF v_other_active_admins = 0 THEN
            RAISE EXCEPTION 'At least one active admin must remain';
        END IF;
    END IF;

    UPDATE public.profiles
    SET role = p_role
    WHERE id = p_user_id;
END;
$function$;

REVOKE ALL ON FUNCTION public.set_profile_role(UUID, public.profile_role)
    FROM PUBLIC, anon, authenticated;
GRANT EXECUTE ON FUNCTION public.set_profile_role(UUID, public.profile_role)
    TO authenticated;
