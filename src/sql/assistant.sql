CREATE TABLE switch (
    id INTEGER PRIMARY KEY CHECK(id = 1),
    off INTEGER NOT NULL DEFAULT 0 CHECK(off IN (0, 1))
) STRICT;
INSERT INTO switch(id) VALUES (1);
CREATE TABLE client (
    name TEXT NOT NULL CHECK(length(name) BETWEEN 1 AND 40),
    profile TEXT NOT NULL CHECK(profile IN ('personal', 'development', 'research', 'company')),
    off INTEGER NOT NULL DEFAULT 0 CHECK(off IN (0, 1)),
    PRIMARY KEY(name, profile)
) STRICT;
-- One row for each thing the owner has set. Without a row, the first value in the program holds, so
-- a new group needs no new version of this file.
CREATE TABLE permission (
    name TEXT NOT NULL,
    profile TEXT NOT NULL,
    what TEXT NOT NULL,
    allowed INTEGER NOT NULL CHECK(allowed IN (0, 1)),
    PRIMARY KEY(name, profile, what),
    FOREIGN KEY(name, profile) REFERENCES client(name, profile)
) STRICT;
CREATE TABLE quota (
    name TEXT NOT NULL,
    profile TEXT NOT NULL,
    what TEXT NOT NULL,
    most INTEGER NOT NULL CHECK(most BETWEEN 0 AND 100000),
    PRIMARY KEY(name, profile, what),
    FOREIGN KEY(name, profile) REFERENCES client(name, profile)
) STRICT;
-- Counted here and not from the history, so that deleting old rows does not change a limit.
-- Repeated refusals are counted here too, as 'refused.…', and reach the history once a day.
CREATE TABLE usage (
    name TEXT NOT NULL,
    profile TEXT NOT NULL,
    day INTEGER NOT NULL,
    what TEXT NOT NULL,
    used INTEGER NOT NULL CHECK(used >= 0),
    PRIMARY KEY(name, profile, day, what),
    FOREIGN KEY(name, profile) REFERENCES client(name, profile)
) STRICT;
CREATE TABLE draft (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL,
    profile TEXT NOT NULL,
    kind TEXT NOT NULL CHECK(kind IN ('note', 'email', 'post', 'document')),
    title TEXT NOT NULL,
    text TEXT NOT NULL,
    revision INTEGER NOT NULL DEFAULT 1 CHECK(revision >= 1),
    updated INTEGER NOT NULL,
    FOREIGN KEY(name, profile) REFERENCES client(name, profile)
) STRICT;
CREATE TABLE task (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL,
    profile TEXT NOT NULL,
    title TEXT NOT NULL,
    instruction TEXT NOT NULL,
    repeats TEXT NOT NULL CHECK(repeats IN ('once', 'daily', 'weekdays', 'weekly')),
    due TEXT CHECK(due IS NULL OR length(due) = 16),
    FOREIGN KEY(name, profile) REFERENCES client(name, profile)
) STRICT;
-- What the owner has picked for a profile, one row each: a website, or later a folder. Nothing is
-- picked at first.
CREATE TABLE choice (
    profile TEXT NOT NULL CHECK(profile IN ('personal', 'development', 'research', 'company')),
    what TEXT NOT NULL,
    value TEXT NOT NULL,
    PRIMARY KEY(profile, what, value)
) STRICT;
-- A copy of one draft revision for one destination. title, text and details are emptied when it
-- ends; the digest stays. since is when the present state began.
CREATE TABLE request (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL,
    profile TEXT NOT NULL,
    draft INTEGER NOT NULL,
    revision INTEGER NOT NULL,
    destination TEXT NOT NULL,
    details TEXT NOT NULL,
    kind TEXT NOT NULL,
    title TEXT NOT NULL,
    text TEXT NOT NULL,
    nonce BLOB NOT NULL CHECK(length(nonce) = 16),
    digest BLOB NOT NULL CHECK(length(digest) = 32),
    state TEXT NOT NULL CHECK(state IN ('waiting', 'approved', 'sending', 'sent', 'failed',
                                        'unknown', 'refused', 'cancelled', 'expired')),
    since INTEGER NOT NULL,
    FOREIGN KEY(name, profile) REFERENCES client(name, profile)
) STRICT;
-- Fixed words and numbers only. No text, title, address or path.
CREATE TABLE history (
    seq INTEGER PRIMARY KEY AUTOINCREMENT,
    created INTEGER NOT NULL,
    who TEXT NOT NULL CHECK(who IN ('owner', 'assistant', 'ridge')),
    name TEXT NOT NULL,
    profile TEXT NOT NULL,
    action TEXT NOT NULL,
    outcome TEXT NOT NULL,
    item INTEGER
) STRICT;
