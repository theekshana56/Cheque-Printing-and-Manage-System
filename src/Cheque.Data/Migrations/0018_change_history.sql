-- Change history, kept by the database itself.
-- Every change to payees, bank accounts, cheque books, cheque layouts, planned payments, settings and cheques is
-- written here by the database, however the change was made: through the program, or by someone sending database
-- commands to the shared server by hand. Rows are only ever added: nothing can be changed or removed, and on the
-- shared server no PC can add rows itself (only these triggers can). The Admin sees it in Settings > Database viewer.
-- user_name is the person signed in on the shared server, or "(this PC)" when the company is used on one PC.
CREATE TABLE change_log (
  id         INTEGER PRIMARY KEY,
  at         TEXT NOT NULL,
  user_name  TEXT NOT NULL,
  table_name TEXT NOT NULL,
  row_id     TEXT,
  action     TEXT NOT NULL CHECK (action IN ('ADD','CHANGE','REMOVE')),
  details    TEXT
);

CREATE TRIGGER change_log_no_update BEFORE UPDATE ON change_log
BEGIN SELECT RAISE(ABORT, 'The change history cannot be changed.'); END;

CREATE TRIGGER change_log_no_delete BEFORE DELETE ON change_log
BEGIN SELECT RAISE(ABORT, 'Entries cannot be removed from the change history.'); END;

-- payee
CREATE TRIGGER payee_history_add AFTER INSERT ON payee
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'payee', NEW.id, 'ADD', json_object('name', NEW.name, 'contact', NEW.contact, 'notes', NEW.notes, 'active', NEW.is_active));
END;

CREATE TRIGGER payee_history_change AFTER UPDATE ON payee
WHEN NEW.name IS NOT OLD.name OR NEW.contact IS NOT OLD.contact OR NEW.notes IS NOT OLD.notes OR NEW.is_active IS NOT OLD.is_active
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'payee', NEW.id, 'CHANGE', json_object('name', json_array(OLD.name, NEW.name), 'contact', json_array(OLD.contact, NEW.contact), 'notes', json_array(OLD.notes, NEW.notes), 'active', json_array(OLD.is_active, NEW.is_active)));
END;

CREATE TRIGGER payee_history_remove AFTER DELETE ON payee
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'payee', OLD.id, 'REMOVE', json_object('name', OLD.name, 'contact', OLD.contact, 'notes', OLD.notes, 'active', OLD.is_active));
END;

-- bank_account
CREATE TRIGGER bank_account_history_add AFTER INSERT ON bank_account
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'bank_account', NEW.id, 'ADD', json_object('bank', NEW.bank_name, 'branch', NEW.branch, 'account_name', NEW.account_name, 'last4', NEW.account_no_last4, 'active', NEW.is_active));
END;

CREATE TRIGGER bank_account_history_change AFTER UPDATE ON bank_account
WHEN NEW.bank_name IS NOT OLD.bank_name OR NEW.branch IS NOT OLD.branch OR NEW.account_name IS NOT OLD.account_name OR NEW.account_no_last4 IS NOT OLD.account_no_last4 OR NEW.is_active IS NOT OLD.is_active OR NEW.account_no_enc IS NOT OLD.account_no_enc
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'bank_account', NEW.id, 'CHANGE', json_object('bank', json_array(OLD.bank_name, NEW.bank_name), 'branch', json_array(OLD.branch, NEW.branch), 'account_name', json_array(OLD.account_name, NEW.account_name), 'last4', json_array(OLD.account_no_last4, NEW.account_no_last4), 'active', json_array(OLD.is_active, NEW.is_active), 'account_number_changed', NEW.account_no_enc IS NOT OLD.account_no_enc));
END;

CREATE TRIGGER bank_account_history_remove AFTER DELETE ON bank_account
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'bank_account', OLD.id, 'REMOVE', json_object('bank', OLD.bank_name, 'branch', OLD.branch, 'account_name', OLD.account_name, 'last4', OLD.account_no_last4, 'active', OLD.is_active));
END;

