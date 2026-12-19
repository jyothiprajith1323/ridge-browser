CREATE TRIGGER job_retention BEFORE DELETE ON job
WHEN OLD.state NOT IN ('cancelled', 'failed', 'completed')
  OR OLD.updated > unixepoch() - 86400
BEGIN
    SELECT RAISE(ABORT, 'job is not eligible for deletion');
END;
