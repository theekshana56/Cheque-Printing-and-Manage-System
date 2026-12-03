-- What each cheque pays for: the invoice or bill number and a memo (for the records, never printed on the cheque),
-- and the scanned invoice, quotation or bill attached to it. Attachments live inside the encrypted database,
-- so they are in every backup and are as safe as the cheques themselves.
ALTER TABLE cheque ADD COLUMN invoice_ref TEXT;
ALTER TABLE cheque ADD COLUMN memo TEXT;
CREATE INDEX cheque_invoice_ref ON cheque (invoice_ref);

CREATE TABLE cheque_attachment (
  id          INTEGER PRIMARY KEY,
  cheque_id   INTEGER NOT NULL REFERENCES cheque(id),
  file_name   TEXT NOT NULL,
  size_bytes  INTEGER NOT NULL,
  content     BLOB NOT NULL,
  added_by    TEXT NOT NULL,
  added_at    TEXT NOT NULL
);
CREATE INDEX cheque_attachment_cheque ON cheque_attachment (cheque_id);

-- A void cheque keeps the details and files it had: nothing is added or changed any more
CREATE TRIGGER cheque_details_not_void BEFORE UPDATE OF invoice_ref, memo ON cheque
WHEN OLD.status = 'VOID' AND (NEW.invoice_ref IS NOT OLD.invoice_ref OR NEW.memo IS NOT OLD.memo)
BEGIN SELECT RAISE(ABORT, 'A voided cheque cannot be changed.'); END;

CREATE TRIGGER cheque_attachment_not_void BEFORE INSERT ON cheque_attachment
WHEN EXISTS (SELECT 1 FROM cheque WHERE id = NEW.cheque_id AND status = 'VOID')
BEGIN SELECT RAISE(ABORT, 'A file cannot be attached to a voided cheque.'); END;

-- An attached file is never changed. It can be removed only while its cheque is still an unsent draft:
-- once the cheque has gone to the printer, its papers stay with it for the auditors.
CREATE TRIGGER cheque_attachment_no_update BEFORE UPDATE ON cheque_attachment
BEGIN SELECT RAISE(ABORT, 'An attached file cannot be changed. Remove it and attach the right one.'); END;

CREATE TRIGGER cheque_attachment_remove_draft_only BEFORE DELETE ON cheque_attachment
WHEN EXISTS (SELECT 1 FROM cheque WHERE id = OLD.cheque_id AND (status <> 'DRAFT' OR print_sent_at IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'A file attached to a printed or void cheque cannot be removed.'); END;

-- The change history records the details and every file added or removed
CREATE TRIGGER cheque_history_details AFTER UPDATE OF invoice_ref, memo ON cheque
WHEN NEW.invoice_ref IS NOT OLD.invoice_ref OR NEW.memo IS NOT OLD.memo
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque', NEW.id, 'CHANGE',
          json_object('invoice', json_array(OLD.invoice_ref, NEW.invoice_ref), 'memo', json_array(OLD.memo, NEW.memo)));
END;

CREATE TRIGGER cheque_attachment_history_add AFTER INSERT ON cheque_attachment
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque_attachment', NEW.id, 'ADD',
          json_object('cheque_id', NEW.cheque_id, 'file', NEW.file_name, 'bytes', NEW.size_bytes));
END;

CREATE TRIGGER cheque_attachment_history_remove AFTER DELETE ON cheque_attachment
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque_attachment', OLD.id, 'REMOVE',
          json_object('cheque_id', OLD.cheque_id, 'file', OLD.file_name, 'bytes', OLD.size_bytes));
END;
