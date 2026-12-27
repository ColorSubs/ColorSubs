"use strict";
const api = globalThis.browser || globalThis.chrome;
for (const e of document.querySelectorAll("[data-text]")) e.textContent = api.i18n.getMessage(e.dataset.text);
document.documentElement.lang = api.i18n.getUILanguage();
document.getElementById("go").addEventListener("click", () => { api.tabs.create({ url: "https://studio.youtube.com/" }); window.close(); });
