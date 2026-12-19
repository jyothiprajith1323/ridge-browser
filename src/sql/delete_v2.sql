CREATE TRIGGER job_no_delete BEFORE DELETE ON job
BEGIN
    SELECT RAISE(ABORT, 'jobs are retained');
END;
