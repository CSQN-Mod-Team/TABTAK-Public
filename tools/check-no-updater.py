"""Fails when a TABTAK.exe meant to have no updater still holds any of it.
    python3 -I tools/check-no-updater.py <TABTAK.exe>"""
import sys

exe = open(sys.argv[1], "rb").read()
# Names of the updater's types and methods (UTF-8 in the EXE) and its text (UTF-16). The settings.ini key
# UpdateCheck= stays in both editions, so the class of that name is found by its methods.
names = ["SafeDownload", "SafeSource", "UpdateInfo", "Updater", "UpdateSign", "BuildUpdatePage", "InstallUpdate"]
texts = ["latest.json", "raw.githubusercontent.com", "--version-check", "Check for updates", "TABTAK-previous"]
bad = [s for s in names if s.encode() + b"\0" in exe] + [s for s in texts if s.encode("utf-16-le") in exe]
if bad:
    print("FAIL  no-updater EXE still holds: " + ", ".join(bad))
    sys.exit(1)
print("PASS  no-updater EXE holds nothing of the updater")
