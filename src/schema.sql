CREATE TABLE workspace (
    id INTEGER PRIMARY KEY,
    profile TEXT NOT NULL CHECK(profile IN ('development','research','testing')),
    label TEXT NOT NULL CHECK(length(label) BETWEEN 1 AND 80),
    UNIQUE(profile, label)
) STRICT;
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
