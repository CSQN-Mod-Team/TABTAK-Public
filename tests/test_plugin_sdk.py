#!/usr/bin/env python3
"""Checks the SDK's certificate example and the leak check that guards the SDK: python tests/test_plugin_sdk.py [folder]

Every key here is made on the spot. A second set stands in for a unit's real keys, and is planted in copies of the SDK in
different ways: each has to be caught. With [folder], a ready plugin is left there for the feature checks.
Prints PASS/FAIL lines like tests/test_map_tools.py; exit 1 when anything failed.
"""
import base64, contextlib, importlib.util, io, json, os, re, shutil, subprocess, sys, tempfile, zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
EX = os.path.join(ROOT, "sdk", "examples", "certs-and-maps")
CHECK = os.path.join(ROOT, "tools", "sdk", "check_no_secrets.py")
FAILS = 0


def ok(what, good, more=""):
    global FAILS
    FAILS += not good
    print(("PASS  " if good else "FAIL  ") + what + ("" if good else "\n      " + str(more).strip().replace("\n", "\n      ")), flush=True)


def module(name, path):
    s = importlib.util.spec_from_file_location(name, path)
    m = importlib.util.module_from_spec(s)
    sys.modules[name] = m
    s.loader.exec_module(m)
    return m


def run(*a):
    r = subprocess.run([sys.executable, "-I"] + list(a), stdout=subprocess.PIPE, stderr=subprocess.STDOUT, universal_newlines=True)
    return r.returncode, r.stdout