-- cheque_book
CREATE TRIGGER cheque_book_history_add AFTER INSERT ON cheque_book
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque_book', NEW.id, 'ADD', json_object('bank_account', NEW.bank_account_id, 'first', NEW.first_number, 'last', NEW.last_number, 'start', NEW.start_number, 'active', NEW.is_active, 'shift_x_mm', NEW.shift_x_mm, 'shift_y_mm', NEW.shift_y_mm));
END;

CREATE TRIGGER cheque_book_history_change AFTER UPDATE ON cheque_book
WHEN NEW.bank_account_id IS NOT OLD.bank_account_id OR NEW.first_number IS NOT OLD.first_number OR NEW.last_number IS NOT OLD.last_number OR NEW.start_number IS NOT OLD.start_number OR NEW.is_active IS NOT OLD.is_active OR NEW.shift_x_mm IS NOT OLD.shift_x_mm OR NEW.shift_y_mm IS NOT OLD.shift_y_mm
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque_book', NEW.id, 'CHANGE', json_object('bank_account', json_array(OLD.bank_account_id, NEW.bank_account_id), 'first', json_array(OLD.first_number, NEW.first_number), 'last', json_array(OLD.last_number, NEW.last_number), 'start', json_array(OLD.start_number, NEW.start_number), 'active', json_array(OLD.is_active, NEW.is_active), 'shift_x_mm', json_array(OLD.shift_x_mm, NEW.shift_x_mm), 'shift_y_mm', json_array(OLD.shift_y_mm, NEW.shift_y_mm)));
END;

CREATE TRIGGER cheque_book_history_remove AFTER DELETE ON cheque_book
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque_book', OLD.id, 'REMOVE', json_object('bank_account', OLD.bank_account_id, 'first', OLD.first_number, 'last', OLD.last_number, 'start', OLD.start_number, 'active', OLD.is_active, 'shift_x_mm', OLD.shift_x_mm, 'shift_y_mm', OLD.shift_y_mm));
END;

-- cheque_template
CREATE TRIGGER cheque_template_history_add AFTER INSERT ON cheque_template
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque_template', NEW.id, 'ADD', json_object('bank_account', NEW.bank_account_id, 'width_mm', NEW.width_mm, 'height_mm', NEW.height_mm, 'offset_x_mm', NEW.offset_x_mm, 'offset_y_mm', NEW.offset_y_mm));
END;

CREATE TRIGGER cheque_template_history_change AFTER UPDATE ON cheque_template
WHEN NEW.bank_account_id IS NOT OLD.bank_account_id OR NEW.width_mm IS NOT OLD.width_mm OR NEW.height_mm IS NOT OLD.height_mm OR NEW.offset_x_mm IS NOT OLD.offset_x_mm OR NEW.offset_y_mm IS NOT OLD.offset_y_mm OR NEW.layout_json IS NOT OLD.layout_json
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque_template', NEW.id, 'CHANGE', json_object('bank_account', json_array(OLD.bank_account_id, NEW.bank_account_id), 'width_mm', json_array(OLD.width_mm, NEW.width_mm), 'height_mm', json_array(OLD.height_mm, NEW.height_mm), 'offset_x_mm', json_array(OLD.offset_x_mm, NEW.offset_x_mm), 'offset_y_mm', json_array(OLD.offset_y_mm, NEW.offset_y_mm), 'layout_changed', NEW.layout_json IS NOT OLD.layout_json));
END;

CREATE TRIGGER cheque_template_history_remove AFTER DELETE ON cheque_template
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque_template', OLD.id, 'REMOVE', json_object('bank_account', OLD.bank_account_id, 'width_mm', OLD.width_mm, 'height_mm', OLD.height_mm, 'offset_x_mm', OLD.offset_x_mm, 'offset_y_mm', OLD.offset_y_mm));
END;

-- planned_payment
CREATE TRIGGER planned_payment_history_add AFTER INSERT ON planned_payment
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'planned_payment', NEW.id, 'ADD', json_object('payee', NEW.payee_id, 'bank_account', NEW.bank_account_id, 'amount_cents', NEW.amount_cents, 'first_date', NEW.first_date, 'repeat', NEW.repeat, 'end_date', NEW.end_date, 'active', NEW.is_active));
END;

