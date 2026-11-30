-- The Admin may delete a draft cheque that was never sent to the printer, so its number (its cheque leaf) is used
-- for the next cheque. Everything else stays as before: printed and void cheques can never be deleted, and a draft
-- that was sent to the printer can only be voided. Deleting is written to the activity log by the program and to the
-- change history by the trigger below.
DROP TRIGGER cheque_no_delete;

CREATE TRIGGER cheque_delete_only_unsent_draft BEFORE DELETE ON cheque
WHEN OLD.status <> 'DRAFT' OR OLD.print_sent_at IS NOT NULL
  OR EXISTS (SELECT 1 FROM cheque_print WHERE cheque_id = OLD.id AND kind <> 'TEST')
BEGIN SELECT RAISE(ABORT, 'Only a draft that was never sent to the printer can be deleted. Void it instead.'); END;

-- On the shared server only the Admin may delete a draft (on one PC app_session_role() is empty)
CREATE TRIGGER cheque_delete_admin_only BEFORE DELETE ON cheque
WHEN app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
BEGIN SELECT RAISE(ABORT, 'Only the Admin can delete a draft cheque.'); END;

-- Print history stays untouchable, except the test prints (on plain paper) of a draft the Admin is deleting
DROP TRIGGER cheque_print_no_delete;

CREATE TRIGGER cheque_print_no_delete BEFORE DELETE ON cheque_print
WHEN OLD.kind <> 'TEST'
  OR (app_session_role() IS NOT NULL AND app_session_role() <> 'admin')
  OR NOT EXISTS (SELECT 1 FROM cheque WHERE id = OLD.cheque_id AND status = 'DRAFT' AND print_sent_at IS NULL)
BEGIN SELECT RAISE(ABORT, 'Print history cannot be deleted.'); END;

-- The change history records a deleted draft
CREATE TRIGGER cheque_history_remove AFTER DELETE ON cheque
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque', OLD.id, 'REMOVE',
          json_object('book', OLD.cheque_book_id, 'number', OLD.cheque_number, 'payee', OLD.payee_id,
                      'amount_cents', OLD.amount_cents, 'date', OLD.cheque_date, 'status', OLD.status));
END;
