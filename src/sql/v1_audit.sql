CREATE TABLE audit (
    seq INTEGER PRIMARY KEY AUTOINCREMENT,
    created INTEGER NOT NULL DEFAULT (unixepoch()),
    session TEXT NOT NULL CHECK(length(session) = 32),
    event TEXT NOT NULL CHECK(event IN (
        'session.started', 'session.closed', 'session.aborted', 'protocol.invalid',
        'protocol.rejected', 'guide.read', 'draft.created', 'draft.list',
        'draft.cancelled', 'tool.denied'
    ))
) STRICT;
CREATE INDEX audit_created ON audit(created);
