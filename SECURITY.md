# Security

## Supported versions

Only the newest release is supported. TABTAK tells you when a newer one is out (Settings > Help and about > Check for updates…).

## Reporting a problem

Please report security problems privately, not in a public issue:

1. Open the repository's **Security** tab.
2. Choose **Report a vulnerability** and describe what you found and how to reproduce it.

If that button is not there, open an issue that says only "security report, please contact me", without the
details, and wait for a reply.

## What is in scope

- The in-app updater and the update file (`latest.json`).
- Plugin loading and what plugins are allowed to do.
- Handling of data from the network: Cursor-on-Target, NMEA, data packages, map tiles, video streams.
- Storage and use of TAK Server accounts and client certificates.

From 0.9.48 on, TABTAK installs an update only when the update file on this repository's `main` branch is signed with
a release key that is not kept on GitHub (`src/UpdateSign.cs`, `tools/sign/README.md`). The signature covers the
version, size, SHA-256, page address and notes. Releases have no Windows code signature (Authenticode).
