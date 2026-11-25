-- Bank accounts (the real account number is added encrypted in a later step)
CREATE TABLE bank_account (
  id               INTEGER PRIMARY KEY,
  bank_name        TEXT NOT NULL,
  branch           TEXT,
  account_name     TEXT NOT NULL,
  account_no_last4 TEXT,
  account_no_enc   TEXT,
  is_active        INTEGER NOT NULL DEFAULT 1,
  created_at       TEXT NOT NULL
);

-- A book of cheques, e.g. numbers 000101 to 000150
CREATE TABLE cheque_book (
  id              INTEGER PRIMARY KEY,
  bank_account_id INTEGER NOT NULL REFERENCES bank_account(id),
  first_number    INTEGER NOT NULL,
  last_number     INTEGER NOT NULL,
  is_active       INTEGER NOT NULL DEFAULT 1,
  created_at      TEXT NOT NULL,
  CHECK (last_number >= first_number)
);

-- One row per cheque number that has been used
CREATE TABLE cheque (
  id             INTEGER PRIMARY KEY,
  cheque_book_id INTEGER NOT NULL REFERENCES cheque_book(id),
  cheque_number  INTEGER NOT NULL,
  payee_id       INTEGER REFERENCES payee(id),
  amount_cents   INTEGER,
  cheque_date    TEXT,
  status         TEXT NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT','PRINTED','VOID')),
  void_reason    TEXT,
  void_note      TEXT,
  voided_by      TEXT,
  voided_at      TEXT,
  replaced_by_id INTEGER REFERENCES cheque(id),
  created_by     TEXT NOT NULL,
  created_at     TEXT NOT NULL,
  UNIQUE (cheque_book_id, cheque_number),
  CHECK (status <> 'VOID' OR (void_reason IS NOT NULL AND voided_at IS NOT NULL)),
  CHECK (status <> 'PRINTED' OR (payee_id IS NOT NULL AND amount_cents > 0 AND cheque_date IS NOT NULL))
);

-- Every print attempt, test or real. Rows are only ever added.
CREATE TABLE cheque_print (
  id           INTEGER PRIMARY KEY,
  cheque_id    INTEGER NOT NULL REFERENCES cheque(id),
  kind         TEXT NOT NULL CHECK (kind IN ('TEST','REAL')),
  printed_at   TEXT NOT NULL,
  printed_by   TEXT NOT NULL,
  pc_name      TEXT NOT NULL,
  printer_name TEXT,
  template_id  INTEGER
);

-- ===== Protection rules inside the database =====

CREATE TRIGGER cheque_no_delete BEFORE DELETE ON cheque
BEGIN SELECT RAISE(ABORT, 'Cheques cannot be deleted. Void them instead.'); END;

CREATE TRIGGER cheque_void_is_final BEFORE UPDATE ON cheque
WHEN OLD.status = 'VOID' AND (
     NEW.status <> 'VOID'
  OR NEW.cheque_book_id <> OLD.cheque_book_id
  OR NEW.cheque_number  <> OLD.cheque_number
  OR NEW.payee_id       IS NOT OLD.payee_id
  OR NEW.amount_cents   IS NOT OLD.amount_cents
  OR NEW.cheque_date    IS NOT OLD.cheque_date
  OR NEW.void_reason    IS NOT OLD.void_reason
  OR (OLD.replaced_by_id IS NOT NULL AND NEW.replaced_by_id IS NOT OLD.replaced_by_id))
BEGIN SELECT RAISE(ABORT, 'A voided cheque cannot be changed.'); END;

CREATE TRIGGER cheque_printed_is_frozen BEFORE UPDATE ON cheque
WHEN OLD.status = 'PRINTED' AND (
     NEW.status = 'DRAFT'
  OR NEW.cheque_book_id <> OLD.cheque_book_id
  OR NEW.cheque_number  <> OLD.cheque_number
  OR NEW.payee_id       IS NOT OLD.payee_id
  OR NEW.amount_cents   IS NOT OLD.amount_cents
  OR NEW.cheque_date    IS NOT OLD.cheque_date)
BEGIN SELECT RAISE(ABORT, 'A printed cheque cannot be changed. Void it instead.'); END;

CREATE TRIGGER cheque_print_no_update BEFORE UPDATE ON cheque_print
BEGIN SELECT RAISE(ABORT, 'Print history cannot be edited.'); END;

CREATE TRIGGER cheque_print_no_delete BEFORE DELETE ON cheque_print
BEGIN SELECT RAISE(ABORT, 'Print history cannot be deleted.'); END;