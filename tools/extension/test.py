# Tests the ColorSubs extension in a real Edge or Firefox with an empty profile of its own, on a copy of YouTube Studio's subtitles page.
# python tools/extension/test.py <folder for pictures and temporary files> <edge or firefox> <YTColorSubtitles.exe>
import base64, http.server, json, os, re, shutil, socket, struct, subprocess, sys, threading, time, winreg, zipfile

HERE = os.path.dirname(os.path.abspath(__file__)); ROOT = os.path.dirname(os.path.dirname(HERE)); TMP = os.path.abspath(sys.argv[1])
EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
FIREFOX = r"C:\Program Files\Mozilla Firefox\firefox.exe"
FOX = sys.argv[2] == "firefox"
APP = os.path.abspath(sys.argv[3])
passed = failed = 0


def check(name, ok, more=""):
    global passed, failed
    if ok: passed += 1
    else: failed += 1; print("FAIL ", name, str(more)[-400:])


class Page(http.server.BaseHTTPRequestHandler):
    asked = []

    def do_GET(self):
        Page.asked.append(self.path)
        b = open(os.path.join(HERE, "mock.html"), "rb").read()
        self.send_response(200); self.send_header("Content-Type", "text/html; charset=utf-8"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)

    def handle(self):
        try: super().handle()
        except ConnectionError: pass

    def log_message(self, *a): pass


class Pipe:
    """Just enough of a web socket to talk to the browser."""
    def __init__(self, url):
        host, port, path = re.match(r"ws://([^:/]+):(\d+)(/.*)", url).groups()
        self.s = socket.create_connection((host, int(port))); self.s.settimeout(60); self.n = 0; self.events = []
        self.s.sendall(("GET %s HTTP/1.1\r\nHost: %s:%s\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: %s\r\nSec-WebSocket-Version: 13\r\n\r\n" % (path, host, port, base64.b64encode(os.urandom(16)).decode())).encode())
        h = b""
        while b"\r\n\r\n" not in h: h += self.s.recv(1)

    def _read(self, n):
        b = b""
        while len(b) < n: b += self.s.recv(n - len(b))
        return b

    def _message(self):
        all_ = b""
        while True:
            a, b = self._read(2); n = b & 127
            if n == 126: n = struct.unpack(">H", self._read(2))[0]
            elif n == 127: n = struct.unpack(">Q", self._read(8))[0]
            all_ += self._read(n)
            if a & 128: return json.loads(all_.decode("utf-8"))

    def call(self, method, **params):
        session = params.pop("session", None)
        self.n += 1; m = {"id": self.n, "method": method, "params": params}
        if session: m["sessionId"] = session
        b = json.dumps(m).encode(); k = os.urandom(4)
        head = bytes([129]) + (bytes([128 | len(b)]) if len(b) < 126 else bytes([128 | 126]) + struct.pack(">H", len(b)) if len(b) < 65536 else bytes([128 | 127]) + struct.pack(">Q", len(b)))
        self.s.sendall(head + k + bytes(c ^ k[i % 4] for i, c in enumerate(b)))
        while True:
            r = self._message()
            if r.get("id") == self.n:
                if "error" in r: raise RuntimeError(method + ": " + json.dumps(r["error"]))
                return r.get("result", {})
            self.events.append(r)


# The same extension, only allowed on the copy instead of on YouTube.
shutil.rmtree(TMP, ignore_errors=True); os.makedirs(TMP)
ext = os.path.join(TMP, "ext"); zipfile.ZipFile(os.path.join(ROOT, "src", "extension", "extension-%s.zip" % ("firefox" if FOX else "chrome"))).extractall(ext)
home = os.path.join(TMP, "home"); waiting = os.path.join(home, "browser", "waiting"); os.makedirs(waiting); os.environ["YTCOLORSUBTITLES_HOME"] = home
server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Page); threading.Thread(target=server.serve_forever, daemon=True).start()
site = "http://127.0.0.1:%d" % server.server_port
m = json.load(open(os.path.join(ext, "manifest.json"), encoding="utf-8"))
check("it may only run on YouTube Studio", m["content_scripts"][0]["matches"] == ["https://studio.youtube.com/*"] and m["permissions"] == ["nativeMessaging"] and "host_permissions" not in m)
m["content_scripts"][0]["matches"] = ["http://127.0.0.1/*"]; json.dump(m, open(os.path.join(ext, "manifest.json"), "w", encoding="utf-8"))

