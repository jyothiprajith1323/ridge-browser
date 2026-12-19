DROP INDEX audit_created;
DROP TRIGGER job_no_delete;
ALTER TABLE audit RENAME TO audit_v2;
