-- The first leaf the system may use from a book, when earlier leaves were used before the system (null = the first number)
ALTER TABLE cheque_book ADD COLUMN start_number INTEGER;
