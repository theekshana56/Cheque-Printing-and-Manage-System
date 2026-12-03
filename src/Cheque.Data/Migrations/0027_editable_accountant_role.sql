-- Every role can now be changed by the Admin, the Accountant role too. A user the Admin never gave a role has the
-- Accountant role, as it is set now (not a fixed list), so the database checks on the shared server use it as well.
DROP TRIGGER cheque_role_insert;
CREATE TRIGGER cheque_role_insert BEFORE INSERT ON cheque
WHEN NEW.status = 'DRAFT' AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
 AND EXISTS (SELECT 1 FROM user_role r
             WHERE r.id = COALESCE((SELECT role_id FROM user_role_member WHERE user_name = app_session_user()),
                                   (SELECT id FROM user_role WHERE is_builtin = 1 AND name = 'Accountant'))
               AND ((',' || r.permissions || ',') NOT LIKE '%,cheques.write,%'
                    OR (r.max_amount_cents IS NOT NULL AND NEW.amount_cents > r.max_amount_cents)))
BEGIN SELECT RAISE(ABORT, 'Your role does not allow writing this cheque. Ask the Admin.'); END;

DROP TRIGGER cheque_role_update;
CREATE TRIGGER cheque_role_update BEFORE UPDATE OF payee_id, amount_cents, cheque_date ON cheque
WHEN OLD.status = 'DRAFT' AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
 AND (NEW.payee_id IS NOT OLD.payee_id OR NEW.amount_cents IS NOT OLD.amount_cents OR NEW.cheque_date IS NOT OLD.cheque_date)
 AND EXISTS (SELECT 1 FROM user_role r
             WHERE r.id = COALESCE((SELECT role_id FROM user_role_member WHERE user_name = app_session_user()),
                                   (SELECT id FROM user_role WHERE is_builtin = 1 AND name = 'Accountant'))
               AND ((',' || r.permissions || ',') NOT LIKE '%,cheques.write,%'
                    OR (r.max_amount_cents IS NOT NULL AND NEW.amount_cents > r.max_amount_cents)))
BEGIN SELECT RAISE(ABORT, 'Your role does not allow changing this cheque. Ask the Admin.'); END;

DROP TRIGGER cheque_approve_admin_only;
CREATE TRIGGER cheque_approve_admin_only BEFORE UPDATE OF approved_at ON cheque
WHEN NEW.approved_at IS NOT NULL AND OLD.approved_at IS NULL
  AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
  AND (OLD.created_by = app_session_user()
       OR NOT EXISTS (SELECT 1 FROM user_role r
                      WHERE r.id = COALESCE((SELECT role_id FROM user_role_member WHERE user_name = app_session_user()),
                                            (SELECT id FROM user_role WHERE is_builtin = 1 AND name = 'Accountant'))
                        AND (',' || r.permissions || ',') LIKE '%,cheques.approve,%'))
BEGIN SELECT RAISE(ABORT, 'Only the Admin, or someone whose role allows approving, can approve a cheque (and not one they wrote).'); END;
