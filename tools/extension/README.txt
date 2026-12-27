The ColorSubs extension for browsers

All code in extension/ is written by hand. Nothing is minified or bundled, and there are no libraries.
The only generated files are extension/_locales/*/messages.json. They come from tools/extension/texts.txt.

To build it (Python 3.8 or later, no other packages, any system):
  python tools/extension/build.py

A new version for Firefox:
1. Raise the version in extension/manifest.json and run build.py.
2. Hand in "ColorSubs extension ... (Firefox, not signed yet).xpi" on addons.mozilla.org as "On your own" (never "On this site", that one is public).
   Mozilla also wants the source: a zip with extension/, build.py, texts.txt and this file.
3. Save the signed file as src/extension/extension-firefox.xpi and run build.py again.
4. python tools/extension/keeps.py <empty folder> src/extension/extension-firefox.xpi
