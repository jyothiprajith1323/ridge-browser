-- From version 1. The old rows wait in memory while the tables are made again, because a renamed
-- table would not have the definition that is checked at every start.
CREATE TEMP TABLE old_switch AS SELECT * FROM main.switch;
CREATE TEMP TABLE old_client AS SELECT * FROM main.client;
CREATE TEMP TABLE old_usage AS SELECT * FROM main.usage;
CREATE TEMP TABLE old_draft AS SELECT * FROM main.draft;
CREATE TEMP TABLE old_task AS SELECT * FROM main.task;
CREATE TEMP TABLE old_history AS SELECT * FROM main.history;
CREATE TEMP TABLE old_sequence AS SELECT name, seq FROM main.sqlite_sequence;
DROP TABLE main.usage;
DROP TABLE main.draft;
DROP TABLE main.task;
DROP TABLE main.history;
DROP TABLE main.client;
DROP TABLE main.switch;