CREATE TRIGGER planned_payment_history_change AFTER UPDATE ON planned_payment
WHEN NEW.payee_id IS NOT OLD.payee_id OR NEW.bank_account_id IS NOT OLD.bank_account_id OR NEW.amount_cents IS NOT OLD.amount_cents OR NEW.first_date IS NOT OLD.first_date OR NEW.repeat IS NOT OLD.repeat OR NEW.end_date IS NOT OLD.end_date OR NEW.is_active IS NOT OLD.is_active
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'planned_payment', NEW.id, 'CHANGE', json_object('payee', json_array(OLD.payee_id, NEW.payee_id), 'bank_account', json_array(OLD.bank_account_id, NEW.bank_account_id), 'amount_cents', json_array(OLD.amount_cents, NEW.amount_cents), 'first_date', json_array(OLD.first_date, NEW.first_date), 'repeat', json_array(OLD.repeat, NEW.repeat), 'end_date', json_array(OLD.end_date, NEW.end_date), 'active', json_array(OLD.is_active, NEW.is_active)));
END;

CREATE TRIGGER planned_payment_history_remove AFTER DELETE ON planned_payment
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'planned_payment', OLD.id, 'REMOVE', json_object('payee', OLD.payee_id, 'bank_account', OLD.bank_account_id, 'amount_cents', OLD.amount_cents, 'first_date', OLD.first_date, 'repeat', OLD.repeat, 'end_date', OLD.end_date, 'active', OLD.is_active));
END;

-- cheque
CREATE TRIGGER cheque_history_add AFTER INSERT ON cheque
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque', NEW.id, 'ADD', json_object('book', NEW.cheque_book_id, 'number', NEW.cheque_number, 'payee', NEW.payee_id, 'amount_cents', NEW.amount_cents, 'date', NEW.cheque_date, 'status', NEW.status));
END;

CREATE TRIGGER cheque_history_change AFTER UPDATE ON cheque
WHEN NEW.cheque_book_id IS NOT OLD.cheque_book_id OR NEW.cheque_number IS NOT OLD.cheque_number OR NEW.payee_id IS NOT OLD.payee_id OR NEW.amount_cents IS NOT OLD.amount_cents OR NEW.cheque_date IS NOT OLD.cheque_date OR NEW.status IS NOT OLD.status
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'cheque', NEW.id, 'CHANGE', json_object('book', json_array(OLD.cheque_book_id, NEW.cheque_book_id), 'number', json_array(OLD.cheque_number, NEW.cheque_number), 'payee', json_array(OLD.payee_id, NEW.payee_id), 'amount_cents', json_array(OLD.amount_cents, NEW.amount_cents), 'date', json_array(OLD.cheque_date, NEW.cheque_date), 'status', json_array(OLD.status, NEW.status)));
END;

-- settings
CREATE TRIGGER app_setting_history_add AFTER INSERT ON app_setting
WHEN NEW.setting_key NOT LIKE 'find_searches:%' AND NEW.setting_key NOT IN ('auto_backup_close_count', 'email.ms_cache')
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'app_setting', NEW.setting_key, 'ADD', json_object('value', CASE WHEN NEW.setting_key = 'email.smtp_password' THEN '(hidden)' ELSE NEW.setting_value END));
END;

CREATE TRIGGER app_setting_history_change AFTER UPDATE ON app_setting
WHEN NEW.setting_value IS NOT OLD.setting_value AND NEW.setting_key NOT LIKE 'find_searches:%' AND NEW.setting_key NOT IN ('auto_backup_close_count', 'email.ms_cache')
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'app_setting', NEW.setting_key, 'CHANGE', json_object('value', json_array(CASE WHEN OLD.setting_key = 'email.smtp_password' THEN '(hidden)' ELSE OLD.setting_value END, CASE WHEN NEW.setting_key = 'email.smtp_password' THEN '(hidden)' ELSE NEW.setting_value END)));
END;