def put(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(data if isinstance(data, bytes) else data.encode("utf-8"))


def get(path):
    with open(path, "rb") as f:
        return f.read()


def main():
    certs = module("make_example_certs", os.path.join(EX, "make_example_certs.py"))
    pack = module("pack", os.path.join(EX, "pack.py"))
    with tempfile.TemporaryDirectory() as t, contextlib.redirect_stderr(sys.stdout):
        plugin = os.path.join(t, "example-certs")
        shutil.copytree(os.path.join(EX, "plugin"), plugin, ignore=shutil.ignore_patterns("certs"))

        def stops(folder, why):
            try:
                with contextlib.redirect_stdout(io.StringIO()):
                    pack.pack(folder, os.path.join(t, "no"))
            except SystemExit as e:
                return why in str(e), e
            return False, "it was packed"

        ok("pack.py says to make the example's keys first", *stops(plugin, "make_example_certs"))
        rc, out = run(os.path.join(EX, "make_example_certs.py"), os.path.join(plugin, "certs"))
        ok("the example's keys are made", rc == 0 and sorted(os.listdir(os.path.join(plugin, "certs"))) == ["account.p12", "maps.p12", "tak-ca.cer"], out)
        before = get(os.path.join(plugin, "certs", "account.p12"))
        rc, out = run(os.path.join(EX, "make_example_certs.py"), os.path.join(plugin, "certs"))
        ok("a certificate that is there is never overwritten", rc != 0 and get(os.path.join(plugin, "certs", "account.p12")) == before, out)
        rc, out = run(os.path.join(EX, "pack.py"), plugin, os.path.join(t, "dist"))
        z = os.path.join(t, "dist", "example-certs-1.0.0.zip")
        ok("the example packs for players, and says the zip holds the keys", rc == 0 and "holds the keys" in out and sorted(zipfile.ZipFile(z).namelist()) ==
           ["Plugins/example-certs/" + x for x in ("certs/account.p12", "certs/maps.p12", "certs/tak-ca.cer", "maps/Example_Sat.xml", "plugin.json")], out)

        def variant(name, change):
            d = os.path.join(t, "v-" + name)
            shutil.copytree(plugin, d)
            change(d)
            return d

        def edit(fn):
            def go(d):
                m = json.loads(get(os.path.join(d, "plugin.json")).decode())
                fn(m["provides"])
                put(os.path.join(d, "plugin.json"), json.dumps(m))
            return go
        ok("pack.py stops at a wrong password", *stops(variant("pw", edit(lambda p: p["client_cert"].update(password="nope"))), "does not open"))
        ok("pack.py stops at a path outside the folder", *stops(variant("path", edit(lambda p: p["tak_account"].update(p12="../x.p12"))), "inside the plugin folder"))
        ok("pack.py stops at a map certificate with no servers", *stops(variant("hosts", edit(lambda p: p["client_cert"].update(hosts=[]))), "hosts"))
        ok("pack.py stops at a server written with https://", *stops(variant("url", edit(lambda p: p["client_cert"].update(hosts=["https://maps.example.com"]))), "names only"))
        ok("pack.py stops at a certificate plugin.json doesn't name", *stops(variant("spare", lambda d: shutil.copy(os.path.join(d, "certs", "maps.p12"), os.path.join(d, "admin.p12"))), "doesn't name"))
        ok("pack.py stops at a private key left as text", *stops(variant("key", lambda d: put(os.path.join(d, "notes.txt"), "-----BEGIN PRIVATE KEY-----\nAAAA\n")), "private key"))

        # The SDK as it is built, and a stand-in for a unit's own plugin with its real keys.
        rc, out = run(CHECK, "--source")
        ok("the SDK's source holds no key, certificate, password or server", rc == 0 and "NO SECRETS" in out, out)
        sdk = os.path.join(t, "TABTAK-Plugin-SDK")
        shutil.copytree(os.path.join(ROOT, "sdk"), sdk, ignore=shutil.ignore_patterns("bin", "obj", "dist", "certs", "__pycache__"))
        shutil.copytree(os.path.join(plugin, "certs"), os.path.join(sdk, "examples", "certs-and-maps", "plugin", "certs"))
        unit = os.path.join(t, "unit")
        certs.ORG, certs.PASSWORD = "Stand-in unit", "Correct-Horse-9"
        certs.CA_NAME, certs.PLAYER_NAME, certs.MAPS_NAME = "unit-ca-7", "unit-blue-7", "unit-maps-7"
        with contextlib.redirect_stdout(io.StringIO()):
            certs.make(os.path.join(unit, "certs"))
        put(os.path.join(unit, "plugin.json"), get(os.path.join(EX, "plugin", "plugin.json")).decode()
            .replace("example-only", "Correct-Horse-9").replace("tak.example.com", "tak.unit.test").replace("maps.example.com", "maps.unit.test"))
        rc, out = run(CHECK, sdk, "--not-from", unit)
        ok("the built SDK passes, and shares nothing with the unit's plugin", rc == 0 and "3 key files" in out, out)
        rc, out = run(CHECK, sdk, "--not-from", os.path.join(sdk, "python"))
        ok("a comparison with a folder that has no keys is not taken as clean", rc == 2, out)

        real = get(os.path.join(unit, "certs", "account.p12"))
        ca = get(os.path.join(unit, "certs", "tak-ca.cer"))
        slot = "examples/certs-and-maps/plugin/certs/account.p12"
        inner = io.BytesIO()
        with zipfile.ZipFile(inner, "w", zipfile.ZIP_DEFLATED) as zz:
            zz.writestr("Plugins/unit/certs/tak.p12", real)
        # (what is planted, where, does it have to be caught without knowing the real keys?)
        plants = [
            ("a real key in place of the example's", slot, real, True),
            ("a real key beside the example's", "examples/certs-and-maps/plugin/certs/tak.p12", real, True),
            ("a real key under another name", "python/data.bin", real, True),
            ("a real CA certificate under another name", "csharp/readme.dat", ca, True),
            ("a real key as base64 in a script", "python/extra.py", b'KEY = "' + base64.b64encode(real) + b'"\n', True),
            ("a real certificate as text", "NOTES.md", b"-----BEGIN CERTIFICATE-----\n" + base64.encodebytes(ca) + b"-----END CERTIFICATE-----\n", True),
            ("a zip with a real key inside", "examples/unit.zip", inner.getvalue(), True),
            ("a plugin.json with a real password and servers", "examples/certs-and-maps/plugin/plugin.json", get(os.path.join(unit, "plugin.json")), True),
            ("a real server in a map source", "examples/certs-and-maps/plugin/maps/Unit.xml", "<url>https://maps.unit.test:8448/{$z}.png</url>", True),
            ("a server's IP address in the text", "NOTES.md", "ssh to 203.0.113.7 first\n", True),
            ("an email address", "NOTES.md", "ask someone@unit.test\n", True),
            ("a real server's name in the text", "NOTES.md", "our server is tak.unit.test\n", False),
            ("a real account's name in the text", "NOTES.md", "log in as unit-blue-7\n", False),
            ("a real password in the text", "NOTES.md", "password: Correct-Horse-9\n", False),
            ("a real server's name in a .NET program", "csharp/x.dll", b"MZ\0\0" + "tak.unit.test".encode("utf-16-le") + b"\0\0", False)]
        for what, where, data, always in plants:
            path = os.path.join(sdk, *where.split("/"))
            old = get(path) if os.path.exists(path) else None
            put(path, data)
            rc, out = run(CHECK, sdk, *([] if always else ["--not-from", unit]))
            told = any(l.startswith("FAIL  " + where) for l in out.splitlines())
            ok("caught: " + what, rc == 1 and told and "Correct-Horse" not in out, out)
            if old is None:
                os.remove(path)
            else:
                put(path, old)
        rc, out = run(CHECK, sdk, "--not-from", unit)
        ok("clean again once they are out", rc == 0, out)
        ignored = subprocess.run(["git", "-C", ROOT, "check-ignore", "-q", "sdk/examples/certs-and-maps/plugin/certs/account.p12"]).returncode
        ok("git ignores keys anywhere in sdk/", ignored == 0)

        if len(sys.argv) > 1:
            shutil.copytree(plugin, os.path.abspath(sys.argv[1]), dirs_exist_ok=True)
    return 1 if FAILS else 0


if __name__ == "__main__":
    sys.exit(main())
