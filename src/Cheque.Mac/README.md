# Cheque System for Mac

A separate app, built with Avalonia UI. It uses the same company files and the same
rules, database and security code as the Windows version (Cheque.Core, Cheque.Security, Cheque.Data).

It has its own solution file, `ChequeSystem.Mac.slnx`, so it never affects the Windows build or releases.

## Run it

On a Mac (Apple Silicon) or, while developing, on Windows:

```
dotnet run --project src/Cheque.Mac
```

## Where it keeps its files

- Mac: `~/Library/Application Support/ChequeSystem` (logs, recent company files, notes)
- New company files: `~/Cheque System/Company Files` (not in Documents or Desktop: those are often in iCloud)
- Windows (developing): `%LOCALAPPDATA%\ChequeSystem Mac`

## Phases

1. Done: app shell, open/create company files, new company setup, sign-in, printer test (CUPS)
2. Cheques, payees, bank accounts, cheque books, Find
3. Printing cheques (PDF at exact size through CUPS), alignment, layout designer
4. Calendar, notifications, email, reports, activity log, backups, users, settings
5. Mac as the main PC: server under launchd, Keychain, sharing; opening a company from a main PC
6. Signed and notarised .dmg installer, updates
