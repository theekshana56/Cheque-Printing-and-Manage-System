-- Payments the company knows are coming (rent, suppliers on credit, instalments)
CREATE TABLE planned_payment (
  id              INTEGER PRIMARY KEY,
  payee_id        INTEGER NOT NULL REFERENCES payee(id),
  bank_account_id INTEGER REFERENCES bank_account(id),
  amount_cents    INTEGER NOT NULL CHECK (amount_cents > 0),
  first_date      TEXT NOT NULL,
  repeat          TEXT NOT NULL CHECK (repeat IN ('ONCE','WEEKLY','MONTHLY','YEARLY')),
  end_date        TEXT,
  remind_days     INTEGER NOT NULL DEFAULT 3,
  note            TEXT,
  is_active       INTEGER NOT NULL DEFAULT 1,
  created_by      TEXT NOT NULL,
  created_at      TEXT NOT NULL
);

-- One row for each due date that has been dealt with: a cheque was written for it, or it was skipped
CREATE TABLE planned_payment_done (
  planned_payment_id INTEGER NOT NULL REFERENCES planned_payment(id),
  due_date           TEXT NOT NULL,
  outcome            TEXT NOT NULL CHECK (outcome IN ('WRITTEN','SKIPPED')),
  cheque_id          INTEGER REFERENCES cheque(id),
  note               TEXT,
  done_by            TEXT NOT NULL,
  done_at            TEXT NOT NULL,
  PRIMARY KEY (planned_payment_id, due_date)
);
