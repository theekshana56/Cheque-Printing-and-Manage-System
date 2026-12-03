-- The Admin may give a cheque another number from the same book (like changing an invoice number in QuickBooks):
-- when writing it, or later while it is a draft that was never sent to the printer. The program checks that the
-- number is in the book and not used yet (and the UNIQUE rule on book and number still stands). On the shared
-- server the database also refuses anyone but the Admin. On one PC app_session_role() is empty: nothing changes.

-- Changing the number of a saved cheque: the Admin only, and only before it was sent to the printer
CREATE TRIGGER cheque_number_change_admin_only BEFORE UPDATE OF cheque_number ON cheque
WHEN NEW.cheque_number <> OLD.cheque_number AND (
     OLD.status <> 'DRAFT' OR OLD.print_sent_at IS NOT NULL
  OR (app_session_role() IS NOT NULL AND app_session_role() <> 'admin'))
BEGIN SELECT RAISE(ABORT, 'Only the Admin can change the number of a draft cheque that was not sent to the printer.'); END;

-- A new draft written by anyone else always gets the book's next free number
CREATE TRIGGER cheque_number_choice_admin_only BEFORE INSERT ON cheque
WHEN NEW.status = 'DRAFT' AND app_session_role() IS NOT NULL AND app_session_role() <> 'admin'
 AND NEW.cheque_number IS NOT (
     SELECT CASE WHEN NOT EXISTS (SELECT 1 FROM cheque f WHERE f.cheque_book_id = b.id
                                    AND f.cheque_number = COALESCE(b.start_number, b.first_number))
                 THEN COALESCE(b.start_number, b.first_number)
                 ELSE (SELECT MIN(f.cheque_number) + 1 FROM cheque f
                       WHERE f.cheque_book_id = b.id
                         AND f.cheque_number >= COALESCE(b.start_number, b.first_number)
                         AND NOT EXISTS (SELECT 1 FROM cheque g WHERE g.cheque_book_id = b.id
                                           AND g.cheque_number = f.cheque_number + 1))
            END
     FROM cheque_book b WHERE b.id = NEW.cheque_book_id)
BEGIN SELECT RAISE(ABORT, 'Only the Admin can choose the cheque number. Use the next number of the book.'); END;
