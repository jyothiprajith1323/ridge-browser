UPDATE main.switch SET off = (SELECT off FROM old_switch);
INSERT INTO main.client(name, profile, off) SELECT name, profile, off FROM old_client;
INSERT INTO main.permission(name, profile, what, allowed)
    SELECT name, profile, 'drafts', drafts FROM old_client
    UNION ALL SELECT name, profile, 'tasks', tasks FROM old_client
    UNION ALL SELECT name, profile, 'pages', pages FROM old_client;
INSERT INTO main.quota(name, profile, what, most)
    SELECT name, profile, 'calls', max_calls FROM old_client
    UNION ALL SELECT name, profile, 'drafts', max_drafts FROM old_client
    UNION ALL SELECT name, profile, 'pages', max_pages FROM old_client;
INSERT INTO main.usage(name, profile, day, what, used)
    SELECT name, profile, day, 'calls', calls FROM old_usage
    UNION ALL SELECT name, profile, day, 'drafts', drafts FROM old_usage
    UNION ALL SELECT name, profile, day, 'pages', pages FROM old_usage;
INSERT INTO main.draft(id, name, profile, kind, title, text, revision, updated)
    SELECT id, name, profile, kind, title, text, revision, updated FROM old_draft;
INSERT INTO main.task(id, name, profile, title, instruction, repeats, due)
    SELECT id, name, profile, title, instruction, repeats, due FROM old_task;
INSERT INTO main.history(seq, created, who, name, profile, action, outcome, item)
    SELECT seq, created, who, name, profile, action, outcome, item FROM old_history;
-- So that the number of a deleted draft is never given again.
DELETE FROM main.sqlite_sequence;
INSERT INTO main.sqlite_sequence(name, seq) SELECT name, seq FROM old_sequence;
DROP TABLE old_switch;
DROP TABLE old_client;
DROP TABLE old_usage;
DROP TABLE old_draft;
DROP TABLE old_task;
DROP TABLE old_history;
DROP TABLE old_sequence;
