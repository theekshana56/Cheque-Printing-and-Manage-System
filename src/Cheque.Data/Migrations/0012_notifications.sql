-- The notifications list: payment reminders and new versions of the program
CREATE TABLE notification (
  id          INTEGER PRIMARY KEY,
  kind        TEXT NOT NULL CHECK (kind IN ('PAYMENT','UPDATE','SYSTEM')),
  key         TEXT NOT NULL UNIQUE,          -- the same reminder is never added twice
  title       TEXT NOT NULL,
  body        TEXT NOT NULL,
  created_at  TEXT NOT NULL,
  resolved_at TEXT                           -- set when it no longer needs doing (cheque written, update installed)
);

-- Who has read which notification (each person has their own unread count)
CREATE TABLE notification_read (
  notification_id INTEGER NOT NULL REFERENCES notification(id),
  user_name       TEXT NOT NULL,
  read_at         TEXT NOT NULL,
  PRIMARY KEY (notification_id, user_name)
);
