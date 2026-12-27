// Goes through the steps of YouTube Studio's subtitles page, like a person would. Everything it looks for has a fixed name on the page, so it works in every language.
"use strict";

const ColorSubsStudio = (() => {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const seen = e => !!e && e.getClientRects().length > 0;
  const all = (what, at) => [...(at || document).querySelectorAll(what)];
  const one = (what, at) => all(what, at).find(seen) || null;
  const off = b => !b || b.hasAttribute("disabled") || b.getAttribute("aria-disabled") === "true";

  /** Something on the page wasn't there in time. "step" says which one, so the panel can explain what to do by hand. */
  class Stuck extends Error { constructor(step) { super(step); this.step = step; } }
  class Stopped extends Error { }

  let stop = false;
  function check() { if (stop) throw new Stopped(); }

  async function until(look, step, ms = 15000) {
    const end = Date.now() + ms;
    for (;;) {
      check();
      const found = look();
      if (found) return found;
      if (Date.now() > end) throw new Stuck(step);
      await sleep(120);
    }
  }

  const videoId = () => (/^\/video\/([\w-]{6,})/.exec(location.pathname) || [])[1] || "";
  const onPage = () => /^\/video\/[\w-]{6,}\/translations/.test(location.pathname);

  // YouTube leaves windows from before in the page, only hidden. The one that can be seen is the right one.
  const opened = what => all(what).find(e => all("tp-yt-paper-dialog", e).some(seen)) || null;
  const editor = () => opened("ytve-captions-editor-modal");
  const uploader = () => opened("ytve-captions-editor-upload-dialog");
  const titleEditor = () => opened("ytgn-metadata-editor");
  const publish = () => { const m = editor(); return m && one("#publish-button", m); };
  const menuItem = id => all('tp-yt-paper-item[test-id="' + id + '"]').find(seen) || null;

  /** Before anything else, YouTube wants to know the language of the video. That is up to the person. */
  const asksLanguage = () => onPage() && one("ytgn-video-translations-section #no-language #language-input");
  const listIsThere = () => one("ytgn-video-translations-list") && one("#add-translations-button");

  async function closeMenu() {
    if (!all("ytcp-text-menu tp-yt-paper-dialog").some(seen)) return;
    for (const t of [document.activeElement, one("ytcp-text-menu tp-yt-paper-dialog"), document.body]) {
      if (t) t.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", code: "Escape", keyCode: 27, which: 27, bubbles: true, composed: true }));
      await sleep(250);
      if (!all("ytcp-text-menu tp-yt-paper-dialog").some(seen)) return;
    }
  }

  let names = null;
  async function openList() {
    const add = await until(() => { const b = listIsThere(); return b && !off(b) ? b : null; }, "add-language");
    add.click();
    await until(() => menuItem("en"), "add-language", 8000);
    // What every language is called on this page. The rows of the table only have these names.
    names = new Map(all("tp-yt-paper-item[test-id]").filter(seen).map(e => [e.innerText.trim(), e.getAttribute("test-id")]));
  }

  /** The code of a row: "English (video language)" is "en", and "English (United Kingdom)" is "en-GB". */
  function codeOf(row) {
    const cell = row.querySelector(".tablecell-language");
    const text = cell ? cell.innerText.trim().split("\n")[0].trim() : "";
    return names.get(text) || names.get(text.replace(/\s*[(\uFF08][^()\uFF08\uFF09]*[)\uFF09]\s*$/, "")) || "";
  }
  /** YouTube's own automatic subtitles have a little lock in their row. */
  const automatic = row => all("ytgn-video-translation-cell-metadata yt-icon", row).some(i => /(^|:)lock$/.test(i.getAttribute("icon") || "") && seen(i));
  /** There can be two rows with the same language: the automatic one, and the one of the person. That one counts. */
  function rowOf(code) {
    const rows = all("ytgn-video-translation-row").filter(r => seen(r) && codeOf(r) === code);
    return rows.find(r => !automatic(r)) || rows[0] || null;
  }

  function hover(row, over, what = "captions") {
    const cell = row.querySelector("ytgn-video-translation-cell-" + what);
    for (const t of [row, row.querySelector("#row-container"), cell, cell && cell.querySelector("." + what + "-hover-cell-container"), cell && cell.querySelector("ytgn-video-translation-hover-cell"), cell && cell.querySelector("#cell-container")])
      if (t) for (const e of over ? ["mouseenter", "mouseover", "mousemove"] : ["mouseleave", "mouseout"]) t.dispatchEvent(new MouseEvent(e, { bubbles: !/enter|leave/.test(e), composed: true, view: window }));
  }

  /** The buttons of a row are only there while the mouse is over it. */
  async function buttonsOf(row) {
    const cell = row.querySelector("ytgn-video-translation-cell-captions");
    if (!cell) throw new Stuck("row");
    return until(() => {
      const b = one("#captions-add, #captions-edit", cell);
      if (b) return b;
      hover(row, true);
      return null;
    }, "row", 9000);
  }

  function give(input, file) {
    const t = new DataTransfer();
    t.items.add(file);
    input.files = t.files;
    input.dispatchEvent(new Event("input", { bubbles: true, composed: true }));
    input.dispatchEvent(new Event("change", { bubbles: true, composed: true }));
  }

  /** The row of a language. When there is none yet, the language is added. */
  async function rowFor(code) {
    await openList();
    let row = rowOf(code);
    if (row) { await closeMenu(); return row; }
    const item = menuItem(code);
    if (!item) { await closeMenu(); throw new Stuck("no-language"); }
    item.click();
    row = await until(() => rowOf(code), "add-language");
    await closeMenu();
    return row;
  }

  /**
   * Brings one file up to the point where only "Publish" is left.
   * ask(code): YouTube already has subtitles in this language. Returns true to replace them, false to leave them.
   * say(step): what happens right now.
   */
  async function bring(file, code, ask, say) {
    if (editor()) throw new Stuck("editor-open");
    say("language");
    const row = await rowFor(code);
    say("open");
    const button = await buttonsOf(row);
    if (button.id === "captions-edit") {
      // The automatic ones stay where they are, so there is only a question when somebody's own work would be gone.
      if (!automatic(row) && !(await ask(code))) { hover(row, false); return false; }
      check();
      (await buttonsOf(rowOf(code) || row)).click();
      // "This will overwrite your existing caption." The person has just said yes to that.
      await until(() => {
        const yes = one("ytcp-confirmation-dialog #confirm-button");
        if (yes) yes.click();
        return editor();
      }, "editor");
      const more = await until(() => editor() && one("#choose-upload-file, #more-actions-menu", editor()), "upload");
      if (more.id === "more-actions-menu") {
        await sleep(400);
        more.click();
        (await until(() => menuItem("upload"), "upload")).click();
      } else more.click();
    } else {
      button.click();
      (await until(() => editor() && one("#choose-upload-file", editor()), "upload")).click();
    }
    hover(row, false);
    say("file");
    const box = await until(uploader, "upload");
    const timed = one('tp-yt-paper-radio-button[name="with-timing"]', box);
    if (timed && timed.getAttribute("aria-checked") !== "true") { timed.click(); await sleep(200); }
    give(await until(() => box.querySelector("input#captions-file-loader, input[type=file]"), "upload"), file);
    await until(() => !uploader(), "refused", 12000);
    await until(() => !off(publish()), "refused", 12000);
    await sleep(500);
    return true;
  }

  /** The buttons for the title of a row. They are only there while the mouse is over it. */
  async function titleCell(row) {
    const cell = row.querySelector("ytgn-video-translation-cell-metadata");
    if (!cell) throw new Stuck("title");
    await until(() => {
      if (one("#metadata-add, #metadata-edit", cell)) return true;
      hover(row, true, "metadata");
      return false;
    }, "title", 9000);
    await sleep(200);
    return cell;
  }

  function write(box, text) {
    box.value = text;
    box.dispatchEvent(new Event("input", { bubbles: true, composed: true }));
    box.dispatchEvent(new Event("change", { bubbles: true, composed: true }));
  }

  /**
   * Publishes the title and the description in one language. YouTube has no drafts for them.
   * ask(): there is a translation already. Returns "done", "left" when the old one should stay, or "original".
   */
  async function bringTitle(t, ask, say) {
    // The window from before may still be closing.
    for (let i = 0; i < 25 && titleEditor(); i++) await sleep(120);
    if (editor() || titleEditor()) throw new Stuck("editor-open");
    say("language");
    const row = await rowFor(t.code);
    say("open");
    let cell = await titleCell(row);
    // Only a translation can be deleted. A title without that button is the real one, and nobody may touch that.
    if (one("#metadata-edit", cell)) {
      if (!one("#metadata-delete", cell)) { hover(row, false, "metadata"); return "original"; }
      if (!(await ask())) { hover(row, false, "metadata"); return "left"; }
      check();
      cell = await titleCell(rowOf(t.code) || row);
      if (one("#metadata-edit", cell) && !one("#metadata-delete", cell)) return "original";
    }
    one("#metadata-add, #metadata-edit", cell).click();
    hover(row, false, "metadata");
    say("title");
    const box = await until(titleEditor, "title");
    const leave = async () => { const b = one("#dismiss-button, #cancel-button", box); if (b) b.click(); for (let i = 0; i < 40 && titleEditor(); i++) await sleep(120); };
    try {
      const title = await until(() => box.querySelector("#translated-title textarea"), "title"), about = await until(() => box.querySelector("#translated-description textarea"), "title");
      // YouTube fills in what is there already, and that takes a moment.
      await sleep(500);
      if (title.value === t.title && about.value === t.about) { await leave(); return "done"; }
      write(title, t.title);
      write(about, t.about);
      const go = await until(() => { const b = one("#publish-button", box); return !off(b) && title.value === t.title ? b : null; }, "title-refused", 6000);
      check();
      go.click();
    } catch (e) { await leave(); throw e; }
    await until(() => !titleEditor(), "save", 60000);
    await sleep(500);
    return "done";
  }

  /** Waits for the person to press "Publish" or to close the editor. */
  async function finished() {
    let pressed = false;
    const b = publish();
    const mark = () => { pressed = true; };
    if (b) b.addEventListener("click", mark, true);
    try { while (editor()) { check(); await sleep(250); } } finally { if (b) b.removeEventListener("click", mark, true); }
    await sleep(600);
    return pressed;
  }

  async function publishIt() {
    (await until(() => { const b = publish(); return b && !off(b) ? b : null; }, "save")).click();
    // YouTube closes the editor by itself when it is done.
    await until(() => !editor(), "save", 60000);
    await sleep(700);
  }

  /** "Save draft" would leave the editor open. Closing it asks what to do with the changes, and then both happens at once. */
  async function draftIt() {
    const m = editor();
    (await until(() => one("#close-button", m), "save")).click();
    const yes = await until(() => !editor() ? "closed" : one('ytve-captions-editor-exit-confirmation-dialog ytcp-button[type="filled"]'), "save", 8000);
    if (yes !== "closed") yes.click();
    await until(() => !editor(), "save", 60000);
    await sleep(700);
  }
  return { Stuck, Stopped, onPage, videoId, editor, publish, asksLanguage, listIsThere, bring, bringTitle, finished, publishIt, draftIt, until, begin() { stop = false; names = null; }, halt() { stop = true; } };
})();
