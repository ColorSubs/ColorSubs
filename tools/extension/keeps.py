# Does Firefox keep the signed extension? Does what a person does, in a real Firefox with an empty profile of its own:
# opens the file, clicks Add, closes Firefox, and opens it again.
# python tools/extension/keeps.py <empty folder> <the .xpi>
import json, os, shutil, socket, subprocess, sys, time

FIREFOX = r"C:\Program Files\Mozilla Firefox\firefox.exe"
TMP = os.path.abspath(sys.argv[1]); shutil.rmtree(TMP, ignore_errors=True); profile = os.path.join(TMP, "profile"); os.makedirs(profile)
xpi = os.path.join(TMP, "ColorSubs for Firefox.xpi"); shutil.copy(sys.argv[2], xpi)
probe = socket.socket(); probe.bind(("127.0.0.1", 0)); PORT = probe.getsockname()[1]; probe.close()
open(os.path.join(profile, "user.js"), "w").write("\n".join('user_pref("%s", %s);' % p for p in (("marionette.port", PORT), ("browser.shell.checkDefaultBrowser", "false"), ("datareporting.policy.dataSubmissionEnabled", "false"), ("app.update.disabledForTesting", "true"), ("intl.locale.requested", '"en-US"'))))
passed = failed = 0


def check(name, ok, more=""):
    global passed, failed
    if ok: passed += 1
    else: failed += 1; print("FAIL ", name, str(more)[-500:])


class Fox:
    def __init__(self, *open_):
        self.p = subprocess.Popen([FIREFOX, "-headless", "-no-remote", "-profile", profile, "-marionette", *open_], env=dict(os.environ, MOZ_REMOTE_ALLOW_SYSTEM_ACCESS="1"), stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        for _ in range(300):
            try: self.s = socket.create_connection(("127.0.0.1", PORT)); break
            except OSError: time.sleep(0.1)
        self.s.settimeout(60); self.n = 0; self._read()
        self.call("WebDriver:NewSession"); self.call("Marionette:SetContext", value="chrome")

    def _read(self):
        n = b""
        while True:
            c = self.s.recv(1)
            if c == b":": break
            n += c
        b = b""
        while len(b) < int(n): b += self.s.recv(int(n) - len(b))
        return json.loads(b.decode())

    def call(self, name, **what):
        self.n += 1; b = json.dumps([0, self.n, name, what]).encode(); self.s.sendall(str(len(b)).encode() + b":" + b)
        r = self._read()
        if r[2]: raise RuntimeError(name + ": " + r[2]["message"])
        return r[3]

    def js(self, code): return self.call("WebDriver:ExecuteScript", script=code, args=[])["value"]

    def close(self):
        try: self.call("Marionette:Quit", flags=["eAttemptQuit"])
        except (OSError, RuntimeError, ValueError): pass
        self.p.wait(30)


ASK = "const w=Services.wm.getMostRecentWindow('navigator:browser'); const n=w.document.querySelector('#notification-popup popupnotification'); return n? n.id+' | '+n.textContent.replace(/\\s+/g,' ')+' | '+(n.button?n.button.label:'') : ''"
fox = Fox(xpi)
try:
    said = ""
    for _ in range(100):
        said = fox.js(ASK)
        if said: break
        time.sleep(0.2)
    print("Firefox asks:", said[:400])
    check("it asks if ColorSubs may be added", "addon-webext-permissions" in said and "ColorSubs" in said, said)
    check("and doesn't warn that it isn't verified", "unverified" not in said.lower() and "could not be verified" not in said.lower(), said)
    fox.js("Services.wm.getMostRecentWindow('navigator:browser').document.querySelector('#notification-popup popupnotification').button.click()")
    time.sleep(4)
finally: fox.close()


def mine():
    f = os.path.join(profile, "extensions.json")
    a = [x for x in json.load(open(f, encoding="utf-8"))["addons"] if x["id"] == "uploader@colorsubs.app"] if os.path.exists(f) else []
    return a[0] if a else {}


FIND = "const p=Services.wm.getMostRecentWindow('navigator:browser').WebExtensionPolicy||WebExtensionPolicy; const e=p.getByID('uploader@colorsubs.app'); return e? [e.active,e.extension.version,!!e.extension.temporarilyInstalled].join(' ') : 'gone'"
for again in (1, 2):
    fox = Fox("about:blank")
    try:
        time.sleep(3); now = fox.js(FIND)
        check("it is still there after closing Firefox %d time(s)" % again, now.startswith("true ") and now.endswith(" false"), now)
    finally: fox.close()
m = mine()
check("Mozilla's signature counts", m.get("signedState") == 2 and m.get("active") is True and m.get("location") == "app-profile", {k: m.get(k) for k in ("signedState", "active", "location")})
print("keeps: passed %d, failed %d" % (passed, failed)); sys.exit(1 if failed else 0)