# Cheque System monitor (C-Range only)

Shows every PC that runs the Cheque System: company, PC, version, when it was last used, whether the main PC's
server runs, problems, and the license status you keep for each one.

Uses a free Supabase project. Do this once (about 10 minutes):

1. **Make the project**
   - Go to https://supabase.com, sign up, and click **New project**.
   - Name: `cheque-monitor`. Region: **Southeast Asia (Singapore)**. Choose a strong database password and keep it safe.

2. **Make the tables**
   - Left menu: **SQL Editor** > **New query**.
   - Paste everything from `supabase.sql` and click **Run**. It should say "Success".

3. **Make your sign-in, and stop strangers signing up (important)**
   - **Authentication > Sign In / Providers**: turn **off** "Allow new users to sign up".
     (If it stays on, anyone who finds the key could make an account and read the monitor.)
   - **Authentication > Users > Add user > Create new user**: your email and a strong password,
     tick "Auto Confirm User". Add one for each C-Range person who may see the monitor.

4. **Copy the two values**
   - **Project Settings > API Keys** (or **Data API**): copy the **Project URL** and the
     **publishable key** (older projects: the **anon public** key). Never use the `service_role` / secret key.

5. **Put them in two places**
   - `src/Cheque.Data/InstallMonitor.cs`: `Url = "..."` and `Key = "..."`
   - `tools/monitor/index.html` (near the bottom): `SUPABASE_URL = "..."` and `SUPABASE_KEY = "..."`

6. **Release** a new version as usual. Each PC appears in the monitor when the program opens on it
   (the main PC also every 30 minutes, even when nobody uses the program on it).

7. **Open the monitor**: double-click `tools/monitor/index.html` and sign in.

## Good to know
- The program can only *send* reports with that key. It cannot read the monitor.
- What is sent is listed in Settings > Program updates on every PC. Tell your customers in your agreement
  that the program reports its version, PC name, sign-in name and problems to C-Range.
- Licenses: see below.
- A free Supabase project is paused after a week with no use. The PCs report every 30 minutes, so it stays awake.

## Licenses
Run `supabase-license.sql` once (SQL Editor > New query > paste > Run), after `supabase.sql`.

- Every main PC, single PC and Mac gets a free trial when it first reports (30 days unless you change
  **License defaults**). PCs connected to a main PC follow the main PC's license.
- Click a device to set its **Trial ends** and **License ends** dates (the buttons add 7/30 days or 1/2 years),
  what happens **when it ends** (read-only, lock, or warning only), and how many days it may work **without internet**.
- **Stop this device now** ends it at once, even with a license.
- A device is recognised by its network card (MAC) addresses: removing and installing the program again does not
  give it a new trial.
- Devices pick up your changes when the program opens, every 30 minutes, or with Settings > License > Check now.
- Give C-Range's own main PC a long license (e.g. 10 years).

## Serial numbers
Run `supabase-serials.sql` once, after `supabase-license.sql`.

- **Serial numbers** tab > **New serial number**: the company, how long (1, 2, 3 or 5 years from activation, or until a
  date) and what happens when it ends. Copy the serial number (e.g. `CRCS-7K2MQ-PX9TA-H4WNE-3RDJC`) and give it to the customer.
- The customer types it in **Settings > License > Activate** on the main PC (or single PC / Mac), or in the
  "license ended" window. It needs the internet once. That device is then licensed; its connected PCs follow it.
- One serial number = one device. **Move** frees it for a new PC; **Revoke** stops it.
- Wrong serial numbers are recorded in the device's history (at most 10 tries an hour).