profile = os.path.join(TMP, "profile"); os.makedirs(profile)
if FOX:
    open(os.path.join(profile, "user.js"), "w").write("\n".join('user_pref("%s", %s);' % x for x in (("browser.shell.checkDefaultBrowser", "false"), ("datareporting.policy.dataSubmissionEnabled", "false"), ("app.update.disabledForTesting", "true"), ("intl.locale.requested", '"en-US"'))))
    probe = socket.socket(); probe.bind(("127.0.0.1", 0)); port = probe.getsockname()[1]; probe.close()
    edge = subprocess.Popen([FIREFOX, "-headless", "-no-remote", "-profile", profile, "--remote-debugging-port", str(port), "--width", "1200", "--height", "800", "about:blank"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
else:
    edge = subprocess.Popen([EDGE, "--headless=new", "--remote-debugging-port=0", "--user-data-dir=" + profile, "--enable-unsafe-extension-debugging", "--disable-features=msEdgeFirstRunExperience", "--no-first-run", "--no-default-browser-check", "--lang=en", "--window-size=1200,800", "about:blank"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
try:
    if FOX:
        for _ in range(200):
            try: p = Pipe("ws://127.0.0.1:%d/session" % port); break
            except OSError: time.sleep(0.15)
        p.call("session.new", capabilities={})
        p.call("webExtension.install", extensionData={"type": "path", "path": ext})
        c = p.call("browsingContext.getTree")["contexts"][0]["context"]
        p.call("session.subscribe", events=["log.entryAdded"])

        def js(code, wait=False):
            r = p.call("script.evaluate", expression="JSON.stringify((()=>{const v=(0,eval)(%s);return v===undefined?null:v})())" % json.dumps(code), target={"context": c}, awaitPromise=wait)
            if r["type"] == "exception": raise RuntimeError(r["exceptionDetails"]["text"] + "\n" + code[:200])
            return json.loads(r["result"]["value"]) if r["result"]["type"] == "string" else None
        visit = lambda url: p.call("browsingContext.navigate", context=c, url=url, wait="complete")
        shoot = lambda: p.call("browsingContext.captureScreenshot", context=c)["data"]
        problems = lambda: [e for e in p.events if e.get("method") == "log.entryAdded" and e["params"].get("level") == "error" and "favicon" not in json.dumps(e)]
    else:
        f = os.path.join(profile, "DevToolsActivePort")
        for _ in range(150):
            if os.path.exists(f) and len(open(f).read().split()) == 2: break
            time.sleep(0.1)
        port, path = open(f).read().split()
        p = Pipe("ws://127.0.0.1:%s%s" % (port, path))
        p.call("Extensions.loadUnpacked", path=ext)
        t = p.call("Target.createTarget", url="about:blank")["targetId"]
        s = p.call("Target.attachToTarget", targetId=t, flatten=True)["sessionId"]
        p.call("Target.activateTarget", targetId=t); p.call("Emulation.setFocusEmulationEnabled", session=s, enabled=True)
        p.call("Page.enable", session=s); p.call("Runtime.enable", session=s); p.call("Log.enable", session=s)

        def js(code, wait=False):
            r = p.call("Runtime.evaluate", session=s, expression=code, awaitPromise=wait, returnByValue=True)
            if "exceptionDetails" in r: raise RuntimeError(r["exceptionDetails"].get("exception", {}).get("description", "?") + "\n" + code[:200])
            return r["result"].get("value")
        visit = lambda url: p.call("Page.navigate", session=s, url=url)
        shoot = lambda: p.call("Page.captureScreenshot", session=s, format="png")["data"]
        problems = lambda: [e for e in p.events if e.get("method") == "Runtime.exceptionThrown" or (e.get("method") == "Log.entryAdded" and e["params"]["entry"]["level"] == "error" and "favicon" not in json.dumps(e))]
    def until(code, what, seconds=30):
        end = time.time() + seconds
        while time.time() < end:
            if js(code): return True
            time.sleep(0.1)
        check(what, False, "it never came. " + str(js("(R()||{textContent:''}).textContent.slice(-300)"))); return False

    HELP = """window.R=()=>(document.getElementById('colorsubs-uploader')||{}).shadowRoot; window.txt=()=>{const r=R();return [...r.querySelectorAll('.win,.pill')].map(e=>e.innerText).join('\\n')};
      window.button=t=>[...R().querySelectorAll('button')].find(b=>b.innerText.trim().startsWith(t)||b.title===t);
      window.drop=files=>{const d=new DataTransfer();for(const [n,c] of files)d.items.add(new File([c],n));R().querySelector('.win').dispatchEvent(new DragEvent('drop',{dataTransfer:d,bubbles:true,composed:true,cancelable:true}))};
      window.pick=(i,v)=>{const s=R().querySelectorAll('select')[i];s.value=v;s.dispatchEvent(new Event('change'))}; window.how=v=>{const r=R().querySelector('input[value='+v+']');r.checked=true;r.dispatchEvent(new Event('change'))};
      window.srt=t=>'1\\n00:00:01,000 --> 00:00:03,000\\n'+t+'\\n';"""

    def go(path):
        visit(site + path); time.sleep(0.4)
        for _ in range(60):
            if js("document.readyState==='complete' && !!document.getElementById('colorsubs-uploader')"): break
            time.sleep(0.1)
        js(HELP)

    def picture(name):
        open(os.path.join(TMP, name + ".png"), "wb").write(base64.b64decode(shoot()))

    PAGE = "/video/TESTvideo01/translations"
    go(PAGE)
    check("the button is there", js("!!R() && !!R().querySelector('.pill')"), js("document.body.innerHTML.length"))
    check("in the language of the browser", "Add subtitles" in (js("txt()") or ""), js("txt()"))
    picture("1-button")
    js("R().querySelector('.pill').click()"); check("it opens", "Drop your subtitles here" in js("txt()"), js("txt()")); picture("2-window")

    # Names and languages.
    js("drop([['My video (Icelandic).ytt','<timedtext/>'],['My video (Chinese (simplified)).ytt','x'],['clip.es.srt',srt('hola')],['project.ass','x'],['cat.png','x']])"); until("R().querySelectorAll('li').length===3", "three files are taken")
    check("the languages come out of the names", js("[...R().querySelectorAll('select')].map(x=>x.value).join()") == "is,zh-Hans,es", js("[...R().querySelectorAll('select')].map(x=>x.value).join()"))
    check("a wrong file is explained", "isn't a subtitle file" in js("txt()") or ".ass file" in js("txt()"))
    js("drop([['holiday.srt',srt('This is a sentence in English, and there is another one right behind it, so that it is easy to see what language it is.')]])"); until("R().querySelectorAll('li').length===4", "a file without a language is taken")
    check("the words tell the language", js("R().querySelectorAll('select')[3].value") == "en", js("R().querySelectorAll('select')[3].value"))
    js("drop([['x.srt','1\\n00:00:01,000 --> 00:00:02,000\\nhm\\n']])"); until("R().querySelectorAll('li').length===5", "a tiny file is taken")
    check("it asks when it can't know", js("R().querySelectorAll('select')[4].value") == "" and js("button('Pick the language first').disabled"))
    picture("3-files")
    js("R().querySelectorAll('li .x')[4].click()"); check("a file can be taken off", js("R().querySelectorAll('li').length") == 4 and js("!!button('Put all 4')"))

    # Drafts: a new language, and one that somebody made by hand.
    go(PAGE); js("R().querySelector('.pill').click()"); js("drop([['v (Icelandic).ytt','is words'],['v (German).ytt','de words']])"); until("R().querySelectorAll('li').length===2", "two files")
    js("how('draft')"); js("button('Put all 2').click()"); until("txt().includes('already subtitles in this language')", "it asks before it replaces")
    check("the first one is done by then", js("state.log.join()") == "file v (Icelandic).ytt,Dr\u00f6g is", js("state.log.join()")); picture("4-question")
    js("button('Leave them').click()"); until("txt().includes('Left as it was')", "it leaves them")
    until("!!button('Put it on YouTube')", "it is ready again"); check("nothing was replaced", js("state.rows.find(r=>r.code==='de').captions") == "meine eigenen")
    js("button('Put it on YouTube').click()"); until("txt().includes('already subtitles')", "it asks again"); js("button('Replace them').click()"); until("txt().includes('Saved as a draft') && !txt().includes('Stop')", "it replaces them")
    check("now they are replaced", js("JSON.stringify(state.rows.map(r=>[r.code,r.auto,r.captions,r.status]))") == json.dumps([["en", True, "automatic words", "Birt"], ["de", False, "de words", "Dr\u00f6g"], ["is", False, "is words", "Dr\u00f6g"]], ensure_ascii=False, separators=(",", ":")), js("JSON.stringify(state.rows)"))
    check("the good end is told", "Nobody sees them until" in js("txt()"), js("txt()")); picture("5-drafts")

    # The automatic subtitles of YouTube stay, and the second time its own row is taken.
    go(PAGE); js("R().querySelector('.pill').click()"); js("drop([['v (English).ytt','my english']])"); until("R().querySelectorAll('li').length===1", "one file"); js("how('publish')"); js("button('Put it on YouTube').click()"); until("txt().includes(\"It's on YouTube\") && !txt().includes('Stop')", "it is published")
    check("the automatic ones are still there", js("JSON.stringify(state.rows.filter(r=>r.code==='en').map(r=>[r.auto,r.captions,r.status]))") == '[[false,"my english","Birt"],[true,"automatic words","Birt"]]', js("JSON.stringify(state.rows)"))
    check("without a question", js("state.log.join()") == "confirmed,file v (English).ytt,Birt en", js("state.log.join()"))
    js("drop([['w (English).ytt','second english']])"); until("!!button('Put it on YouTube')", "one more file"); js("how('publish')"); js("button('Put it on YouTube').click()"); until("txt().includes('already subtitles')", "now it asks, because these are the person's own"); js("button('Replace them').click()"); until("state.rows.filter(r=>r.code==='en')[0].captions==='second english' && !txt().includes('Stop')", "the right row is replaced")
    check("the automatic ones are untouched", js("state.rows.filter(r=>r.code==='en' && r.auto)[0].captions") == "automatic words")

    # The person presses the last button.
    go(PAGE); js("R().querySelector('.pill').click()"); js("drop([['v (Hebrew).ytt','iw words']])"); until("R().querySelectorAll('li').length===1", "one file"); js("button('Put it on YouTube').click()"); until("txt().includes('press Publish')", "it waits for the person"); time.sleep(0.6)
    check("it did not publish by itself", js("state.log.join()") == "file v (Hebrew).ytt", js("state.log.join()")); picture("6-your-turn")
    js("document.querySelector('ytve-captions-editor-modal #publish-button').click()"); until("txt().includes(\"It's on YouTube\") && !txt().includes('Stop')", "it sees that the person published"); check("Hebrew is iw on YouTube", js("state.rows.some(r=>r.code==='iw' && r.status==='Birt')"))

    # Things that go wrong.
    go(PAGE); js("R().querySelector('.pill').click()"); js("drop([['v (Spanish).ytt','BAD']])"); until("R().querySelectorAll('li').length===1", "one file"); js("button('Put it on YouTube').click()"); until("txt().includes(\"didn't take this file\")", "a refused file is told", 30)
    go(PAGE + "?no=es"); js("R().querySelector('.pill').click()"); js("drop([['v (Spanish).ytt','x'],['v (Icelandic).ytt','y']])"); until("R().querySelectorAll('li').length===2", "two files"); js("how('draft')"); js("button('Put all 2').click()"); until("txt().includes(\"doesn't have this language\") && !!button('Put it on YouTube')", "a missing language is told"); check("and the others still go", js("state.rows.some(r=>r.code==='is' && r.captions==='y')"))
    go(PAGE); js("document.querySelector('#add-translations-button').remove()"); js("R().querySelector('.pill').click()"); js("drop([['v (Spanish).ytt','x']])"); until("R().querySelectorAll('li').length===1", "one file"); js("button('Put it on YouTube').click()"); until("txt().includes('I got stuck here') && txt().includes('With timing')", "a changed page: it says how to do it by hand", 30); picture("7-stuck")
    go(PAGE); js("R().querySelector('.pill').click()"); js("drop([['v (Icelandic).ytt','x']])"); until("R().querySelectorAll('li').length===1", "one file"); js("button('Put it on YouTube').click()"); until("txt().includes('press Publish')", "waiting"); js("button('Stop').click()"); until("txt().includes('Stopped')", "it can be stopped"); check("stopping publishes nothing", "Birt" not in js("state.log.join()"))
    js("button('Put it on YouTube').click()"); until("txt().includes('Close it first')", "an open editor is left alone")
    go(PAGE + "?first=1"); js("R().querySelector('.pill').click()"); js("drop([['v (Icelandic).ytt','x']])"); until("R().querySelectorAll('li').length===1", "one file"); js("how('draft')"); js("button('Put it on YouTube').click()"); until("txt().includes('language of the video')", "YouTube's own question is left to the person"); time.sleep(0.5); check("it doesn't answer for the person", js("!!document.querySelector('#no-language')")); js("document.querySelector('#no-language #confirm-button').click()"); until("txt().includes('Saved as a draft')", "and then it goes on")

    # Together with the app. The browser starts the real program, which only sees the test folder.
    note = os.path.join(TMP, "host.json"); us = {"allowed_extensions": ["uploader@colorsubs.app"]} if FOX else {"allowed_origins": ["chrome-extension://hlelkbcoccmefdgkmhhkflellpkjkgfc/"]}
    json.dump({"name": "app.colorsubs.link", "description": "test", "path": APP, "type": "stdio", **us}, open(note, "w"))
    KEY = r"Software\Mozilla\NativeMessagingHosts\app.colorsubs.link" if FOX else r"Software\Microsoft\Edge\NativeMessagingHosts\app.colorsubs.link"
    try: before = winreg.QueryValue(winreg.HKEY_CURRENT_USER, KEY)
    except OSError: before = None
    winreg.SetValue(winreg.HKEY_CURRENT_USER, KEY, winreg.REG_SZ, note)

    def put(n, name, language, text):
        i = "%032x" % n
        open(os.path.join(waiting, i + ".ytt"), "w", encoding="utf-8").write(text)
        json.dump({"name": name, "language": language, "time": "2026-12-27T1%d:00:00.0000000Z" % (n % 10)}, open(os.path.join(waiting, i + ".new"), "w")); os.replace(os.path.join(waiting, i + ".new"), os.path.join(waiting, i + ".json"))
        return i
    def put_titles(n, name, list_):
        i = "%032x" % n
        json.dump({"titles": list_}, open(os.path.join(waiting, i + ".ytt"), "w", encoding="utf-8"), ensure_ascii=False)
        json.dump({"name": name, "language": "", "kind": "titles", "time": "2026-12-27T18:00:00.0000000Z"}, open(os.path.join(waiting, i + ".new"), "w")); os.replace(os.path.join(waiting, i + ".new"), os.path.join(waiting, i + ".json"))
        return i
    left = lambda: sorted(f for f in os.listdir(waiting) if f.endswith(".json"))
    try:
        go(PAGE); js("R().querySelector('.pill').click()"); until("txt().includes('Connected to the ColorSubs app')", "it finds the app"); picture("8-connected")
        check("the app knows the extension now", open(os.path.join(home, "browser", "extension.txt")).read() == m["version"])
        big = "<timedtext>" + "\u00f0\u00fe " * 260000 + "</timedtext>"
        one = put(1, "MALK", "is", big); until("txt().includes('from the app')", "the subtitles show up by themselves")
        check("with name and language", js("R().querySelector('.file').innerText") == "MALK" and js("R().querySelector('select').value") == "is", js("txt()")); picture("9-from-the-app")
        put(2, "MALK", "he", "hebrew words"); put(3, "MALK", "zh_Hant", "chinese words"); put(4, "MALK", "ceb", "cebuano words"); put(5, "MALK", "es", "spanish words"); until("R().querySelectorAll('li').length===5", "many languages show up")
        check("the languages of the app are the ones of YouTube", sorted(js("[...R().querySelectorAll('select')].map(x=>x.value).join()").split(",")) == ["", "es", "is", "iw", "zh-Hant"], js("[...R().querySelectorAll('select')].map(x=>x.value).join()"))
        check("one that YouTube doesn't have holds nothing up", js("!!button('Put all 4') && !button('Put all 4').disabled") and "YouTube doesn't have this language" in js("txt()"), js("txt()"))
        check("many languages become drafts", js("R().querySelector('input[value=draft]').checked")); picture("10-many")
        js("button('Put all 4').click()"); until("txt().includes('All 4 languages are there') && !txt().includes('Stop')", "all of them arrive", 60)
        check("nothing got lost or mixed up", js("state.rows.filter(r=>r.status==='Dr\u00f6g').map(r=>r.code+':'+r.captions.length).sort().join()") == "es:13,is:%d,iw:12,zh-Hant:13" % len(big), js("state.rows.map(r=>r.code+':'+(r.captions||'').length).join()"))
        time.sleep(1); check("the app has nothing left to give but the one that didn't fit", left() == ["%032x.json" % 4], left())
        js("R().querySelector('li .x') && [...R().querySelectorAll('li')].find(l=>l.innerText.includes(\"doesn't have\")).querySelector('.x').click()"); time.sleep(1.5); check("taking it off the list takes it away in the app too", left() == [], left())
        # Titles and descriptions.
        ART = "\U0001F3A8"
        go(PAGE); js("R().querySelector('.pill').click()"); until("txt().includes('Connected to the ColorSubs app')", "it finds the app again")
        put_titles(20, "MALK", [{"language": "de", "title": "Wo ist die Milch? " + ART, "about": "Mein Video.\n\nhttps://example.com"}, {"language": "es", "title": "\u00bfD\u00f3nde est\u00e1 la leche?", "about": "Mi v\u00eddeo."}, {"language": "en", "title": "Where is the milk?", "about": ""}, {"language": "ceb", "title": "YouTube has no Cebuano", "about": ""}, {"language": "is", "title": "Hvar er mj\u00f3lkin?", "about": ""}])
        until("txt().includes('Titles and descriptions')", "the titles show up by themselves")
        check("with every language that YouTube has", js("[...R().querySelectorAll('.titles .lang')].map(e=>e.innerText).join()") == "German,Spanish,English,Icelandic", js("[...R().querySelectorAll('.titles .lang')].map(e=>e.innerText).join()"))
        check("it says that titles are never drafts", "no drafts for titles" in js("txt()") and js("state.log.join()") == "", js("txt()")); picture("11-titles")
        js("button('Put 4 titles').click()"); until("txt().includes('All 3 titles are there')", "the titles go to YouTube", 60); picture("12-titles-done")
        got = json.loads(js("JSON.stringify(Object.fromEntries(state.rows.filter(r=>!r.auto).map(r=>[r.code,[r.title,r.about]])))"))
        check("every title is in its own language, with its emoji and its rows", got == {"de": ["Wo ist die Milch? " + ART, "Mein Video.\n\nhttps://example.com"], "es": ["\u00bfD\u00f3nde est\u00e1 la leche?", "Mi v\u00eddeo."], "is": ["Hvar er mj\u00f3lkin?", ""]}, got)
        check("the title of the video itself was never opened", "ORIGINAL" not in js("state.log.join()") and "Your own title stays" in js("txt()"), js("state.log.join()"))
        check("and no subtitles were touched", "file" not in js("state.log.join()") and js("state.rows.find(r=>r.code==='de').captions") == "meine eigenen")
        time.sleep(1); check("the app has nothing left to give", left() == [], left())
        # The second time there are titles already, and one of them is too long.
        put_titles(21, "MALK", [{"language": "de", "title": "Neu", "about": ""}, {"language": "zh_Hant", "title": "x" * 130, "about": ""}, {"language": "es", "title": "Nuevo", "about": ""}, {"language": "he", "title": "iw title", "about": ""}])
        until("!!button('Put 4 titles')", "a new version of the titles"); js("button('Put 4 titles').click()"); until("txt().includes('Some languages already have a title')", "it asks before it replaces titles"); js("button('Leave them').click()"); until("txt().includes(\"didn't take a title\")", "a title that YouTube doesn't take is told", 60)
        got = js("JSON.stringify(state.rows.filter(r=>r.title).map(r=>r.code+':'+r.title))"); check("it asked once, left the old ones, and went on after the bad one", json.loads(got) == ["de:Wo ist die Milch? " + ART, "es:\u00bfD\u00f3nde est\u00e1 la leche?", "is:Hvar er mj\u00f3lkin?", "iw:iw title"], got); picture("13-titles-problem")
        check("nothing stays open", not js("[...document.querySelectorAll('tp-yt-paper-dialog')].some(d=>d.classList.contains('on'))"))
        js("button('Put 3 titles').click()"); until("txt().includes('Some languages already have a title')", "it asks again"); js("button('Replace them').click()"); until("txt().includes(\"didn't take a title\") && !txt().includes('Stop')", "the rest", 60)
        check("yes replaces all of them", js("['de','es'].map(c=>state.rows.find(r=>r.code===c).title).join()") == "Neu,Nuevo", js("JSON.stringify(state.rows)"))
        # The same titles again: nothing to publish, and it goes on right after the window has closed.
        put_titles(24, "MALK", [{"language": "de", "title": "Neu", "about": ""}, {"language": "es", "title": "Nuevo", "about": "more"}]); os.remove(os.path.join(waiting, "%032x.json" % 21)); until("!!button('Put 2 titles')", "the same titles again"); js("state.log.length=0; button('Put 2 titles').click()"); until("!!button('Replace them')", "it asks"); js("button('Replace them').click()"); until("txt().includes('All 2 titles are there')", "a title that is there already is fine"); check("only the changed one was published", js("state.log.join()") == "title es", js("state.log.join()"))
        put_titles(25, "MALK", [{"language": "de", "title": "Weg", "about": ""}]); until("!!button('Put the title')", "one more")
        js("R().querySelector('.titles .x').click()"); time.sleep(1.5); check("taking the titles off the list takes them away in the app too", left() == [] and "Titles and" not in js("txt()"), left())
        # Subtitles and titles together: each has its own button, and the subtitles stay drafts.
        put(22, "Both", "is", "is words"); put_titles(23, "Both", [{"language": "is", "title": "Saman", "about": ""}]); until("txt().includes('Titles and') && R().querySelectorAll('li .file').length===2", "both show up")
        js("how('draft')"); js("button('Put it on YouTube').click()"); until("txt().includes('Saved as a draft') && !txt().includes('Stop')", "the subtitles go first"); check("the title waits for its own button", js("state.rows.find(r=>r.code==='is').title") == "Hvar er mj\u00f3lkin?" and js("!!button('Put the title on YouTube')")); picture("14-both")
        js("button('Put the title on YouTube').click()"); until("!!button('Replace them')", "it asks"); js("button('Replace them').click()"); until("txt().includes('The title is there')", "the title is there"); check("and the subtitles are still a draft", js("(r=>r.title+':'+r.status+':'+r.captions)(state.rows.find(r=>r.code==='is'))") == "Saman:Dr\u00f6g:is words", js("JSON.stringify(state.rows)"))
        go(PAGE)
        js("R().querySelector('.pill').click()"); until("txt().includes('Connected to the ColorSubs app')", "it finds the app once more")
        put(6, "Old", "de", "x"); until("txt().includes('Old')", "a new one"); os.remove(os.path.join(waiting, "%032x.json" % 6)); until("!txt().includes('Old')", "what the app takes back disappears here")
        put(7, "Next film", "is", "y"); until("txt().includes('Next film')", "one more"); js("history.pushState({},'','/video/OTHERvideo2/translations')"); time.sleep(1.5); check("it waits for the right video", "Next film" in js("txt()"))
    finally:
        winreg.DeleteKey(winreg.HKEY_CURRENT_USER, KEY)
        if before: winreg.SetValue(winreg.HKEY_CURRENT_USER, KEY, winreg.REG_SZ, before)
    time.sleep(1); visit("about:blank"); time.sleep(2)
    check("the app ends with the page", APP.lower() not in subprocess.run(["powershell", "-NoProfile", "-Command", "Get-Process YTColorSubtitles -ErrorAction SilentlyContinue | ForEach-Object { $_.Path }"], capture_output=True, text=True).stdout.lower())
    # Other pages.
    go("/video/TESTvideo01/edit"); js("R().querySelector('.pill').click()"); check("on another page it shows the way", js("!!button('Open the Subtitles page')"), js("txt()"))
    js("history.pushState({},'','/video/TESTvideo01/translations')"); until("txt().includes('Drop your subtitles here')", "it notices a new page without loading")
    go("/channel/UCxxxxxxxxxxxxxxxxxxxxxx/analytics"); check("it stays out of the way elsewhere", js("!R().querySelector('.pill,.win')"))
    check("it asked for no page but the test page", all(x.startswith(("/video/", "/channel/", "/favicon")) for x in Page.asked), Page.asked)
    errors = problems()
    check("no errors on the page", not errors, json.dumps(errors)[:600])
finally:
    edge.kill(); server.shutdown()
print("extension in %s: passed %d, failed %d" % ("Firefox" if FOX else "Edge", passed, failed))
sys.exit(1 if failed else 0)
