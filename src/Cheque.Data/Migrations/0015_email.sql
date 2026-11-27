-- Email: a payee can have an email address (for payment advice)
ALTER TABLE payee ADD COLUMN email TEXT;

-- Emails waiting to be sent, and the ones already sent. Sending happens in the background and is
-- retried when there is no internet, so printing and saving never wait for email.
CREATE TABLE email_outbox (
  id              INTEGER PRIMARY KEY,
  kind            TEXT NOT NULL,
  dedupe_key      TEXT UNIQUE,                 -- the same email is never queued twice (e.g. one advice per cheque)
  to_list         TEXT NOT NULL,               -- addresses separated by ;
  subject         TEXT NOT NULL,
  body_html       TEXT NOT NULL,
  attachment_name TEXT,
  attachment      BLOB,
  status          TEXT NOT NULL DEFAULT 'QUEUED' CHECK (status IN ('QUEUED','SENT','FAILED')),
  attempts        INTEGER NOT NULL DEFAULT 0,
  next_try_at     TEXT NOT NULL,
  last_error      TEXT,
  created_at      TEXT NOT NULL,
  sent_at         TEXT
);
CREATE INDEX ix_email_outbox_due ON email_outbox (status, next_try_at);
