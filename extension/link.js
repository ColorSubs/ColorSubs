// Passes messages between the ColorSubs window in YouTube Studio and the ColorSubs app on this PC. Nothing goes over the internet.
"use strict";
const api = globalThis.browser || globalThis.chrome;

api.runtime.onConnect.addListener(page => {
  if (page.name !== "app") return;
  let app = null, over = false;
  const tell = m => { if (!over) try { page.postMessage(m); } catch (e) { over = true; } };
  try {
    app = api.runtime.connectNative("app.colorsubs.link");
    app.onMessage.addListener(tell);
    // No app, or an old one: then the extension simply works without it.
    app.onDisconnect.addListener(() => { void api.runtime.lastError; app = null; tell({ no: true }); });
  } catch (e) { tell({ no: true }); }
  page.onMessage.addListener(m => { if (app) try { app.postMessage(m); } catch (e) { tell({ no: true }); } });
  page.onDisconnect.addListener(() => { over = true; if (app) app.disconnect(); app = null; });
});
