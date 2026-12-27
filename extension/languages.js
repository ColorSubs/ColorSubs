// Which language is it? YouTube knows every language by a short code that is the same for everybody, whatever language their YouTube is in.
"use strict";

const ColorSubsLanguages = (() => {
  // The codes on YouTube's own list. The names come from the browser, in the language of the person.
  const codes = ("af sq am ar hy as ay az bn eu be bh bs br bg my ca zh zh-CN zh-HK zh-Hans zh-TW zh-Hant yue co hr cs da nl en en-AU en-CA en-IN en-IE en-GB en-US eo et ee fo fil fi fr fr-BE fr-CA fr-FR fr-CH " +
    "gl lg ka de de-AT de-DE de-CH el gn gu ht ha haw iw hi hu is ig id ga it ja jv kn kk km rw tlh ko ku ky lo la lv ln lt lb mk mg ms ml mt mi mr mn ne no nso or om ps fa pl pt pt-BR pt-PT pa qu ro rm ru " +
    "sm sa gd sr sr-Cyrl sr-Latn sn scn sd si sk sl so st es es-419 es-MX es-ES es-US su sw sv tg ta tt te th bo ti tr tk uk ur ug uz vi cy fy wo xh yi yo zu").split(" ");

  // The names that the ColorSubs app puts into its files: "My video (Icelandic).ytt"
  const app = {
    Afrikaans: "af", Albanian: "sq", Amharic: "am", Arabic: "ar", Armenian: "hy", Azerbaijani: "az", Basque: "eu", Belarusian: "be", Bengali: "bn", Bosnian: "bs", Bulgarian: "bg", Burmese: "my", Catalan: "ca",
    "Chinese (simplified)": "zh-Hans", "Chinese (traditional)": "zh-Hant", Croatian: "hr", Czech: "cs", Danish: "da", Dutch: "nl", English: "en", Esperanto: "eo", Estonian: "et", Faroese: "fo", Filipino: "fil", Finnish: "fi",
    French: "fr", Galician: "gl", Georgian: "ka", German: "de", Greek: "el", Gujarati: "gu", Hebrew: "iw", Hindi: "hi", Hungarian: "hu", Icelandic: "is", Indonesian: "id", Irish: "ga", Italian: "it", Japanese: "ja", Javanese: "jv",
    Kannada: "kn", Kazakh: "kk", Khmer: "km", Korean: "ko", Kurdish: "ku", Kyrgyz: "ky", Lao: "lo", Latvian: "lv", Lithuanian: "lt", Luxembourgish: "lb", Macedonian: "mk", Malay: "ms", Malayalam: "ml", Maltese: "mt", Marathi: "mr",
    Mongolian: "mn", Nepali: "ne", Norwegian: "no", "Norwegian Nynorsk": "no", Persian: "fa", Polish: "pl", Portuguese: "pt", Punjabi: "pa", Romanian: "ro", Russian: "ru", Serbian: "sr", Sinhala: "si", Slovak: "sk", Slovenian: "sl",
    Somali: "so", Spanish: "es", Swahili: "sw", Swedish: "sv", Tamil: "ta", Telugu: "te", Thai: "th", Turkish: "tr", Ukrainian: "uk", Urdu: "ur", Uzbek: "uz", Vietnamese: "vi", Welsh: "cy", Yiddish: "yi", Zulu: "zu"
  };
  const same = { he: "iw", nb: "no", "zh-cn": "zh-Hans", "zh-tw": "zh-Hant", "zh_hant": "zh-Hant", "zh_hans": "zh-Hans", tl: "fil", in: "id", ji: "yi" };

  /** A code the way YouTube writes it, or "" when YouTube doesn't have it. */
  function known(code) {
    if (!code) return "";
    const low = String(code).toLowerCase();
    if (same[low]) return same[low];
    return codes.find(c => c.toLowerCase() === low.replace("_", "-")) || codes.find(c => c.toLowerCase() === low.split(/[-_]/)[0]) || "";
  }

  /** What the name of a file says: "Video (Icelandic).ytt", "Video.is.srt" or "Video_is.srt". */
  function fromName(name) {
    const bare = name.replace(/\.[a-z0-9]+$/i, "").trim();
    // The longest name first, because "Chinese (simplified)" has brackets of its own.
    for (const n of Object.keys(app).sort((a, b) => b.length - a.length)) if (bare.toLowerCase().endsWith("(" + n.toLowerCase() + ")")) return app[n];
    // Only after a dot, a line or a bracket. "What is.srt" isn't Icelandic.
    const end = /[._(]([a-z]{2,3}(?:[-_][a-z]{2,4})?)\)?$/i.exec(bare);
    if (end) return known(end[1]);
    return "";
  }

  /** Only the words of a subtitle file, without times and codes. */
  function words(text) {
    return text.replace(/<head>[\s\S]*?<\/head>/, " ").replace(/<[^>]*>/g, " ").replace(/^\uFEFF?WEBVTT.*$/m, " ").replace(/^\s*\d+\s*$/gm, " ").replace(/^.*-->.*$/gm, " ")
      .replace(/&amp;/g, "&").replace(/&lt;/g, "<").replace(/&gt;/g, ">").replace(/&#?\w+;/g, " ").replace(/[\u200B-\u200F\uFEFF]/g, "").replace(/\s+/g, " ").trim();
  }

  /** What the browser thinks when it reads the words. It does that by itself, nothing is sent. */
  async function fromText(text) {
    const say = words(text).slice(0, 4000);
    if (say.length < 12) return "";
    try {
      const api = (globalThis.browser || globalThis.chrome).i18n;
      const found = await new Promise(done => { const p = api.detectLanguage(say, done); if (p && p.then) p.then(done, () => done(null)); });
      const best = found && found.languages && [...found.languages].sort((a, b) => b.percentage - a.percentage)[0];
      return best && best.language !== "und" && best.percentage >= 50 ? known(best.language) : "";
    } catch (e) { return ""; }
  }

  // Some browsers have no name for these.
  const rare = { bo: "Tibetan", scn: "Sicilian", tlh: "Klingon" };
  function name(code, ui) {
    try {
      const n = new Intl.DisplayNames([ui || "en"], { type: "language", languageDisplay: "standard" }).of(code === "iw" ? "he" : code);
      return n === code ? rare[code] || n : n;
    } catch (e) { return rare[code] || code; }
  }

  return { codes, known, fromName, fromText, words, name };
})();

if (typeof module !== "undefined") module.exports = ColorSubsLanguages;
