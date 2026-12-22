#!/usr/bin/env python3
"""Release signing: makes throwaway keys with TABTAK-Sign.exe, signs stand-in releases, and checks the signatures with the
separate implementation in tools/release-json.py.   tests/test_sign_tool.py <a TABTAK.exe built as 9.9.9>"""
import hashlib, importlib.util, json, os, shutil, subprocess, sys, tempfile, zipfile

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOOL = os.path.join(HERE, "tools", "sign", "bin", "Release", "net48", "TABTAK-Sign.exe")
spec = importlib.util.spec_from_file_location("release_json", os.path.join(HERE, "tools", "release-json.py"))
rj = importlib.util.module_from_spec(spec); spec.loader.exec_module(rj)
fails = 0


def check(name, ok):
    global fails
    fails += not ok
    print(("PASS  " if ok else "FAIL  ") + name)


def main(exe):
    root = tempfile.mkdtemp(prefix="tabtak-sign-")
    home = os.path.join(root, "keys")
    # Fewer passphrase rounds: Mono is slow at them. One key with the real number is made at the end.
    env = dict(os.environ, TABTAK_SIGN_HOME=home, TABTAK_SIGN_ROUNDS="1000")

    def tool(typed, *args, e=env):
        p = subprocess.run(([] if os.name == "nt" else ["mono"]) + [TOOL, *args], input="\n".join(typed) + "\n", env=e, capture_output=True, text=True, timeout=300)
        return p.returncode, p.stdout + p.stderr

    P1, P2 = "first throwaway words", "second throwaway words"
    try:
        code, out = tool(["same words every time"] * 4)
        check("the two passphrases must differ, and nothing is made", code != 0 and not os.path.exists(home))
        code, out = tool(["short", P1, "typed wrong the 2nd time", P1, P1, P2, P2])
        pub = open(os.path.join(home, "PUBLIC-KEYS.txt")).read()
        keys = [l.split()[1] for l in pub.splitlines() if l.startswith(("release ", "spare "))]
        locked = open(os.path.join(home, "release-key.txt")).read()
        check("a short or mistyped passphrase is asked again, then two keys are made", code == 0 and "Too short" in out and "not the same" in out and len(keys) == 2 and keys[0] != keys[1])
        check("the key file is locked, and no passphrase is written or shown anywhere", "RSAKeyValue" not in locked and keys[0] not in locked and not any(p in t for p in (P1, P2) for t in (out, locked, pub)))

        rel = os.path.join(root, "release 9.9.9"); os.mkdir(rel)
        zp, lj = os.path.join(rel, "TABTAK-9.9.9-public.zip"), os.path.join(rel, "latest.json")

        def release(version="9.9.9", program=exe, **more):
            with zipfile.ZipFile(zp, "w") as z:
                z.write(program, "TABTAK.exe")
            d = open(zp, "rb").read()
            i = dict(version=version, url="https://github.com/Roborob1234/TABTAK-Public/releases", notes='New: "quotes", a \\ and é.',
                     download="https://github.com/Roborob1234/TABTAK-Public/releases/download/v%s/TABTAK-9.9.9-public.zip" % version, size=len(d), sha256=hashlib.sha256(d).hexdigest())
            i.update(more)
            json.dump(i, open(lj, "w", encoding="utf-8", newline="\n"), indent=2, ensure_ascii=False)

        def info(): return json.load(open(lj, encoding="utf-8"))
        ok = lambda i, k: rj.verify(rj.signed_text(i), i.get("signature", ""), k)

        release(); before = info()
        code, out = tool(["not the passphrase"], rel)
        check("a wrong passphrase signs nothing", code != 0 and "not the passphrase" in out and info() == before)
        code, out = tool([P1], rel)
        i = info(); sig = i.pop("signature", "")
        check("the release is signed and nothing else in latest.json changed", code == 0 and "SIGNED TABTAK 9.9.9" in out and i == before)
        i["signature"] = sig
        check("the signature checks out with the release key only (checked by separate code)", ok(i, keys[0]) and not ok(i, keys[1]))
        check("and not after a change", not any(ok(dict(i, **c), keys[0]) for c in (dict(version="9.9.10"), dict(size=i["size"] + 1), dict(sha256="0" * 64), dict(url="https://example.org/"), dict(notes="x"))))
        code, out = tool([P1], rel)
        check("signing again replaces the signature", code == 0 and open(lj, encoding="utf-8").read().count('"signature"') == 1 and ok(info(), keys[0]))

        for name, setup, why in (
                ("a zip that is not the one in latest.json", lambda: (release(), open(zp, "ab").write(b"x")), "not the file"),
                ("a zip that holds another version", lambda: release(version="9.9.8"), "holds TABTAK 9.9.9"),
                ("a download address outside the project's releases", lambda: release(download="https://example.org/TABTAK-9.9.9-public.zip"), "does not describe"),
                ("a zip whose TABTAK.exe is another program", lambda: release(program=TOOL), "another program")):
            setup(); code, out = tool([P1], rel)
            check(name + " is not signed", code != 0 and why in out and "signature" not in info())

        other = os.path.join(root, "gateway-1.2.0.exe"); open(other, "wb").write(b"gateway")
        code, out = tool([P1], "armatak-dcs-gateway", "1.2.0", other)
        s = json.load(open(other + ".sig.json")) if code == 0 else {}
        text = ("product=armatak-dcs-gateway\nversion=1.2.0\nsize=7\nsha256=%s\n" % hashlib.sha256(b"gateway").hexdigest()).encode()
        check("another program's file is signed beside it, in the documented form", code == 0 and rj.verify(text, s["signature"], keys[0]) and s["product"] == "armatak-dcs-gateway" and s["size"] == 7)
        check("and that signature is not one for TABTAK", bool(s) and not rj.verify(rj.signed_text(s), s["signature"], keys[0]))
        check("that way can't sign as TABTAK, or with a name or version that is not plain", all(tool([P1], *a)[0] != 0 for a in (("tabtak", "9.9.9", other), ("a\nversion 2", "1.0", other), ("gateway", "1.0\nsize 3", other))))

        f = os.path.join(home, "release-key.txt"); l = locked.split("\n"); l[4] = ("B" if l[4][0] == "A" else "A") + l[4][1:]
        open(f, "w").write("\n".join(l)); release(); code, out = tool([P1], rel)
        check("a damaged key file is refused", code != 0 and "damaged" in out)
        os.remove(f); code, out = tool([P1, P1, P2, P2])
        check("a lost key file does not lead to new keys by accident", code != 0 and "USB" in out and not os.path.exists(f))

        shutil.rmtree(home); e = dict(env); del e["TABTAK_SIGN_ROUNDS"]
        code, out = tool([P1, P1, P2, P2], e=e)
        check("keys are locked with 600,000 passphrase rounds", code == 0 and open(f).read().split("\n")[1] == "600000")
        release(); code, out = tool([P1], rel, e=e)
        check("a key that TABTAK does not know signs nothing", code != 0 and "does not know this key" in out and "signature" not in info())
    finally:
        shutil.rmtree(root, ignore_errors=True)
    return 1 if fails else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1]))
