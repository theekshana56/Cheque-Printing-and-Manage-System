-- Cleared automatically: when the Admin turns it on (Settings), a printed cheque still waiting at the bank is taken
-- as cleared a few working days after its date, without anyone marking it. It shows as "Cleared (auto)" until the
-- bank statement or the Admin confirms it; the Admin can still mark it returned or "not paid yet".
ALTER TABLE cheque ADD COLUMN clear_auto INTEGER NOT NULL DEFAULT 0;      -- 1: cleared automatically, not confirmed yet
ALTER TABLE cheque ADD COLUMN auto_clear_off INTEGER NOT NULL DEFAULT 0;  -- 1: the Admin said "not paid yet": never auto again

-- On the shared server only the Admin may mark or undo. The one exception is the automatic clearing, which any
-- signed-in PC may do: only a waiting printed cheque, only when the Admin turned it on, and not before the days set.
DROP TRIGGER cheque_clear_admin_only;
CREATE TRIGGER cheque_clear_admin_only BEFORE UPDATE OF clear_status, clear_date, clear_reason ON cheque
WHEN (NEW.clear_status IS NOT OLD.clear_status OR NEW.clear_date IS NOT OLD.clear_date OR NEW.clear_reason IS NOT OLD.clear_reason)
  AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
  AND NOT (
        OLD.clear_status IS NULL AND NEW.clear_status = 'CLEARED' AND NEW.clear_auto = 1 AND OLD.auto_clear_off = 0
    AND OLD.status = 'PRINTED' AND NEW.clear_reason IS NULL
    AND NEW.clear_date >= OLD.cheque_date AND NEW.clear_date <= date('now', 'localtime')
    AND CAST(COALESCE((SELECT setting_value FROM app_setting WHERE setting_key = 'auto_clear_days'), '0') AS INTEGER) > 0
    AND julianday(date('now', 'localtime')) - julianday(OLD.cheque_date) >=
        CAST((SELECT setting_value FROM app_setting WHERE setting_key = 'auto_clear_days') AS INTEGER))
BEGIN SELECT RAISE(ABORT, 'Only the Admin can mark a cheque cleared or returned.'); END;

-- "Cleared automatically" and "never automatically" are the Admin's to change, apart from the automatic clearing itself
CREATE TRIGGER cheque_auto_clear_admin_only BEFORE UPDATE OF clear_auto, auto_clear_off ON cheque
WHEN (NEW.clear_auto IS NOT OLD.clear_auto OR NEW.auto_clear_off IS NOT OLD.auto_clear_off)
  AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
  AND NOT (OLD.clear_auto = 0 AND NEW.clear_auto = 1 AND OLD.clear_status IS NULL AND NEW.clear_status = 'CLEARED'
           AND NEW.auto_clear_off = OLD.auto_clear_off)
BEGIN SELECT RAISE(ABORT, 'Only the Admin can change how a cheque was cleared.'); END;

CREATE INDEX cheque_waiting ON cheque (status, clear_status, cheque_date);
