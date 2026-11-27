-- On the shared server every connection knows who signed in on it (app_session_user()).
-- An activity log entry must carry that same name: nobody can write the log as someone else.
-- On a single PC app_session_user() is empty and nothing changes.
CREATE TRIGGER audit_log_true_user BEFORE INSERT ON audit_log
WHEN app_session_user() IS NOT NULL AND NEW.user_name IS NOT app_session_user()
BEGIN SELECT RAISE(ABORT, 'The activity log can only be written under your own name.'); END;
