-- A note for the records (what the invoice / P.O. was about), separate from the memo that is printed on the cheque
ALTER TABLE cheque ADD COLUMN note TEXT;

DROP TRIGGER cheque_details_not_void;
CREATE TRIGGER cheque_details_not_void BEFORE UPDATE OF invoice_ref, po_number, memo, note ON cheque
WHEN OLD.status = 'VOID' AND (NEW.invoice_ref IS NOT OLD.invoice_ref OR NEW.po_number IS NOT OLD.po_number
                              OR NEW.memo IS NOT OLD.memo OR NEW.note IS NOT OLD.note)
BEGIN SELECT RAISE(ABORT, 'A voided cheque cannot be changed.'); END;

DROP TRIGGER cheque_history_details;
CREATE TRIGGER cheque_history_details AFTER UPDATE OF invoice_ref, po_number, memo, note ON cheque
WHEN NEW.invoice_ref IS NOT OLD.invoice_ref OR NEW.po_number IS NOT OLD.po_number OR NEW.memo IS NOT OLD.memo
     OR NEW.note IS NOT OLD.note
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque', NEW.id, 'CHANGE',
          json_object('invoice', json_array(OLD.invoice_ref, NEW.invoice_ref),
                      'P.O. number', json_array(OLD.po_number, NEW.po_number),
                      'memo', json_array(OLD.memo, NEW.memo),
                      'note', json_array(OLD.note, NEW.note)));
END;
