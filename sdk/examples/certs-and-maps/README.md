# Example: certificates for a TAK Server and for map imagery

A plugin with no program. It hands TABTAK two certificates while it is on:

| In `plugin.json` | What TABTAK does with it |
|---|---|
| `tak_account` | connects to your TAK Server with this account, when Arma hands out none and the player typed none |
| `client_cert` | shows this certificate to the map servers in `hosts`, and to no other server, so they can keep their imagery for your players only |
| `map_sources` | lists the maps in `plugin/maps` under Maps |

**The keys here are not real.** `account.p12`, `maps.p12` and `tak-ca.cer` are made fresh for the example, belong to "TABTAK SDK EXAMPLE - NOT A REAL KEY" and open nothing. `tak.example.com` and `maps.example.com` are reserved names with no server behind them. So the example turns on in TABTAK and shows its page, but it doesn't connect and its map stays empty.

## Try it

1. Working from the source? Run `python make_example_certs.py` first: the source has no keys in it, on purpose. In the SDK zip they are already there.
2. Copy the `plugin` folder to `Plugins\example-certs` beside `TABTAK.exe` (0.9.39 or later).
3. **Settings > Plugins > Reload plugins**, tap **Example certificates**, read what it provides, then **Turn on**.
4. Turn it off again when you have seen it: while it is on, TABTAK keeps trying the example TAK Server.

## Make it yours

Copy the whole example out of the SDK first, to a folder that isn't in a public repository. Then, in `plugin`:

1. Change `id`, `name`, `author` and `description`.
2. Delete the three files in `certs`.
3. **TAK Server account.** Put in the account's `.p12` and the server's CA certificate (`.cer`, certificate only). Set `password`, `host`, the ports and `role`. Use an ordinary user account made for this plugin: never an admin account, the server's own certificate or your personal one.
4. **Map server certificate.** Put in a client certificate that your map server trusts, set its `password`, and list the server in `hosts` (names only: no `https://`, no port). Use a different certificate from the TAK account, so you can replace one without the other.
5. Put your map source XMLs in `maps`. They must use `https`, or the certificate isn't sent.
6. Leave out what you don't need: `tak_account` and `client_cert` each work alone.
7. Run `python pack.py`. It checks the folder, tries the passwords and writes `dist\<id>-<version>.zip`, which players unzip beside `TABTAK.exe`.

If TABTAK says a certificate can't be read although the password is right, pack it again the way older Windows versions read:

```
openssl pkcs12 -in new.p12 -nodes -out all.pem
openssl pkcs12 -export -in all.pem -certpbe PBE-SHA1-3DES -keypbe PBE-SHA1-3DES -macalg sha1 -out account.p12
```

Then delete `all.pem`: it holds the key with no password.

## A map server that asks for the certificate

With nginx, for the CA that signed your `maps.p12`:

```
ssl_client_certificate /etc/nginx/maps-ca.pem;
ssl_verify_client      on;
```

## Keep the keys safe

* **Anyone who has the plugin folder has the keys.** The password is in `plugin.json`, so it protects nothing by itself. Give the zip only to people who may use it, and tell them not to pass it on.
* Never commit your certificates or your filled-in `plugin.json` to a public repository, and don't attach them to a bug report. If it happens, replace the certificate: deleting the file isn't enough.
* Give the account only the TAK Server groups the players need.
* Keep the CA's private key and the server's key off players' PCs. `pack.py` stops if it finds a key in the folder that `plugin.json` doesn't name.
* When someone leaves or a zip gets out, revoke the certificate on the server, put in a new one, raise `version` and give out the new zip. Players press **Turn on** again.
