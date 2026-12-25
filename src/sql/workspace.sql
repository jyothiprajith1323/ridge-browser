CREATE TABLE workspace (
    id INTEGER PRIMARY KEY,
    profile TEXT NOT NULL CHECK(profile IN ('development','research','testing')),
    label TEXT NOT NULL CHECK(length(label) BETWEEN 1 AND 80),
    UNIQUE(profile, label)
) STRICT;
