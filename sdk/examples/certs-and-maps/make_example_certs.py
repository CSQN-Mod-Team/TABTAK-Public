#!/usr/bin/env python3
"""Makes throwaway keys for this example: python make_example_certs.py [folder, default plugin/certs]

Writes account.p12 and tak-ca.cer (the TAK Server account) and maps.p12 (the map server certificate), all with the
password "example-only". They are new every time, are signed by a CA whose key is thrown away, and open nothing.
It never overwrites a file, so it can't replace a real certificate. Needs openssl (on Windows, Git for Windows has it).
"""
import os, shutil, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ORG = "TABTAK SDK EXAMPLE - NOT A REAL KEY"
PASSWORD = "example-only"
CA_NAME, PLAYER_NAME, MAPS_NAME = "example-ca", "example-player", "example-maps"
FILES = ("account.p12", "tak-ca.cer", "maps.p12")


def openssl():
    git = os.path.join(os.environ.get("ProgramFiles", r"C:\Program Files"), "Git")
    for p in (shutil.which("openssl"), os.path.join(git, "usr", "bin", "openssl.exe"), os.path.join(git, "mingw64", "bin", "openssl.exe")):
        if p and os.path.isfile(p):
            return p
    raise SystemExit("openssl was not found: install Git for Windows, or put openssl on the PATH")


def make(out):
    os.makedirs(out, exist_ok=True)
    there = [f for f in FILES if os.path.exists(os.path.join(out, f))]
    if there:
        raise SystemExit("not overwriting " + ", ".join(there) + " in " + out + ": move or delete them first")
    ssl = openssl()
    with tempfile.TemporaryDirectory() as t:
        def path(n): return os.path.join(t, n)

        def write(name, text):
            with open(path(name), "w", encoding="ascii") as f:
                f.write(text)

        def run(*a):
            r = subprocess.run([ssl] + list(a), stdout=subprocess.PIPE, stderr=subprocess.STDOUT, universal_newlines=True)
            if r.returncode:
                raise SystemExit("openssl " + a[0] + " failed:\n" + r.stdout)

        # A small config of our own, so it works the same with any openssl install. The names go in it and not on the
        # command line, which Git Bash would rewrite as paths.
        def config(cn):
            write("req.cnf", "[req]\ndistinguished_name=dn\nprompt=no\nx509_extensions=ca\n[dn]\nO=%s\nCN=%s\n"
                  "[ca]\nbasicConstraints=critical,CA:TRUE\nkeyUsage=critical,keyCertSign,cRLSign\n" % (ORG, cn))
        write("leaf.ext", "basicConstraints=critical,CA:FALSE\nkeyUsage=critical,digitalSignature,keyEncipherment\nextendedKeyUsage=clientAuth\n")
        config(CA_NAME)
        run("req", "-x509", "-newkey", "rsa:2048", "-nodes", "-sha256", "-days", "3650", "-config", path("req.cnf"),
            "-keyout", path("ca.key"), "-out", path("ca.pem"))
        for serial, (cn, name) in enumerate(((PLAYER_NAME, "account.p12"), (MAPS_NAME, "maps.p12")), 2):
            config(cn)
            run("req", "-new", "-newkey", "rsa:2048", "-nodes", "-sha256", "-config", path("req.cnf"), "-keyout", path("k.key"), "-out", path("k.csr"))
            run("x509", "-req", "-in", path("k.csr"), "-CA", path("ca.pem"), "-CAkey", path("ca.key"), "-set_serial", str(serial),
                "-days", "3650", "-sha256", "-extfile", path("leaf.ext"), "-out", path("k.pem"))
            # 3DES/SHA-1 packing: every Windows that runs TABTAK can read it.
            run("pkcs12", "-export", "-inkey", path("k.key"), "-in", path("k.pem"), "-certfile", path("ca.pem"),
                "-passout", "pass:" + PASSWORD, "-certpbe", "PBE-SHA1-3DES", "-keypbe", "PBE-SHA1-3DES", "-macalg", "sha1", "-out", os.path.join(out, name))
        run("x509", "-in", path("ca.pem"), "-outform", "der", "-out", os.path.join(out, "tak-ca.cer"))
    print("made " + ", ".join(FILES) + " in " + out + " (they open nothing)")


if __name__ == "__main__":
    make(os.path.abspath(sys.argv[1]) if len(sys.argv) > 1 else os.path.join(HERE, "plugin", "certs"))
