-- What happened at the bank to a printed cheque: CLEARED (the money left the account) or RETURNED (the bank sent it
-- back unpaid). Marked by the Admin from the bank statement; later it can come from the bank itself.
-- Nothing is lost: a mark can be undone, and every mark and undo is in the activity log and the change history.
ALTER TABLE cheque ADD COLUMN clear_status TEXT CHECK (clear_status IN ('CLEARED','RETURNED'));
ALTER TABLE cheque ADD COLUMN clear_date TEXT;          -- the date on the bank statement (yyyy-MM-dd)
ALTER TABLE cheque ADD COLUMN clear_reason TEXT;        -- why it was returned (a code, see ChequeRules.ReturnReasons)
ALTER TABLE cheque ADD COLUMN clear_note TEXT;
ALTER TABLE cheque ADD COLUMN clear_marked_by TEXT;
ALTER TABLE cheque ADD COLUMN clear_marked_at TEXT;

CREATE INDEX cheque_clear_status ON cheque (clear_status);

-- Only a printed cheque can be cleared or returned, and a mark always has its date
CREATE TRIGGER cheque_clear_only_printed BEFORE UPDATE OF clear_status, clear_date, clear_reason ON cheque
WHEN NEW.clear_status IS NOT NULL AND (NEW.status <> 'PRINTED' OR NEW.clear_date IS NULL)
BEGIN SELECT RAISE(ABORT, 'Only a printed cheque can be marked cleared or returned, with the date from the bank statement.'); END;

-- On the shared server only the Admin may mark or undo (on one PC app_session_role() is empty)
CREATE TRIGGER cheque_clear_admin_only BEFORE UPDATE OF clear_status, clear_date, clear_reason ON cheque
WHEN (NEW.clear_status IS NOT OLD.clear_status OR NEW.clear_date IS NOT OLD.clear_date OR NEW.clear_reason IS NOT OLD.clear_reason)
  AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
BEGIN SELECT RAISE(ABORT, 'Only the Admin can mark a cheque cleared or returned.'); END;

-- The money of a cleared cheque has left the account: it cannot be voided
CREATE TRIGGER cheque_cleared_no_void BEFORE UPDATE OF status ON cheque
WHEN OLD.clear_status = 'CLEARED' AND NEW.status = 'VOID'
BEGIN SELECT RAISE(ABORT, 'This cheque was cleared by the bank, so it cannot be voided. If it was marked cleared by mistake, undo that first.'); END;

-- The change history records every mark and undo
CREATE TRIGGER cheque_history_clear AFTER UPDATE OF clear_status, clear_date, clear_reason ON cheque
WHEN NEW.clear_status IS NOT OLD.clear_status OR NEW.clear_date IS NOT OLD.clear_date OR NEW.clear_reason IS NOT OLD.clear_reason
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque', NEW.id, 'CHANGE',
          json_object('bank', json_array(OLD.clear_status, NEW.clear_status), 'bank_date', json_array(OLD.clear_date, NEW.clear_date),
                      'returned_reason', json_array(OLD.clear_reason, NEW.clear_reason)));
END;
