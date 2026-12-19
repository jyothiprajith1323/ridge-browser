INSERT INTO audit(seq, created, session, event, job) SELECT seq, created, session, event, job FROM audit_v2;
DROP TABLE audit_v2;
