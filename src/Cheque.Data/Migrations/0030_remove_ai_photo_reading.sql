-- AI cheque-photo reading was removed from the program. This deletes its stored settings from existing
-- company files, including any saved API key, so nothing sensitive is left behind in the database.
--
-- Safe during a migration: there is no signed-in user here, so the "only the Admin" triggers on app_setting
-- (which are guarded by "app_session_role() IS NOT NULL") do not fire. The history trigger does fire and
-- records the removal in the change log as "(this PC)", which is the behaviour we want.
DELETE FROM app_setting WHERE setting_key LIKE 'ai.%';
