-- A payee may now be deleted, but only when no cheque carries the name (checked by the program and by the
-- database's own link from cheque to payee). On the shared server only the Admin may delete one.
CREATE TRIGGER payee_delete_admin_only BEFORE DELETE ON payee
WHEN app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
BEGIN SELECT RAISE(ABORT, 'Only the Admin can delete a payee.'); END;
