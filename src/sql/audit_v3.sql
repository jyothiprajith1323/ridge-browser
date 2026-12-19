CREATE TABLE audit (
    seq INTEGER PRIMARY KEY AUTOINCREMENT,
    created INTEGER NOT NULL DEFAULT (unixepoch()),
    session TEXT NOT NULL CHECK(length(session) = 32),
    event TEXT NOT NULL CHECK(event IN (
        'session.started', 'session.closed', 'session.aborted', 'protocol.invalid',
        'protocol.rejected', 'guide.read', 'draft.created', 'draft.list',
        'draft.cancelled', 'tool.denied',
        'job.created', 'job.running', 'job.awaiting_approval', 'job.interrupted',
        'job.cancelled', 'job.failed', 'job.completed', 'job.stale', 'job.refused', 'job.pruned',
        'review.requested', 'review.approved', 'review.denied', 'review.expired', 'review.failed'
    )),
    job INTEGER CHECK(job IS NULL OR job > 0)
) STRICT;
CREATE INDEX audit_created ON audit(created);
