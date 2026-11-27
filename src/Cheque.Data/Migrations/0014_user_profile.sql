-- Each person's profile: job title, contact details and a small photo.
-- The photo is made small by the program before it is saved (256 x 256 JPEG, usually 15-30 KB),
-- so a whole office of people adds well under 1 MB to the database.
CREATE TABLE user_profile (
  user_name   TEXT PRIMARY KEY,                -- the sign-in name (the display name is kept in the key file)
  job_title   TEXT,
  email       TEXT,
  phone       TEXT,
  photo       BLOB CHECK (photo IS NULL OR length(photo) <= 262144),
  updated_by  TEXT NOT NULL,
  updated_at  TEXT NOT NULL
);
