// The ColorSubs button in YouTube Studio, and the little window that opens when you click it.
// Private: nothing is saved, counted or sent anywhere. The files go into YouTube's own upload field, and nowhere else.
"use strict";

(() => {
  if (window.top !== window || document.getElementById("colorsubs-uploader")) return;
  const api = globalThis.browser || globalThis.chrome;
  const T = (key, ...with_) => (api && api.i18n && api.i18n.getMessage(key, with_.map(String))) || key;
  const ui = (api && api.i18n && api.i18n.getUILanguage && api.i18n.getUILanguage()) || "en";
  const L = ColorSubsLanguages, S = ColorSubsStudio;
  const GOOD = /\.(ytt|srv3|srt|vtt|sbv|ttml|dfxp|scc|sub)$/i;

  const host = document.createElement("div");
  host.id = "colorsubs-uploader";
  const root = host.attachShadow({ mode: "open" });

  /** el("div.big", {...}, children) */
  function el(what, more = {}, ...inside) {
    const [tag, ...cls] = what.split(".");
    const e = document.createElement(tag);
    if (cls.length) e.className = cls.join(" ");
    for (const [k, v] of Object.entries(more)) if (k.startsWith("on")) e.addEventListener(k.slice(2), v); else if (k === "text") e.textContent = v; else if (v !== false && v != null) e.setAttribute(k, v === true ? "" : v);
    e.append(...inside.filter(x => x != null));
    return e;
  }

  const style = el("style", { text: `
    :host { all: initial; color-scheme: dark; }
    * { box-sizing: border-box; font-family: "Segoe UI", Roboto, system-ui, sans-serif; }
    .pill { position: fixed; right: 22px; bottom: 22px; z-index: 2147483000; display: flex; align-items: center; gap: 9px; height: 44px; padding: 0 18px 0 9px; border: 0; border-radius: 22px; background: #5B3DF5; color: #fff;
      font-size: 14px; font-weight: 600; cursor: pointer; box-shadow: 0 6px 22px rgba(0,0,0,.45); transition: background .15s, transform .15s; }
    .pill:hover { background: #6D52FF; transform: translateY(-1px); }
    .pill svg { width: 28px; height: 28px; }
    .win { position: fixed; right: 22px; bottom: 22px; z-index: 2147483000; width: 372px; max-height: min(620px, calc(100vh - 44px)); display: flex; flex-direction: column; border-radius: 16px; background: #1B1922; color: #ECEAF4;
      border: 1px solid #3A3648; box-shadow: 0 18px 60px rgba(0,0,0,.6); font-size: 14px; line-height: 1.45; overflow: hidden; }
    .win.low { width: 330px; }
    header { display: flex; align-items: center; gap: 10px; padding: 13px 10px 13px 14px; cursor: move; user-select: none; }
    header svg { width: 26px; height: 26px; flex: none; }
    header b { flex: 1; font-size: 15px; font-weight: 600; }
    .x { width: 32px; height: 32px; border: 0; border-radius: 8px; background: none; color: #B9B5C9; font-size: 18px; line-height: 1; cursor: pointer; }
    .x:hover { background: #2C2938; color: #fff; }
    main { padding: 2px 14px 14px; overflow: auto; }
    .drop { display: block; width: 100%; padding: 22px 14px; border: 2px dashed #57516E; border-radius: 12px; background: #221F2C; color: #ECEAF4; text-align: center; cursor: pointer; font-size: 14px; }
    .drop:hover, .drop.on { border-color: #8D74FF; background: #2A2540; }
    .drop b { display: block; font-size: 15px; margin-bottom: 3px; }
    .drop span, .hint { color: #A8A3BA; font-size: 12.5px; }
    .drop.small { padding: 9px; margin-top: 8px; border-width: 1px; }
    .hint { margin: 10px 2px 0; }
    ul { list-style: none; margin: 0; padding: 0 6px 0 0; max-height: 272px; overflow: auto; }
    li { padding: 10px 0; border-bottom: 1px solid #2E2A3A; }
    li:last-child { border-bottom: 0; }
    .row { display: flex; align-items: center; gap: 8px; }
    .file { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 500; }
    select { width: 100%; height: 34px; margin-top: 7px; padding: 0 8px; border: 1px solid #454058; border-radius: 8px; background: #26232F; color: #ECEAF4; font-size: 13.5px; }
    select.ask { border-color: #FFC72E; }
    .from { flex: none; padding: 2px 8px; border-radius: 9px; background: #3A2F6B; color: #D6CCFF; font-size: 11.5px; }
    .hint.app { color: #8FE3A9; }
    .state { font-size: 12.5px; margin-top: 4px; color: #A8A3BA; }
    .state.good { color: #5BE28A; } .state.bad { color: #FF8A8A; } .state.now { color: #C9BEFF; }
    .titles { margin-top: 14px; padding-top: 12px; border-top: 1px solid #2E2A3A; } .titles.first { margin-top: 12px; padding-top: 0; border-top: 0; }
    .titles b { flex: 1; font-weight: 600; } .titles ul { max-height: 176px; margin: 6px 0 0; } .titles li { padding: 5px 0; font-size: 12.5px; }
    .titles .lang { flex: none; width: 104px; color: #A8A3BA; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .titles .file { font-weight: 400; } .titles .state { margin: 0; flex: none; max-width: 150px; }
    label { display: flex; align-items: flex-start; gap: 9px; padding: 5px 2px; cursor: pointer; }
    input[type=radio] { margin: 3px 0 0; accent-color: #7C5CFF; }
    .how { margin-top: 10px; padding-top: 8px; border-top: 1px solid #2E2A3A; }
    .go { width: 100%; height: 42px; margin-top: 12px; border: 0; border-radius: 10px; background: #5B3DF5; color: #fff; font-size: 14.5px; font-weight: 600; cursor: pointer; }
    .go:hover { background: #6D52FF; } .go:disabled { background: #37333F; color: #8B8798; cursor: default; }
    .two { display: flex; gap: 8px; } .go.plain { background: #2F2B3B; } .go.plain:hover { background: #3B3649; }
    .note { padding: 11px 12px; margin: 0 0 10px; border-radius: 10px; background: #262238; color: #DAD4F5; font-size: 13.5px; }
    .note.warn { background: #3A2E16; color: #FFE1A0; } .note.good { background: #17351F; color: #B7F3C8; } .note.bad { background: #3C1D22; color: #FFC9C9; }
    .note b { display: block; margin-bottom: 2px; color: #fff; }
    ol { margin: 6px 0 0; padding-left: 20px; }
    button:focus-visible, select:focus-visible, input:focus-visible { outline: 2px solid #B9A8FF; outline-offset: 2px; }
    @media (prefers-reduced-motion: reduce) { .pill { transition: none; } .pill:hover { transform: none; } }
  ` });
  root.append(style);

  /** The logo is drawn here. A picture file would have to be open to pages, and nothing in here has to be. */
  function logo() {
    const NS = "http://www.w3.org/2000/svg", s = document.createElementNS(NS, "svg");
    s.setAttribute("viewBox", "0 0 100 100"); s.setAttribute("aria-hidden", "true");
    for (const [x, y, w, h, r, c] of [[2, 2, 96, 96, 24, "#3A22B8"], [22, 20, 34, 14, 7, "#FF3D8B"], [61, 20, 17, 14, 7, "#FFC72E"], [15, 43, 20, 14, 7, "#2FC8FF"], [40, 43, 45, 14, 7, "#FFFFFF"], [28, 66, 26, 14, 7, "#4FE07A"], [59, 66, 13, 14, 6.5, "#FF7A3D"]]) {
      const b = document.createElementNS(NS, "rect");
      for (const [k, v] of Object.entries({ x, y, width: w, height: h, rx: r, fill: c })) b.setAttribute(k, v);
      s.append(b);
    }
    return s;
  }
  /** The titles and descriptions of a video from the app: { id, name, list: [{ language, code, title, about, state, kind }] } */
  let titles = null;
  let open = false, files = [], how = "me", chosen = false, running = false, view = null, note = null, question = null, place = null;

  // ------------------------------------------------------------ What the ColorSubs app has for us
  let link = null, linked = false, later = 0;
  const parts = new Map(), dropped = new Set();

  function connect() {
    if (link || Date.now() < later || !S.onPage() || !api.runtime || !api.runtime.connect) return;
    // When the extension was just updated, this old window can't reach it any more. Loading the page again helps, and until then it works without the app.
    try { link = api.runtime.connect({ name: "app" }); } catch (e) { later = Infinity; return; }
    link.onMessage.addListener(heard);
    link.onDisconnect.addListener(() => { link = null; later = Date.now() + 2000; });
    say({ do: "hello", version: api.runtime.getManifest ? api.runtime.getManifest().version : "" });
  }
  function say(m) { if (link) try { link.postMessage(m); } catch (e) { link = null; } }

  function heard(m) {
    if (m.no) { linked = false; if (link) link.disconnect(); link = null; later = Date.now() + 20000; draw(); return; }
    if (m.app) { linked = true; draw(); }
    if (m.files) {
      const here = new Set(m.files.map(f => f.id));
      const gone = files.filter(x => x.id && !here.has(x.id) && !x.kind && !running);
      if (gone.length) { files = files.filter(x => !gone.includes(x)); draw(); }
      if (titles && !here.has(titles.id) && !titles.over && !running) { titles = null; draw(); }
      for (const f of m.files) if (!dropped.has(f.id) && !parts.has(f.id) && !files.some(x => x.id === f.id) && !(titles && titles.id === f.id)) { parts.set(f.id, { ...f, got: [] }); say({ do: "read", id: f.id }); }
    }
    if (m.gone) parts.delete(m.gone);
    if (m.data !== undefined && parts.has(m.id)) {
      const p = parts.get(m.id);
      p.got[m.part] = Uint8Array.from(atob(m.data), c => c.charCodeAt(0));
      if (p.got.filter(Boolean).length === m.parts) { parts.delete(m.id); arrived(p); }
    }
  }

  async function arrived(p) {
    if (p.kind === "titles") {
      let list = [];
      try { list = JSON.parse(await new Blob(p.got).text()).titles; } catch (e) { return; }
      if (dropped.has(p.id) || running) return;
      titles = { id: p.id, name: p.name, list: list.map(t => ({ language: t.language, code: L.known(t.language), title: String(t.title || ""), about: String(t.about || ""), state: "", kind: "" })).filter(t => t.code && t.title) };
      if (!titles.list.length) { forget(titles); titles = null; }
      note = null; open = true;
      draw();
      return;
    }
    const file = new File(p.got, p.name + ".ytt", { type: "" });
    // The app knows what language it is, so there is nothing to guess, even when YouTube doesn't have that language.
    const code = p.language ? L.known(p.language) : L.fromName(file.name) || await L.fromText(await file.text());
    if (dropped.has(p.id) || files.some(x => x.id === p.id)) return;
    // The app knows a few languages that YouTube doesn't have. They stay in the list, and nobody has to do anything about them.
    files.push({ file, code, id: p.id, lost: !code && !!p.language, state: !code && p.language ? T("noLanguageTitle") : "", kind: "" });
    if (!running) { note = null; open = true; }
    draw();
  }
  function forget(x) { if (x.id) { dropped.add(x.id); say({ do: "done", id: x.id }); } }

  async function add(list) {
    let wrong = null;
    for (const f of list) {
      if (/\.(ass|ssa)$/i.test(f.name)) { wrong = T("wrongAss"); continue; }
      if (!GOOD.test(f.name)) { wrong = T("wrongFile", f.name); continue; }
      if (files.some(x => x.file.name === f.name && x.file.size === f.size)) continue;
      // The words are only read to find out the language, here in the browser.
      const text = f.size < 8e6 ? await f.text() : "";
      const code = L.fromName(f.name) || await L.fromText(text);
      files.push({ file: f, code, state: "", kind: "" });
    }
    note = wrong ? { kind: "warn", text: wrong } : null;
    draw();
  }

  function chooser(small) {
    const input = el("input", { type: "file", multiple: true, accept: ".ytt,.srv3,.srt,.vtt,.sbv,.ttml", style: "display:none", onchange: e => { add([...e.target.files]); e.target.value = ""; } });
    const b = small ? el("button.drop.small", { type: "button", text: T("moreFiles") }) : el("button.drop", { type: "button" }, el("b", { text: T("dropHere") }), el("span", { text: T("dropMore") }));
    b.addEventListener("click", () => input.click());
    return el("div", {}, b, input);
  }

  function languages(x) {
    const names = L.codes.map(c => [c, L.name(c, ui)]).sort((a, b) => a[1].localeCompare(b[1], ui));
    const s = el(x.code || x.lost ? "select" : "select.ask", { "aria-label": T("whichLanguage"), onchange: e => { x.code = e.target.value; x.state = ""; draw(); } }, el("option", { value: "", text: T("whichLanguage") }), ...names.map(([c, n]) => el("option", { value: c, text: n })));
    s.value = x.code;
    return s;
  }

  function fileRow(x) {
    return el("li", {},
      el("div.row", {}, el("div.file", { text: x.id ? x.file.name.replace(/\.ytt$/, "") : x.file.name, title: x.file.name }), x.id ? el("span.from", { text: T("fromApp") }) : null, running ? null : el("button.x", { type: "button", title: T("remove"), "aria-label": T("remove"), text: "\u2715", onclick: () => { files = files.filter(y => y !== x); forget(x); draw(); } })),
      running || x.kind === "good" ? el("div.state", { text: L.name(x.code, ui) }) : languages(x),
      x.state ? el("div.state" + (x.kind ? "." + x.kind : ""), { text: x.state, role: "status" }) : null);
  }

  /** Titles have a part and a button of their own, because YouTube shows them to everybody right away. */
  function titlePart() {
    const left = titles.list.filter(t => t.kind !== "good"), box = el("div.titles" + (files.length ? "" : ".first"), {},
      el("div.row", {}, el("b", { text: T("titles") }), el("span.from", { text: T("fromApp") }), running ? null : el("button.x", { type: "button", title: T("remove"), "aria-label": T("remove"), text: "\u2715", onclick: () => { forget(titles); titles = null; draw(); } })),
      el("ul", {}, ...titles.list.map(t => el("li" + (t.kind === "now" ? ".now" : ""), {}, el("div.row", {}, el("div.lang", { text: L.name(t.code, ui) }), el("div.file", { text: t.title, title: t.title + (t.about ? "\n\n" + t.about : "") }), t.state ? el("div.state" + (t.kind ? "." + t.kind : ""), { text: t.state, role: "status" }) : null)))));
    if (!running && left.length) box.append(el("p.hint", { text: T("titlesHint") }), el("button.go" + (files.some(x => x.kind !== "good") ? ".plain" : ""), { type: "button", text: left.length === 1 ? T("titlesGoOne") : T("titlesGo", left.length), onclick: runTitles }));
    return box;
  }

  function message(n) {
    const box = el("div.note" + (n.kind ? "." + n.kind : ""), { role: n.kind === "bad" ? "alert" : "status" });
    if (n.title) box.append(el("b", { text: n.title }));
    box.append(document.createTextNode(n.text || ""));
    if (n.steps) box.append(el("ol", {}, ...n.steps.map(s => el("li", { text: s, style: "padding:1px 0;border:0" }))));
    return box;
  }

  function body() {
    const m = el("main");
    if (note) m.append(message(note));
    if (question) {
      m.append(message({ kind: "warn", title: question.title, text: question.text }), el("div.two", {},
        el("button.go.plain", { type: "button", text: T("leaveIt"), onclick: () => question.answer(false) }), el("button.go", { type: "button", text: T("replaceIt"), onclick: () => question.answer(true) })));
      return m;
    }
    if (!S.onPage()) {
      m.append(message({ title: T("goTitle"), text: S.videoId() ? T("goSubtitles") : T("goVideo") }));
      if (S.videoId()) m.append(el("button.go", { type: "button", text: T("goButton"), onclick: () => { location.href = "/video/" + S.videoId() + "/translations"; } }));
      return m;
    }
    if (!running && !files.length && !titles) { m.append(chooser(false)); if (linked) m.append(el("p.hint.app", { text: T("appThere") })); m.append(el("p.hint", { text: T("private") })); return m; }
    if (files.length && running !== "titles") m.append(el("ul", {}, ...files.map(fileRow)));
    if (titles && running && running !== "subtitles") m.append(titlePart());
    if (running) { m.append(el("button.go.plain", { type: "button", text: T("stop"), onclick: () => S.halt() })); return m; }
    m.append(chooser(true));
    const left = files.filter(x => x.kind !== "good" && (x.code || !x.lost));
    if (left.length) {
      // Nobody wants to press Publish fifty times. As drafts nothing is public by accident either.
      if (!chosen) how = left.length > 3 ? "draft" : "me";
      const choice = (value, text) => el("label", {}, el("input", { type: "radio", name: "how", value, checked: how === value, onchange: () => { how = value; chosen = true; } }), el("span", { text }));
      m.append(el("div.how", {}, choice("me", T("howMe")), choice("draft", T("howDraft")), choice("publish", T("howPublish"))));
      m.append(el("button.go", { type: "button", disabled: left.some(x => !x.code), text: left.some(x => !x.code) ? T("needLanguage") : left.length === 1 ? T("goOne") : T("goMany", left.length), onclick: run }));
    }
    if (titles) m.append(titlePart());
    return m;
  }

  function draw() {
    if (view) view.remove();
    const here = /^\/video\/|^\/channel\/[^/]+\/translations/.test(location.pathname);
    if (!open) { view = here || running ? el("button.pill", { type: "button", onclick: () => { open = true; draw(); } }, logo(), T("button")) : null; if (view) root.append(view); return; }
    const head = el("header", {}, logo(), el("b", { text: "ColorSubs" }), el("button.x", { type: "button", title: T("close"), "aria-label": T("close"), text: "\u2013", onclick: () => { open = false; draw(); } }));
    view = el("section.win" + (running ? ".low" : ""), { "aria-label": "ColorSubs" }, head, body());
    if (place) { view.style.left = place.x + "px"; view.style.top = place.y + "px"; view.style.right = view.style.bottom = "auto"; }
    head.addEventListener("pointerdown", grab);
    view.addEventListener("dragover", e => { e.preventDefault(); const d = root.querySelector(".drop"); if (d) d.classList.add("on"); });
    view.addEventListener("dragleave", () => { const d = root.querySelector(".drop"); if (d) d.classList.remove("on"); });
    view.addEventListener("drop", e => { e.preventDefault(); e.stopPropagation(); if (!running && S.onPage()) add([...e.dataTransfer.files]); });
    root.append(view);
    // What needs an answer, or is being worked on, may be further down in the list.
    const open_ = root.querySelector("select.ask, .titles li.now");
    if (open_) open_.scrollIntoView({ block: "nearest" });
  }

  function grab(e) {
    if (e.target.closest("button")) return;
    const r = view.getBoundingClientRect(), dx = e.clientX - r.left, dy = e.clientY - r.top;
    const move = m => { place = { x: Math.max(4, Math.min(innerWidth - r.width - 4, m.clientX - dx)), y: Math.max(4, Math.min(innerHeight - 60, m.clientY - dy)) }; view.style.left = place.x + "px"; view.style.top = place.y + "px"; view.style.right = view.style.bottom = "auto"; };
    const up = () => { removeEventListener("pointermove", move); removeEventListener("pointerup", up); };
    addEventListener("pointermove", move); addEventListener("pointerup", up);
  }

  let always = null;
  function ask(code) {
    if (always !== null) return Promise.resolve(always);
    return new Promise(done => {
      question = { title: T("haveTitle", L.name(code, ui)), text: T("haveText"), answer: yes => { question = null; draw(); done(yes); } };
      open = true;
      draw();
    });
  }

  /** What to do by hand when something on the page couldn't be found. */
  function helpFor(step) {
    if (step === "editor-open") return { kind: "warn", title: T("openTitle"), text: T("openText") };
    if (step === "no-language") return { kind: "bad", title: T("noLanguageTitle"), text: T("noLanguageText") };
    if (step === "title-refused") return { kind: "bad", title: T("titleRefusedTitle"), text: T("titleRefusedText") };
    if (step === "title") return { kind: "bad", title: T("lostTitle"), text: T("titleLostText") };
    if (step === "refused") return { kind: "bad", title: T("refusedTitle"), text: T("refusedText") };
    return { kind: "bad", title: T("lostTitle"), text: T("lostText"), steps: [T("hand1"), T("hand2"), T("hand3"), T("hand4")] };
  }

  /** YouTube wants to know the language of the video first, and only the person knows it. */
  async function firstLanguage() {
    if (!S.asksLanguage()) return;
    note = { kind: "warn", title: T("videoLanguageTitle"), text: T("videoLanguageText") };
    draw();
    await S.until(() => S.listIsThere(), "add-language", 600000);
    note = null;
  }

  async function runTitles() {
    running = "titles"; note = null;
    S.begin();
    let good = 0, bad = null, yes = null;
    // One question for all languages. Nobody wants to answer it eighty times.
    const askOnce = () => yes !== null ? Promise.resolve(yes) : new Promise(done => {
      question = { title: T("titlesHaveTitle"), text: T("titlesHaveText"), answer: a => { question = null; yes = a; draw(); done(a); } };
      open = true;
      draw();
    });
    try {
      await firstLanguage();
      for (const t of titles.list.filter(x => x.kind !== "good")) {
        const step = { language: T("sayLanguage"), open: T("sayOpen"), title: T("sayPublish") };
        try {
          const r = await S.bringTitle(t, askOnce, k => { t.state = step[k]; t.kind = "now"; draw(); });
          t.state = r === "done" ? T("done") : r === "original" ? T("titleOriginal") : T("skipped");
          t.kind = r === "left" ? "" : "good";
          if (r === "done") good++;
        } catch (e) {
          if (e instanceof S.Stopped) { t.state = T("stopped"); t.kind = ""; throw e; }
          t.state = e.step === "no-language" ? T("noLanguageTitle") : T("failed"); t.kind = "bad";
          bad = helpFor(e.step);
          // A language that YouTube doesn't have, or a title it doesn't like, is no reason to leave the others.
          if (e.step !== "no-language" && e.step !== "title-refused") break;
        }
      }
      if (!bad) { titles.over = true; forget(titles); }
      note = bad || (good ? { kind: "good", title: good === 1 ? T("titlesDoneOne") : T("titlesDone", good), text: T("titlesAfter") } : null);
    } catch (e) {
      if (!(e instanceof S.Stopped)) note = helpFor(e.step);
    }
    running = false; question = null;
    draw();
  }

  async function run() {
    running = "subtitles"; note = null; always = null;
    S.begin();
    let good = 0, none = null;
    try {
      await firstLanguage();
      for (const x of files.filter(f => f.kind !== "good" && f.code)) {
        const say = (key, kind = "now") => { x.state = T(key); x.kind = kind; draw(); };
        try {
          const step = { language: "sayLanguage", open: "sayOpen", file: "sayFile" };
          if (!(await S.bring(x.file, x.code, ask, k => say(step[k])))) { say("skipped", ""); continue; }
          if (how === "me") {
            note = { title: T("checkTitle"), text: T("checkText") };
            say("sayWait");
            const pressed = await S.finished();
            note = null;
            say(pressed ? "done" : "closed", pressed ? "good" : "");
            if (pressed) { good++; forget(x); }
          } else {
            say(how === "draft" ? "sayDraft" : "sayPublish");
            await (how === "draft" ? S.draftIt() : S.publishIt());
            say(how === "draft" ? "doneDraft" : "done", "good");
            good++;
            forget(x);
          }
        } catch (e) {
          if (e instanceof S.Stopped) { x.state = T("stopped"); x.kind = ""; throw e; }
          // One language that YouTube doesn't have is no reason to leave the others.
          if (e.step === "no-language") { x.state = T("noLanguageTitle"); x.kind = "bad"; none = helpFor(e.step); continue; }
          x.state = T("failed"); x.kind = "bad";
          note = helpFor(e.step);
          break;
        }
      }
      if (!note && none) note = none;
      if (!note && good) note = { kind: "good", title: good === 1 ? T("allOne") : T("allMany", good), text: how === "draft" ? T("afterDraft") : T("afterPublish") };
    } catch (e) {
      if (!(e instanceof S.Stopped)) note = helpFor(e.step);
    }
    running = false; question = null;
    draw();
  }

  // YouTube Studio changes pages without loading them again.
  let last = "";
  function look() {
    if (location.pathname === last) return;
    const video = p => (/^\/video\/([\w-]+)/.exec(p) || [])[1];
    // What came from the app still waits for the right video. Files that were dropped in belong to the video that was open.
    if (last && video(last) !== video(location.pathname) && !running) { files = files.filter(x => x.id && x.kind !== "good"); if (titles && titles.over) titles = null; note = null; }
    last = location.pathname;
    draw();
  }
  document.documentElement.append(host);
  look();
  connect();
  setInterval(() => { look(); connect(); }, 700);
  addEventListener("beforeunload", e => { if (running) e.preventDefault(); });
})();
