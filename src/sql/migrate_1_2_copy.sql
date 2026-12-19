INSERT INTO audit(seq, created, session, event) SELECT seq, created, session, event FROM audit_v1;
DROP TABLE audit_v1;
