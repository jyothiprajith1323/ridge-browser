-- From version 2 back to version 1, for a rollback to an earlier Ridge. What version 1 does not know
-- (choices, requests, permissions of later groups) is dropped. Drafts, tasks and the history stay.
CREATE TEMP TABLE old_switch AS SELECT * FROM main.switch;
CREATE TEMP TABLE old_client AS SELECT * FROM main.client;
CREATE TEMP TABLE old_permission AS SELECT * FROM main.permission;
CREATE TEMP TABLE old_quota AS SELECT * FROM main.quota;
CREATE TEMP TABLE old_usage AS SELECT * FROM main.usage;
CREATE TEMP TABLE old_draft AS SELECT * FROM main.draft;
CREATE TEMP TABLE old_task AS SELECT * FROM main.task;
CREATE TEMP TABLE old_history AS SELECT * FROM main.history;
CREATE TEMP TABLE old_sequence AS SELECT name, seq FROM main.sqlite_sequence;
DROP TABLE main.request;
DROP TABLE main.choice;
DROP TABLE main.permission;
DROP TABLE main.quota;
DROP TABLE main.usage;
DROP TABLE main.draft;
DROP TABLE main.task;
DROP TABLE main.history;
DROP TABLE main.client;
DROP TABLE main.switch;
