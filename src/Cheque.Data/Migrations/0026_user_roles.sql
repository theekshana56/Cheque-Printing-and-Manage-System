-- User roles (like QuickBooks): what each person other than the Admin may do. The Admin always can do everything
-- and is the only one who manages roles. A user with no role keeps the "Accountant" role: what an accountant could
-- always do, so nothing changes until the Admin chooses otherwise.
CREATE TABLE user_role (
  id               INTEGER PRIMARY KEY,
  name             TEXT NOT NULL UNIQUE COLLATE NOCASE,
  description      TEXT,
  permissions      TEXT NOT NULL DEFAULT '',      -- e.g. 'cheques.write,cheques.print'
  max_amount_cents INTEGER,                       -- the largest cheque the role may write; NULL = no limit
  is_builtin       INTEGER NOT NULL DEFAULT 0,
  created_at       TEXT NOT NULL,
  updated_at       TEXT
);

-- Which role each user has (users without a row have the Accountant role)
CREATE TABLE user_role_member (
  user_name TEXT PRIMARY KEY COLLATE NOCASE,
  role_id   INTEGER NOT NULL REFERENCES user_role(id)
);

INSERT INTO user_role (name, description, permissions, is_builtin, created_at) VALUES
  ('Accountant', 'Everything an accountant could always do: write, print and void cheques, payees, bank accounts, calendar and backups.',
   'cheques.write,cheques.print,cheques.reprint,cheques.void,cheques.files,payees.edit,banks.edit,banks.layout,calendar.edit,backup.make', 1, strftime('%Y-%m-%dT%H:%M:%fZ','now')),
  ('Cheque writer', 'Writes cheques and keeps payees and planned payments up to date. Cannot print or void.',
   'cheques.write,cheques.files,payees.edit,calendar.edit', 1, strftime('%Y-%m-%dT%H:%M:%fZ','now')),
  ('Cheque printer', 'Prints the cheques others wrote. Cannot write or change them.',
   'cheques.print,cheques.reprint,cheques.files', 1, strftime('%Y-%m-%dT%H:%M:%fZ','now')),
  ('Approver', 'Approves large cheques and can see the reports. Cannot write or print.',
   'cheques.approve,cheques.files,reports.view', 1, strftime('%Y-%m-%dT%H:%M:%fZ','now')),
  ('Bank clerk', 'Marks cheques cleared or returned and imports bank statements.',
   'bank.status,cheques.files,reports.view', 1, strftime('%Y-%m-%dT%H:%M:%fZ','now')),
  ('Viewer', 'Can look at cheques, reports and the activity log, but change nothing (for example an auditor).',
   'reports.view,activity.view', 1, strftime('%Y-%m-%dT%H:%M:%fZ','now'));

-- On the shared server only the Admin may change roles or who has which role
CREATE TRIGGER user_role_admin_insert BEFORE INSERT ON user_role
WHEN app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
BEGIN SELECT RAISE(ABORT, 'Only the Admin can manage user roles.'); END;
CREATE TRIGGER user_role_admin_update BEFORE UPDATE ON user_role
WHEN app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
BEGIN SELECT RAISE(ABORT, 'Only the Admin can manage user roles.'); END;
CREATE TRIGGER user_role_admin_delete BEFORE DELETE ON user_role
WHEN (app_session_role() IS NOT NULL AND app_session_role() <> 'admin') OR OLD.is_builtin = 1
  OR EXISTS (SELECT 1 FROM user_role_member WHERE role_id = OLD.id)
BEGIN SELECT RAISE(ABORT, 'Only the Admin can delete a role, and only a role of their own that nobody has.'); END;
CREATE TRIGGER user_role_member_admin_insert BEFORE INSERT ON user_role_member
WHEN app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
BEGIN SELECT RAISE(ABORT, 'Only the Admin can give users their roles.'); END;
CREATE TRIGGER user_role_member_admin_update BEFORE UPDATE ON user_role_member
WHEN app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
BEGIN SELECT RAISE(ABORT, 'Only the Admin can give users their roles.'); END;
CREATE TRIGGER user_role_member_admin_delete BEFORE DELETE ON user_role_member
WHEN app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
BEGIN SELECT RAISE(ABORT, 'Only the Admin can give users their roles.'); END;

-- Approving large cheques: the Admin, or someone whose role allows it, and never the person who wrote the cheque
DROP TRIGGER cheque_approve_admin_only;
CREATE TRIGGER cheque_approve_admin_only BEFORE UPDATE OF approved_at ON cheque
WHEN NEW.approved_at IS NOT NULL AND OLD.approved_at IS NULL
  AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
  AND (OLD.created_by = app_session_user()
       OR NOT EXISTS (SELECT 1 FROM user_role_member m JOIN user_role r ON r.id = m.role_id
                      WHERE m.user_name = app_session_user()
                        AND (',' || r.permissions || ',') LIKE '%,cheques.approve,%'))
BEGIN SELECT RAISE(ABORT, 'Only the Admin, or someone whose role allows approving, can approve a cheque (and not one they wrote).'); END;

-- On the shared server the database also holds each person to their role when writing a draft cheque:
-- the role must allow writing cheques, and the amount must be within the role's limit
CREATE TRIGGER cheque_role_insert BEFORE INSERT ON cheque
WHEN NEW.status = 'DRAFT' AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
 AND EXISTS (SELECT 1 FROM user_role_member m JOIN user_role r ON r.id = m.role_id
             WHERE m.user_name = app_session_user()
               AND ((',' || r.permissions || ',') NOT LIKE '%,cheques.write,%'
                    OR (r.max_amount_cents IS NOT NULL AND NEW.amount_cents > r.max_amount_cents)))
BEGIN SELECT RAISE(ABORT, 'Your role does not allow writing this cheque. Ask the Admin.'); END;

CREATE TRIGGER cheque_role_update BEFORE UPDATE OF payee_id, amount_cents, cheque_date ON cheque
WHEN OLD.status = 'DRAFT' AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
 AND (NEW.payee_id IS NOT OLD.payee_id OR NEW.amount_cents IS NOT OLD.amount_cents OR NEW.cheque_date IS NOT OLD.cheque_date)
 AND EXISTS (SELECT 1 FROM user_role_member m JOIN user_role r ON r.id = m.role_id
             WHERE m.user_name = app_session_user()
               AND ((',' || r.permissions || ',') NOT LIKE '%,cheques.write,%'
                    OR (r.max_amount_cents IS NOT NULL AND NEW.amount_cents > r.max_amount_cents)))
BEGIN SELECT RAISE(ABORT, 'Your role does not allow changing this cheque. Ask the Admin.'); END;
