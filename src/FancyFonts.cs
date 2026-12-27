using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace YTColorSubtitles
{
    /// <summary>A "font" made of special letters. Unicode has whole alphabets that look like another font.</summary>
    public class FancyFont
    {
        /// <summary>The name in the subtitle file, like "Fancy Script".</summary>
        public string Name;
        /// <summary>A normal font that looks a bit like it, for the text box, where the letters stay normal letters.</summary>
        public string Look;
        /// <summary>Where the alphabets start. 0 means that there are none, and the normal characters stay.</summary>
        public int Upper, Lower, Digits;
        /// <summary>Characters that aren't in the row: pairs of the normal and the special one.</summary>
        public string Other = "";
        /// <summary>26 letters with spaces between them, for alphabets that are picked together from other languages. Capitals use the same ones unless they have their own.</summary>
        public string Letters, Capitals;
        /// <summary>A mark that goes on every letter and number, like a line through it.</summary>
        public string Mark = "";
        /// <summary>The heading it stands under in the list.</summary>
        public string Group = FancyFonts.Alphabets;
        /// <summary>True when an accent can be put on the special letter.</summary>
        public bool Accents = true;
        /// <summary>True for letters with fine lines or holes. Made bold, they would run full and be unreadable.</summary>
        public bool NeverBold;

        public string Label { get { return Name.Substring(FancyFonts.Prefix.Length); } }
    }

    /// <summary>
    /// YouTube has only seven caption fonts. These look like more fonts and work everywhere, because they are characters of their own.
    /// In the subtitle file and in the text box the text stays normal. The letters are changed when it is shown or exported.
    /// </summary>
    public static class FancyFonts
    {
        public const string Prefix = "Fancy ";
        public const string Alphabets = "Special letters", Marks = "With lines and dots", Fun = "Just for fun";

        private static FancyFont Marked(string name, string mark) { return new FancyFont { Name = Prefix + name, Look = "Segoe UI", Mark = mark, Group = Marks }; }
        private static FancyFont Funny(string name, string look, string letters, string capitals = null) { return new FancyFont { Name = Prefix + name, Look = look, Letters = letters, Capitals = capitals, Accents = false, Group = Fun }; }

        public static readonly FancyFont[] All =
        {
            new FancyFont { Name = "Fancy Script", Look = "Segoe Script", Upper = 0x1D4D0, Lower = 0x1D4EA, Digits = 0x1D7CE },
            new FancyFont { Name = "Fancy Gothic", Look = "Old English Text MT, Segoe Print", Upper = 0x1D56C, Lower = 0x1D586, Digits = 0x1D7CE },
            // Some outline letters had their own place in Unicode long before the rest came.
            new FancyFont { Name = "Fancy Outline", Look = "Segoe UI Light", Upper = 0x1D538, Lower = 0x1D552, Digits = 0x1D7D8, Other = "C\u2102H\u210DN\u2115P\u2119Q\u211AR\u211DZ\u2124", NeverBold = true },
            // The thin versions have letters with their own place too.
            new FancyFont { Name = "Fancy Thin script", Look = "Segoe Script", Upper = 0x1D49C, Lower = 0x1D4B6, Digits = 0x1D7E2, Other = "B\u212CE\u2130F\u2131H\u210BI\u2110L\u2112M\u2133R\u211Be\u212Fg\u210Ao\u2134", NeverBold = true },
            new FancyFont { Name = "Fancy Thin gothic", Look = "Old English Text MT, Segoe Print", Upper = 0x1D504, Lower = 0x1D51E, Digits = 0x1D7E2, Other = "C\u212DH\u210CI\u2111R\u211CZ\u2128", NeverBold = true },
            new FancyFont { Name = "Fancy Typewriter", Look = "Consolas", Upper = 0x1D670, Lower = 0x1D68A, Digits = 0x1D7F6 },
            new FancyFont { Name = "Fancy Book", Look = "Cambria", Upper = 0x1D400, Lower = 0x1D41A, Digits = 0x1D7CE },
            new FancyFont { Name = "Fancy Book italic", Look = "Cambria", Upper = 0x1D434, Lower = 0x1D44E, Other = "h\u210E" },
            new FancyFont { Name = "Fancy Elegant", Look = "Georgia", Upper = 0x1D468, Lower = 0x1D482, Digits = 0x1D7CE },
            new FancyFont { Name = "Fancy Clean", Look = "Segoe UI", Upper = 0x1D5A0, Lower = 0x1D5BA, Digits = 0x1D7E2 },
            new FancyFont { Name = "Fancy Clean slanted", Look = "Segoe UI Light", Upper = 0x1D608, Lower = 0x1D622, Digits = 0x1D7E2 },
            new FancyFont { Name = "Fancy Strong", Look = "Segoe UI Black", Upper = 0x1D5D4, Lower = 0x1D5EE, Digits = 0x1D7EC },
            new FancyFont { Name = "Fancy Slanted", Look = "Segoe UI Semibold", Upper = 0x1D63C, Lower = 0x1D656, Digits = 0x1D7EC },
            new FancyFont { Name = "Fancy Small capitals", Look = "Segoe UI",
                Other = "a\u1D00b\u0299c\u1D04d\u1D05e\u1D07f\uA730g\u0262h\u029Ci\u026Aj\u1D0Ak\u1D0Bl\u029Fm\u1D0Dn\u0274o\u1D0Fp\u1D18q\u01EBr\u0280s\uA731t\u1D1Bu\u1D1Cv\u1D20w\u1D21y\u028Fz\u1D22\u00E6\u1D01\u00F0\u1D06" },
            new FancyFont { Name = "Fancy Tiny", Look = "Segoe UI Light", Accents = false,
                Letters = "\u1D43 \u1D47 \u1D9C \u1D48 \u1D49 \u1DA0 \u1D4D \u02B0 \u2071 \u02B2 \u1D4F \u02E1 \u1D50 \u207F \u1D52 \u1D56 \u1D60 \u02B3 \u02E2 \u1D57 \u1D58 \u1D5B \u02B7 \u02E3 \u02B8 \u1DBB",
                Capitals = "\u1D2C \u1D2E \u1D9C \u1D30 \u1D31 \u1DA0 \u1D33 \u1D34 \u1D35 \u1D36 \u1D37 \u1D38 \u1D39 \u1D3A \u1D3C \u1D3E \u1D60 \u1D3F \u02E2 \u1D40 \u1D41 \u2C7D \u1D42 \u02E3 \u02B8 \u1DBB",
                Other = "0\u20701\u00B92\u00B23\u00B34\u20745\u20756\u20767\u20778\u20789\u2079" },
            new FancyFont { Name = "Fancy Bubbles", Look = "Comic Sans MS", Upper = 0x24B6, Lower = 0x24D0, Other = "0\u24EA1\u24602\u24613\u24624\u24635\u24646\u24657\u24668\u24679\u2468", Accents = false, NeverBold = true },
            new FancyFont { Name = "Fancy Dark bubbles", Look = "Segoe UI Black", Upper = 0x1F150, Lower = 0x1F150, Other = "0\u24FF1\u27762\u27773\u27784\u27795\u277A6\u277B7\u277C8\u277D9\u277E", Accents = false, NeverBold = true },
            new FancyFont { Name = "Fancy Boxes", Look = "Segoe UI Symbol", Upper = 0x1F130, Lower = 0x1F130, Accents = false, NeverBold = true },
            new FancyFont { Name = "Fancy Dark boxes", Look = "Segoe UI Black", Upper = 0x1F170, Lower = 0x1F170, Accents = false, NeverBold = true },
            new FancyFont { Name = "Fancy Brackets", Look = "Segoe UI Symbol", Upper = 0x249C, Lower = 0x249C, Other = "1\u24742\u24753\u24764\u24775\u24786\u24797\u247A8\u247B9\u247C", Accents = false, NeverBold = true },
            new FancyFont { Name = "Fancy Wide", Look = "Verdana", Upper = 0xFF21, Lower = 0xFF41, Digits = 0xFF10, Other = "!\uFF01?\uFF1F", Accents = false },

            Marked("Crossed out", "\u0336"), Marked("Wavy line", "\u0334"), Marked("Double underline", "\u0333"), Marked("Line above", "\u0305"),
            Marked("Dots below", "\u0324"), Marked("Dots above", "\u0308"), Marked("Rings", "\u030A"), Marked("Zigzag", "\u033E"), Marked("Waves below", "\u0330"),
            Marked("Spooky", "\u0321\u0353\u030E\u0334"),

            Funny("Manga", "Segoe UI Black", "\u5342 \u4E43 \u531A \u15EA \u4E47 \u5343 \u13B6 \u5344 \u4E28 \uFF8C \u049C \u3125 \u722A \u51E0 \u3116 \u5369 \u024A \u5C3A \u4E02 \u3112 \u3129 \u142F \u5C71 \u4E42 \u311A \u4E59"),
            Funny("Russian", "Segoe UI Semibold", "\u0434 \u0431 \u0441 \u0501 \u0451 f g \u043D \u0456 \u0458 \u043A \u029F \u043C \u0438 \u043E \u0440 q \u044F \u0455 \u0442 \u0446 \u0475 \u0448 \u0436 \u0447 z", "\u0414 \u0411 \u0421 D \u0401 F G \u041D \u0406 \u0408 \u041A L \u041C \u0418 \u041E \u0420 Q \u042F \u0405 \u0422 \u0426 \u0474 \u0428 \u0416 \u0427 Z"),
            Funny("Greek", "Cambria", "\u03B1 \u0432 c \u2202 \u0454 f g \u043D \u03B9 j \u03BA \u2113 \u043C \u03B7 \u03C3 \u03C1 q \u044F \u0455 \u0442 \u03C5 \u03BD \u03C9 \u03C7 \u0443 z", "\u0394 \u0392 C D \u03A3 F G \u0397 \u0399 J \u039A \u039B \u039C \u039D \u0398 \u03A1 Q \u042F S \u03A4 U V \u03A9 \u03A7 \u03A5 \u0396"),
            Funny("Money", "Segoe UI Semibold", "\u20B3 \u0E3F \u20B5 \u0110 \u0246 \u20A3 \u20B2 \u2C67 \u0142 J \u20AD \u2C60 \u20A5 \u20A6 \u00D8 \u20B1 Q \u2C64 \u20B4 \u20AE \u0244 V \u20A9 \u04FE \u024E \u2C6B"),
            Funny("Stripes", "Segoe UI Semibold", "\u023A \u0243 \u023B \u0110 \u0246 F \u01E4 \u0126 \u0197 \u0248 \uA740 \u0141 M N \u00D8 \u2C63 \uA756 \u024C S \u0166 \u0244 V W X \u024E \u01B5"),
            Funny("Round", "Comic Sans MS", "\u15E9 \u15F7 \u1455 \u15EA E \u15B4 G \u157C I \u148D K \u14AA \u15F0 \u144E O \u146D \u146B \u1587 \u1515 T \u144C \u142F \u15EF \u166D Y \u1614"),
            Funny("Fairy", "Segoe Print", "\u13D7 \u13F0 \u1348 \u13B4 \u13CB \u13A6 \u13B6 \u13C2 \u13A5 \u13E0 \u13E6 \u13DD \u13B7 \u13C1 \u13A7 \u13AE \u13A4 \u13D2 \u13D5 \u13D6 \u13EC \u13C9 \u13C7 \u1300 \u13A9 \u135A"),
            Funny("Magic", "Segoe Print", "\u0105 \u10EA \u0188 \u0256 \u025B \u0284 \u0260 \u0267 \u0131 \u029D \u0199 \u0196 \u0271 \u014B \u01A1 \u2118 \u0566 \u027E \u0282 \u026C \u0173 \u03BD \u1FF3 \u04B3 \u10E7 \u0291"),
            Funny("Curly", "Segoe Script", "\u03B1 \u0253 \u03C2 \u0257 \u03B5 \u0192 \u0261 \u0266 \u03CA \u029D \u03BA \u2113 \u0271 \u03B7 \u03C3 \u03C1 \u03D9 \u0280 \u0282 \u03C4 \u03C5 \u03BD \u03C9 \u03C7 \u03B3 \u0225"),
            Funny("Hacker", "Consolas", "4 b c d 3 f 9 h 1 j k l m n 0 p q r 5 7 u v w x y 2")
        };

        public static FancyFont Find(string name)
        {
            if (name == null || !name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return null;
            return All.FirstOrDefault(f => string.Equals(f.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Writes normal text in the special letters. Characters without a special form stay as they are.</summary>
        public static string Write(string text, FancyFont f)
        {
            if (f == null) return text;
            StringBuilder sb = new StringBuilder(text.Length * 2);
            foreach (char c in text) Append(sb, c, f);
            return sb.ToString();
        }

        private static string One(char c, FancyFont f)
        {
            if (f.Letters != null && ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')))
                return (c >= 'a' ? f.Letters : f.Capitals ?? f.Letters).Split(' ')[(c | 32) - 'a'];
            if (f.Mark.Length > 0) return char.IsLetterOrDigit(c) ? c + f.Mark : null;
            for (int i = 0; i + 1 < f.Other.Length; i += 2)
                if (f.Other[i] == c) return f.Other[i + 1].ToString();
            int code = c >= 'A' && c <= 'Z' && f.Upper > 0 ? f.Upper + c - 'A' : c >= 'a' && c <= 'z' && f.Lower > 0 ? f.Lower + c - 'a' : c >= '0' && c <= '9' && f.Digits > 0 ? f.Digits + c - '0' : 0;
            return code == 0 ? null : char.ConvertFromUtf32(code);
        }

        private static void Append(StringBuilder sb, char c, FancyFont f)
        {
            string one = One(c, f);
            if (one != null) { sb.Append(one); return; }
            if (f.Accents && c >= 0xC0 && !char.IsSurrogate(c))
            {
                // An accented letter becomes the special letter and then its accent.
                string parts = c.ToString().Normalize(NormalizationForm.FormD);
                one = parts.Length > 1 && parts.Skip(1).All(p => CharUnicodeInfo.GetUnicodeCategory(p) == UnicodeCategory.NonSpacingMark) ? One(parts[0], f) : null;
                if (one != null) { sb.Append(one).Append(parts, 1, parts.Length - 1); return; }
            }
            sb.Append(c);
        }

        private static readonly Regex FontCode = new Regex(@"\\fn(?<font>[^\\\}]*)|\\r(?=[\\\}])|\\b(?<bold>[01])(?=[\\\}])");

        /// <summary>Changes the letters in a line with codes. The special fonts themselves become YouTube's normal font.</summary>
        public static string Convert(string ass, string styleFont, bool styleBold = false)
        {
            FancyFont now = Find(styleFont);
            if (now == null && ass.IndexOf("\\fn" + Prefix, StringComparison.OrdinalIgnoreCase) < 0) return ass;
            StringBuilder sb = new StringBuilder();
            bool bold = styleBold, thin = now != null && now.NeverBold && bold;
            if (thin) sb.Append("{\\b0}");
            for (int i = 0; i < ass.Length; i++)
            {
                char c = ass[i];
                int end = c == '{' ? ass.IndexOf('}', i) : -1;
                if (end > 0)
                {
                    sb.Append(FontCode.Replace(ass.Substring(i, end - i + 1), m =>
                    {
                        if (m.Groups["bold"].Success) { bold = m.Groups["bold"].Value == "1"; return m.Value; }
                        if (!m.Groups["font"].Success) { bold = styleBold; thin = false; }
                        string font = m.Groups["font"].Value.Trim();
                        now = Find(font.Length == 0 ? styleFont : font);
                        return m.Groups["font"].Success && now != null ? "\\fnRoboto" : m.Value;
                    }));
                    i = end;
                    // Whatever this block says about bold, these letters stay thin, and the text after them gets its bold back.
                    bool wanted = now != null && now.NeverBold && bold;
                    if (wanted || thin) sb.Insert(sb.Length - 1, wanted || !bold ? "\\b0" : "\\b1");
                    thin = wanted;
                }
                // Line breaks and hard spaces are written with a backslash and a letter.
                else if (c == '\\' && i + 1 < ass.Length && ass[i + 1] != '{') sb.Append(c).Append(ass[++i]);
                else if (now != null) Append(sb, c, now);
                else sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
