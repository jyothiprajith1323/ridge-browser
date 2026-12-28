UPDATE main.switch SET off = (SELECT off FROM old_switch);
INSERT INTO main.client(name, profile, off, drafts, tasks, pages, max_calls, max_drafts, max_pages)
    SELECT c.name, c.profile, c.off,
        coalesce((SELECT allowed FROM old_permission p WHERE (p.name, p.profile, p.what) = (c.name, c.profile, 'drafts')), 1),
        coalesce((SELECT allowed FROM old_permission p WHERE (p.name, p.profile, p.what) = (c.name, c.profile, 'tasks')), 1),
        coalesce((SELECT allowed FROM old_permission p WHERE (p.name, p.profile, p.what) = (c.name, c.profile, 'pages')), 0),
        coalesce((SELECT most FROM old_quota q WHERE (q.name, q.profile, q.what) = (c.name, c.profile, 'calls')), 1000),
        coalesce((SELECT most FROM old_quota q WHERE (q.name, q.profile, q.what) = (c.name, c.profile, 'drafts')), 100),
        coalesce((SELECT most FROM old_quota q WHERE (q.name, q.profile, q.what) = (c.name, c.profile, 'pages')), 100)
    FROM old_client c;
INSERT INTO main.usage(name, profile, day, calls, drafts, pages)
    SELECT name, profile, day, sum(iif(what = 'calls', used, 0)), sum(iif(what = 'drafts', used, 0)),
        sum(iif(what = 'pages', used, 0))
    FROM old_usage GROUP BY name, profile, day;
INSERT INTO main.draft(id, name, profile, kind, title, text, revision, updated)
    SELECT id, name, profile, kind, title, text, revision, updated FROM old_draft;
INSERT INTO main.task(id, name, profile, title, instruction, repeats, due)
    SELECT id, name, profile, title, instruction, repeats, due FROM old_task;
-- Version 1 knows no rows by Ridge itself.
INSERT INTO main.history(seq, created, who, name, profile, action, outcome, item)
    SELECT seq, created, who, name, profile, action, outcome, item FROM old_history WHERE who <> 'ridge';
-- The number of the last request is kept too: the history names it, so it must not be given again.
DELETE FROM main.sqlite_sequence;
INSERT INTO main.sqlite_sequence(name, seq)
    SELECT name, seq FROM old_sequence WHERE name IN ('draft', 'task', 'history', 'request');
DROP TABLE old_switch;
DROP TABLE old_client;
DROP TABLE old_permission;
DROP TABLE old_quota;
DROP TABLE old_usage;
DROP TABLE old_draft;
DROP TABLE old_task;
DROP TABLE old_history;
DROP TABLE old_sequence;