CREATE TRIGGER app_setting_history_remove AFTER DELETE ON app_setting
WHEN OLD.setting_key NOT LIKE 'find_searches:%' AND OLD.setting_key NOT IN ('auto_backup_close_count', 'email.ms_cache')
BEGIN
  INSERT INTO change_log (at, user_name, table_name, row_id, action, details)
  VALUES (strftime('%Y-%m-%dT%H:%M:%fZ','now'), COALESCE(app_session_user(), '(this PC)'), 'app_setting', OLD.setting_key, 'REMOVE', json_object('value', CASE WHEN OLD.setting_key = 'email.smtp_password' THEN '(hidden)' ELSE OLD.setting_value END));
END;

-- ===== On the shared server: Admin-only settings =====
-- The screens already hide these from accountants. Here the database itself refuses the change, so it cannot be
-- made by sending commands to the server by hand either. On one PC app_session_role() is empty: nothing changes.

CREATE TRIGGER app_setting_admin_only_add BEFORE INSERT ON app_setting
WHEN app_session_role() IS NOT NULL AND app_session_role() <> 'admin' AND (NEW.setting_key IN ('work_start', 'work_end', 'work_days', 'large_amount_cents', 'voids_per_day', 'update_address', 'excel_page_setup', 'auto_backup_on', 'auto_backup_when', 'auto_backup_folder', 'auto_backup_copy_folder', 'auto_backup_keep') OR (NEW.setting_key LIKE 'email.%' AND NEW.setting_key <> 'email.ms_cache'))
BEGIN SELECT RAISE(ABORT, 'Only the Admin can change this setting.'); END;

CREATE TRIGGER app_setting_admin_only_change BEFORE UPDATE ON app_setting
WHEN app_session_role() IS NOT NULL AND app_session_role() <> 'admin' AND ((OLD.setting_key IN ('work_start', 'work_end', 'work_days', 'large_amount_cents', 'voids_per_day', 'update_address', 'excel_page_setup', 'auto_backup_on', 'auto_backup_when', 'auto_backup_folder', 'auto_backup_copy_folder', 'auto_backup_keep') OR (OLD.setting_key LIKE 'email.%' AND OLD.setting_key <> 'email.ms_cache')) OR (NEW.setting_key IN ('work_start', 'work_end', 'work_days', 'large_amount_cents', 'voids_per_day', 'update_address', 'excel_page_setup', 'auto_backup_on', 'auto_backup_when', 'auto_backup_folder', 'auto_backup_copy_folder', 'auto_backup_keep') OR (NEW.setting_key LIKE 'email.%' AND NEW.setting_key <> 'email.ms_cache')))
BEGIN SELECT RAISE(ABORT, 'Only the Admin can change this setting.'); END;

CREATE TRIGGER app_setting_admin_only_remove BEFORE DELETE ON app_setting
WHEN app_session_role() IS NOT NULL AND app_session_role() <> 'admin' AND (OLD.setting_key IN ('work_start', 'work_end', 'work_days', 'large_amount_cents', 'voids_per_day', 'update_address', 'excel_page_setup', 'auto_backup_on', 'auto_backup_when', 'auto_backup_folder', 'auto_backup_copy_folder', 'auto_backup_keep') OR (OLD.setting_key LIKE 'email.%' AND OLD.setting_key <> 'email.ms_cache'))
BEGIN SELECT RAISE(ABORT, 'Only the Admin can change this setting.'); END;

-- Everyone may change their own profile; only the Admin may change someone else's
CREATE TRIGGER user_profile_own_add BEFORE INSERT ON user_profile
WHEN app_session_role() IS NOT NULL AND app_session_role() <> 'admin' AND NEW.user_name IS NOT app_session_user()
BEGIN SELECT RAISE(ABORT, 'You can only change your own profile.'); END;

CREATE TRIGGER user_profile_own_change BEFORE UPDATE ON user_profile
WHEN app_session_role() IS NOT NULL AND app_session_role() <> 'admin' AND (OLD.user_name IS NOT app_session_user() OR NEW.user_name IS NOT app_session_user())
BEGIN SELECT RAISE(ABORT, 'You can only change your own profile.'); END;

CREATE TRIGGER user_profile_own_remove BEFORE DELETE ON user_profile
WHEN app_session_role() IS NOT NULL AND app_session_role() <> 'admin' AND OLD.user_name IS NOT app_session_user()
BEGIN SELECT RAISE(ABORT, 'You can only change your own profile.'); END;
