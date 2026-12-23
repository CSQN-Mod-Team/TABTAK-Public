# Signing releases

`TABTAK-Sign.exe` makes the release keys and signs releases. Build it with
`dotnet build tools/sign -c Release`. It runs on Windows with nothing to install, and never uses the network.

## Once: make the keys

Start `TABTAK-Sign.exe` on the PC that will sign releases. It asks for two passphrases and makes two keys in
`TABTAK-signing` in your user folder:

| File | What to do with it |
|---|---|
| `release-key.txt` | Signs every release. Keep it on this PC, with a copy on a USB stick. |
| `spare-key.txt` | Only for when the release key is lost or stolen. Move it to the USB stick. |
| `PUBLIC-KEYS.txt` | The public halves. These go into `Trusted` in `src/UpdateSign.cs`. |

Both private files are locked with their passphrase. Never put them, or a passphrase, in a repository, a chat or an
online drive. Keep one copy of the program itself with the keys and use that one: a changed copy could steal the passphrase.

If the release key is lost or stolen, sign the next release with the spare key (rename it to `release-key.txt`), and
in that release replace both keys in `src/UpdateSign.cs`. If both are lost, users must install the next release by hand.

## Each TABTAK release

1. Put the release zip and `latest.json`, filled in by `tools/release-json.py`, in one folder.
2. Drag the folder onto `TABTAK-Sign.exe`, check the version it shows, and type the release key's passphrase.
3. Commit the `latest.json` from that folder. The zip and the notes must not change after this.

## Another program's release

    TABTAK-Sign.exe <product> <version> <file>

This writes `<file>.sig.json`, a small JSON file with `product`, `version`, `size`, `sha256` and `signature`.

## What is signed

UTF-8 text without a byte order mark, every line ended with a single line feed, the last one too:

    product=<name>
    version=<version>
    size=<bytes, decimal>
    sha256=<64 small hex digits>

TABTAK's own releases (`product=tabtak`) have two more lines, `url=<page address>` and `notes=<release notes>`.

The signature is RSA 3072 with SHA-256 and PKCS#1 v1.5 padding (384 bytes), in base64. A public key is given as its
384-byte modulus in base64; the exponent is 65537. In .NET Framework 4.8 and Windows PowerShell 5.1:
`RSACryptoServiceProvider.ImportParameters` and `VerifyData(text, signature, SHA256, Pkcs1)`.

A program that checks a signature must build the text itself, with its own product name written in the code and the size
and SHA-256 of the file it really has, and must refuse a version that isn't newer than its own.
