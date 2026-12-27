# Makes the ColorSubs extension ready: writes its texts in four languages, checks it, and packs it for Chrome, Edge and Firefox.
# python tools/extension/build.py
import json, os, re, shutil, sys, zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
EXT = os.path.join(ROOT, "extension")
wrong = []

texts = {}
for n, line in enumerate(open(os.path.join(HERE, "texts.txt"), encoding="utf-8"), 1):
    line = line.strip()
    if not line or line.startswith("#"): continue
    parts = [p.strip() for p in line.split(" | ")]
    if len(parts) != 5: wrong.append("texts.txt line %d has %d parts" % (n, len(parts))); continue
    texts[parts[0]] = parts[1:]

for i, code in enumerate(("en", "es", "de", "is")):
    out = {}
    for key, all_ in texts.items():
        message = all_[i]
        if ("$1" in all_[0]) != ("$1" in message): wrong.append("%s in %s loses its $1" % (key, code))
        out[key] = {"message": message.replace("$1", "$WHAT$"), "placeholders": {"what": {"content": "$1"}}} if "$1" in message else {"message": message}
    os.makedirs(os.path.join(EXT, "_locales", code), exist_ok=True)
    with open(os.path.join(EXT, "_locales", code, "messages.json"), "w", encoding="utf-8", newline="\n") as f: json.dump(out, f, ensure_ascii=False, indent=1)
    if len(out["name"]["message"]) > 75: wrong.append("the name is too long in " + code)
    if len(out["about"]["message"]) > 132: wrong.append("the description is too long in %s: %d" % (code, len(out["about"]["message"])))

# Every text that the code asks for is there, and there is no text that nobody uses.
code = "".join(open(os.path.join(EXT, f), encoding="utf-8").read() for f in ("panel.js", "studio.js", "link.js", "popup.html", "popup.js", "manifest.json"))
used = set(re.findall(r'T\("(\w+)"', code)) | set(re.findall(r'data-text="(\w+)"', code)) | set(re.findall(r'__MSG_(\w+)__', code)) | set(re.findall(r'say\("(\w+)"', code)) | set(re.findall(r': "(say\w+)"', code)) | set(re.findall(r'say\(how === "draft" \? "(\w+)" : "(\w+)"', code)[0]) | set(re.findall(r'\? "(\w+)" : "(\w+)", pressed', code)[0]) | set(re.findall(r'"(doneDraft|sayDraft|sayPublish)"', code))
for k in sorted(used - set(texts)):
    if k not in ("language", "open", "file", "title"): wrong.append("no text for " + k)
for k in sorted(set(texts) - used): wrong.append("nobody uses the text " + k)
if re.search(r"fetch\(|XMLHttpRequest|sendBeacon|WebSocket|localStorage|document\.cookie|innerHTML|eval\(", code): wrong.append("the code uses something that it must not use")

if wrong:
    print("\n".join("WRONG  " + w for w in wrong)); sys.exit(1)

version = json.load(open(os.path.join(EXT, "manifest.json"), encoding="utf-8"))["version"]
files = [os.path.relpath(os.path.join(d, f), EXT) for d, _, fs in os.walk(EXT) for f in fs]


def manifest(browser, store):
    """Every browser only gets the parts of the manifest that it knows."""
    m = json.load(open(os.path.join(EXT, "manifest.json"), encoding="utf-8"))
    if browser == "chrome": m.pop("browser_specific_settings", None); m["background"].pop("scripts")
    else: m.pop("key"); m["background"].pop("service_worker")
    # The stores of Chrome and Edge give it a key of their own.
    if store: m.pop("key", None)
    return json.dumps(m, ensure_ascii=False, indent=2)


inside = os.path.join(ROOT, "src", "extension"); os.makedirs(inside, exist_ok=True)
for path, browser, store in ((os.path.join(ROOT, "ColorSubs extension %s (Chrome and Edge).zip" % version), "chrome", True), (os.path.join(ROOT, "ColorSubs extension %s (Firefox, not signed yet).xpi" % version), "firefox", True),
                             (os.path.join(inside, "extension-chrome.zip"), "chrome", False), (os.path.join(inside, "extension-firefox.zip"), "firefox", False)):
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
        for f in sorted(files):
            # Always the same date, so the same extension always makes the same file.
            i = zipfile.ZipInfo(f.replace("\\", "/"), (2026, 1, 1, 0, 0, 0)); i.compress_type = zipfile.ZIP_DEFLATED
            z.writestr(i, manifest(browser, store) if f == "manifest.json" else open(os.path.join(EXT, f), "rb").read())
    print("made", os.path.relpath(path, ROOT))

# Firefox only keeps what Mozilla has signed. The signed one (src/extension/extension-firefox.xpi) comes back from addons.mozilla.org and is the one in the app.
signed = os.path.join(inside, "extension-firefox.xpi"); same = False
if os.path.exists(signed):
    a, b = zipfile.ZipFile(os.path.join(ROOT, "ColorSubs extension %s (Firefox, not signed yet).xpi" % version)), zipfile.ZipFile(signed)
    same = "META-INF/mozilla.rsa" in b.namelist() and all(n in b.namelist() and a.read(n) == b.read(n) for n in a.namelist())
if same: shutil.copyfile(signed, os.path.join(ROOT, "ColorSubs extension %s (Firefox).xpi" % version))
else: print("SIGN IT AGAIN: the signed one for Firefox is not this version. See README.txt")
print(len(texts), "texts in 4 languages,", len(files), "files, version", version)
