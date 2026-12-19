CREATE TABLE audit (
    seq INTEGER PRIMARY KEY AUTOINCREMENT,
    created INTEGER NOT NULL DEFAULT (unixepoch()),
    session TEXT NOT NULL CHECK(length(session) = 32),
    event TEXT NOT NULL CHECK(event IN (
        'session.started', 'session.closed', 'session.aborted', 'protocol.invalid',
        'protocol.rejected', 'guide.read', 'draft.created', 'draft.list',
        'draft.cancelled', 'tool.denied',
        'job.created', 'job.running', 'job.awaiting_approval', 'job.interrupted',
        'job.cancelled', 'job.failed', 'job.completed'
    )),
    job INTEGER CHECK(job IS NULL OR job > 0)
) STRICT;
CREATE INDEX audit_created ON audit(created);
CREATE TABLE job (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    kind TEXT NOT NULL CHECK(kind = 'synthetic'),
    state TEXT NOT NULL CHECK(state IN (
        'queued', 'awaiting_approval', 'running', 'interrupted',
        'cancelled', 'failed', 'completed'
    )),
    revision INTEGER NOT NULL DEFAULT 0 CHECK(revision >= 0),
    fence INTEGER NOT NULL DEFAULT 0 CHECK(fence >= 0),
    owner TEXT CHECK(owner IS NULL OR length(owner) = 32),
    lease_ms INTEGER,
    created INTEGER NOT NULL DEFAULT (unixepoch()),
    updated INTEGER NOT NULL DEFAULT (unixepoch()),
    CHECK((state IN ('running', 'awaiting_approval')) = (owner IS NOT NULL AND lease_ms IS NOT NULL)),
    CHECK(owner IS NOT NULL OR lease_ms IS NULL)
) STRICT;
CREATE TRIGGER job_guard BEFORE UPDATE ON job
WHEN OLD.state IN ('cancelled', 'failed', 'completed')
  OR NEW.revision <> OLD.revision + 1
  OR NEW.fence < OLD.fence
  OR NEW.id <> OLD.id
  OR NEW.kind <> OLD.kind
BEGIN
    SELECT RAISE(ABORT, 'illegal job update');
END;
CREATE TRIGGER job_transition BEFORE UPDATE OF state ON job
WHEN OLD.state <> NEW.state AND (OLD.state, NEW.state) NOT IN (VALUES
    ('queued', 'running'), ('queued', 'cancelled'),
    ('running', 'awaiting_approval'), ('running', 'completed'), ('running', 'failed'),
    ('running', 'cancelled'), ('running', 'interrupted'),
    ('awaiting_approval', 'running'), ('awaiting_approval', 'cancelled'),
    ('awaiting_approval', 'failed'), ('awaiting_approval', 'interrupted'),
    ('interrupted', 'awaiting_approval'), ('interrupted', 'cancelled'), ('interrupted', 'failed'))
BEGIN
    SELECT RAISE(ABORT, 'illegal job transition');
END;
CREATE TRIGGER job_no_delete BEFORE DELETE ON job
BEGIN
    SELECT RAISE(ABORT, 'jobs are retained');
END;
