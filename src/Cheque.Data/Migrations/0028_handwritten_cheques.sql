-- Cheques written by hand: a blank leaf from one of the company's books was given out, the client filled it in and
-- sent a photo. The cheque is recorded as issued (like a printed one), with the photo attached, and marked by_hand.
ALTER TABLE cheque ADD COLUMN by_hand INTEGER NOT NULL DEFAULT 0;

-- On the shared server the person's role must allow writing cheques, within its amount limit
CREATE TRIGGER cheque_by_hand_role BEFORE INSERT ON cheque
WHEN NEW.by_hand = 1 AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
 AND EXISTS (SELECT 1 FROM user_role r
             WHERE r.id = COALESCE((SELECT role_id FROM user_role_member WHERE user_name = app_session_user()),
                                   (SELECT id FROM user_role WHERE is_builtin = 1 AND name = 'Accountant'))
               AND ((',' || r.permissions || ',') NOT LIKE '%,cheques.write,%'
                    OR (r.max_amount_cents IS NOT NULL AND NEW.amount_cents > r.max_amount_cents)))
BEGIN SELECT RAISE(ABORT, 'Your role does not allow recording this cheque. Ask the Admin.'); END;

-- Reading cheque photos with AI (and its API key): only the Admin may turn it on or change it
CREATE TRIGGER app_setting_ai_admin_add BEFORE INSERT ON app_setting
WHEN NEW.setting_key LIKE 'ai.%' AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
BEGIN SELECT RAISE(ABORT, 'Only the Admin can change how cheque photos are read.'); END;
CREATE TRIGGER app_setting_ai_admin_change BEFORE UPDATE ON app_setting
WHEN (OLD.setting_key LIKE 'ai.%' OR NEW.setting_key LIKE 'ai.%') AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
BEGIN SELECT RAISE(ABORT, 'Only the Admin can change how cheque photos are read.'); END;
CREATE TRIGGER app_setting_ai_admin_remove BEFORE DELETE ON app_setting
WHEN OLD.setting_key LIKE 'ai.%' AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
BEGIN SELECT RAISE(ABORT, 'Only the Admin can change how cheque photos are read.'); END;
