CREATE TABLE switch (
    id INTEGER PRIMARY KEY CHECK(id = 1),
    off INTEGER NOT NULL DEFAULT 0 CHECK(off IN (0, 1))
) STRICT;
INSERT INTO switch(id) VALUES (1);
CREATE TABLE client (
    name TEXT NOT NULL CHECK(length(name) BETWEEN 1 AND 40),
    profile TEXT NOT NULL CHECK(profile IN ('personal', 'development', 'research', 'company')),
    off INTEGER NOT NULL DEFAULT 0 CHECK(off IN (0, 1)),
    drafts INTEGER NOT NULL DEFAULT 1 CHECK(drafts IN (0, 1)),
    tasks INTEGER NOT NULL DEFAULT 1 CHECK(tasks IN (0, 1)),
    pages INTEGER NOT NULL DEFAULT 0 CHECK(pages IN (0, 1)),
    max_calls INTEGER NOT NULL DEFAULT 1000 CHECK(max_calls BETWEEN 0 AND 100000),
    max_drafts INTEGER NOT NULL DEFAULT 100 CHECK(max_drafts BETWEEN 0 AND 100000),
    max_pages INTEGER NOT NULL DEFAULT 100 CHECK(max_pages BETWEEN 0 AND 100000),
    PRIMARY KEY(name, profile)
) STRICT;
-- Counted here and not from the history, so that deleting old rows does not change a limit.
-- noted holds one bit for each refusal already written to the history that day.
CREATE TABLE usage (
    name TEXT NOT NULL,
    profile TEXT NOT NULL,
    day INTEGER NOT NULL,
    calls INTEGER NOT NULL DEFAULT 0,
    drafts INTEGER NOT NULL DEFAULT 0,
    pages INTEGER NOT NULL DEFAULT 0,
    noted INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY(name, profile, day),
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
-- Fixed words and numbers only. No text, title, address or path.
CREATE TABLE history (
    seq INTEGER PRIMARY KEY AUTOINCREMENT,
    created INTEGER NOT NULL,
    who TEXT NOT NULL CHECK(who IN ('owner', 'assistant')),
    name TEXT NOT NULL,
    profile TEXT NOT NULL,
    action TEXT NOT NULL,
    outcome TEXT NOT NULL,
    item INTEGER
) STRICT;
