-- =====================================================================
-- MCT Payroll System - Supabase Storage Provisioning & RLS
-- Private bucket 'attendance-files' (12 MB limit, adaptive GZip or raw)
-- Scoped strictly to active Supervisors assigned to the target company.
-- =====================================================================

BEGIN;

-- 1. Provision or update the private attendance-files bucket.
INSERT INTO storage.buckets (id, name, public, file_size_limit, allowed_mime_types)
VALUES (
    'attendance-files',
    'attendance-files',
    FALSE,
    12582912,
    ARRAY['application/gzip', 'application/octet-stream']
)
ON CONFLICT (id) DO UPDATE
SET public = EXCLUDED.public,
    file_size_limit = EXCLUDED.file_size_limit,
    allowed_mime_types = EXCLUDED.allowed_mime_types;

-- 2. SECURITY DEFINER helper with locked search_path verifying active Supervisor
--    company membership against the object's top-level {companyId}/ folder prefix.
--    When is_delete = true, blocks deleting objects belonging to COMMITTED or CANCELLED batches.
CREATE OR REPLACE FUNCTION public.can_access_attendance_file(
    object_name TEXT,
    is_delete BOOLEAN DEFAULT FALSE
)
RETURNS BOOLEAN
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = ''
AS $$
DECLARE
    caller_uid UUID := (SELECT auth.uid());
    folder_company TEXT;
    is_allowed_supervisor BOOLEAN;
BEGIN
    IF caller_uid IS NULL OR object_name IS NULL OR btrim(object_name) = '' THEN
        RETURN FALSE;
    END IF;

    folder_company := (storage.foldername(object_name))[1];
    IF folder_company IS NULL OR btrim(folder_company) = '' THEN
        RETURN FALSE;
    END IF;

    SELECT EXISTS (
        SELECT 1
        FROM public.employees e
        INNER JOIN public.employee_companies ec ON ec.employee_id = e.employee_id
        INNER JOIN public.companies c ON c.company_id = ec.company_id
        WHERE e.auth_user_id = caller_uid
          AND e.role = 'SUPERVISOR'
          AND e.status = 'ACTIVE'
          AND c.is_active = TRUE
          AND ec.company_id::text = folder_company
    )
    INTO is_allowed_supervisor;

    IF NOT is_allowed_supervisor THEN
        RETURN FALSE;
    END IF;

    IF is_delete THEN
        IF EXISTS (
            SELECT 1
            FROM public.attendance_files f
            WHERE f.storage_path = object_name
              AND f.status IN ('COMMITTED', 'CANCELLED')
        ) THEN
            RETURN FALSE;
        END IF;
    END IF;

    RETURN TRUE;
END;
$$;

REVOKE ALL ON FUNCTION public.can_access_attendance_file(TEXT, BOOLEAN) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.can_access_attendance_file(TEXT, BOOLEAN) TO authenticated;

-- 3. Storage RLS policies on storage.objects (SELECT, INSERT, DELETE only; no UPDATE).
DROP POLICY IF EXISTS "attendance_files_supervisor_select" ON storage.objects;
CREATE POLICY "attendance_files_supervisor_select"
    ON storage.objects
    FOR SELECT
    TO authenticated
    USING (
        bucket_id = 'attendance-files'
        AND public.can_access_attendance_file(name, FALSE)
    );

DROP POLICY IF EXISTS "attendance_files_supervisor_insert" ON storage.objects;
CREATE POLICY "attendance_files_supervisor_insert"
    ON storage.objects
    FOR INSERT
    TO authenticated
    WITH CHECK (
        bucket_id = 'attendance-files'
        AND public.can_access_attendance_file(name, FALSE)
    );

DROP POLICY IF EXISTS "attendance_files_supervisor_delete" ON storage.objects;
CREATE POLICY "attendance_files_supervisor_delete"
    ON storage.objects
    FOR DELETE
    TO authenticated
    USING (
        bucket_id = 'attendance-files'
        AND public.can_access_attendance_file(name, TRUE)
    );

COMMIT;
