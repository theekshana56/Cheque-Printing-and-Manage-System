-- 1. Approval of large cheques (maker-checker): a draft at or above the limit in Settings ("approval_limit_cents",
--    0 = off) must be approved by the Admin before it can be sent to the printer. The Admin's own cheques need none.
-- 2. A replacement cheque for a returned one remembers which cheque it replaces.
ALTER TABLE cheque ADD COLUMN approved_by TEXT;
ALTER TABLE cheque ADD COLUMN approved_at TEXT;
ALTER TABLE cheque ADD COLUMN replaces_id INTEGER REFERENCES cheque(id);

-- On the shared server only the Admin may approve (on one PC app_session_role() is empty: the program checks)
CREATE TRIGGER cheque_approve_admin_only BEFORE UPDATE OF approved_at ON cheque
WHEN NEW.approved_at IS NOT NULL AND OLD.approved_at IS NULL
  AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
BEGIN SELECT RAISE(ABORT, 'Only the Admin can approve a cheque.'); END;

-- On the shared server a large cheque cannot be sent to the printer, or printed, without the Admin's approval
CREATE TRIGGER cheque_large_needs_approval BEFORE UPDATE OF status, print_sent_at ON cheque
WHEN ((OLD.status = 'DRAFT' AND NEW.status = 'PRINTED') OR (OLD.print_sent_at IS NULL AND NEW.print_sent_at IS NOT NULL))
  AND NEW.approved_at IS NULL
  AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
  AND COALESCE((SELECT CAST(setting_value AS INTEGER) FROM app_setting WHERE setting_key = 'approval_limit_cents'), 0) > 0
  AND NEW.amount_cents >= (SELECT CAST(setting_value AS INTEGER) FROM app_setting WHERE setting_key = 'approval_limit_cents')
BEGIN SELECT RAISE(ABORT, 'This cheque is above the approval limit. The Admin must approve it before it is printed.'); END;

-- An approved draft that is changed (payee, amount or date) needs approving again
CREATE TRIGGER cheque_change_clears_approval AFTER UPDATE OF payee_id, amount_cents, cheque_date ON cheque
WHEN OLD.approved_at IS NOT NULL AND NEW.approved_at IS NOT NULL
  AND (NEW.payee_id IS NOT OLD.payee_id OR NEW.amount_cents IS NOT OLD.amount_cents OR NEW.cheque_date IS NOT OLD.cheque_date)
BEGIN UPDATE cheque SET approved_by = NULL, approved_at = NULL WHERE id = NEW.id; END;

-- The change history records approvals
CREATE TRIGGER cheque_history_approval AFTER UPDATE OF approved_at ON cheque
WHEN NEW.approved_at IS NOT OLD.approved_at
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque', NEW.id, 'CHANGE',
          json_object('approved_by', json_array(OLD.approved_by, NEW.approved_by)));
END;
