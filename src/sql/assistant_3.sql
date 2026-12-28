-- Added by version 3. Without a row in mode or tool, nothing is held back.
CREATE TABLE mode (
    name TEXT NOT NULL,
    profile TEXT NOT NULL,
    read_only INTEGER NOT NULL CHECK(read_only IN (0, 1)),
    PRIMARY KEY(name, profile),
    FOREIGN KEY(name, profile) REFERENCES client(name, profile)
) STRICT;
CREATE TABLE tool (
    name TEXT NOT NULL,
    profile TEXT NOT NULL,
    tool TEXT NOT NULL,
    allowed INTEGER NOT NULL CHECK(allowed IN (0, 1)),
    PRIMARY KEY(name, profile, tool),
    FOREIGN KEY(name, profile) REFERENCES client(name, profile)
) STRICT;
-- One row for each running program of an assistant. It is alive while it holds the lock on the file
-- of that number in the folder 'live'.
CREATE TABLE live (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL,
    profile TEXT NOT NULL,
    kind TEXT NOT NULL CHECK(kind IN ('workspace', 'pages', 'connect')),
    since INTEGER NOT NULL,
    last INTEGER NOT NULL,
    stop INTEGER NOT NULL DEFAULT 0 CHECK(stop IN (0, 1)),
    FOREIGN KEY(name, profile) REFERENCES client(name, profile)
) STRICT;
