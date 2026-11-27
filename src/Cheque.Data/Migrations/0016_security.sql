-- A real print of a draft is recorded the moment it is sent to the printer.
-- From then on the draft is locked: it can only be printed (again) or voided, never changed.
ALTER TABLE cheque ADD COLUMN print_sent_at TEXT;

CREATE TRIGGER cheque_sent_is_frozen BEFORE UPDATE ON cheque
WHEN OLD.status = 'DRAFT' AND OLD.print_sent_at IS NOT NULL AND (
     NEW.payee_id       IS NOT OLD.payee_id
  OR NEW.amount_cents   IS NOT OLD.amount_cents
  OR NEW.cheque_date    IS NOT OLD.cheque_date
  OR NEW.cheque_book_id <> OLD.cheque_book_id
  OR NEW.cheque_number  <> OLD.cheque_number
  OR NEW.print_sent_at  IS NULL)
BEGIN SELECT RAISE(ABORT, 'This cheque was already sent to the printer. It cannot be changed; void it instead.'); END;

-- The activity log is only ever added to
CREATE TRIGGER audit_log_no_update BEFORE UPDATE ON audit_log
BEGIN SELECT RAISE(ABORT, 'The activity log cannot be changed.'); END;

CREATE TRIGGER audit_log_no_delete BEFORE DELETE ON audit_log
BEGIN SELECT RAISE(ABORT, 'Entries cannot be removed from the activity log.'); END;
