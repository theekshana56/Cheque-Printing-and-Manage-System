CREATE TABLE cheque_template (
  id              INTEGER PRIMARY KEY,
  bank_account_id INTEGER NOT NULL UNIQUE REFERENCES bank_account(id),
  width_mm        REAL NOT NULL,
  height_mm       REAL NOT NULL,
  offset_x_mm     REAL NOT NULL DEFAULT 0,
  offset_y_mm     REAL NOT NULL DEFAULT 0,
  layout_json     TEXT NOT NULL,
  updated_at      TEXT NOT NULL
);