using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace YTColorSubtitles
{
    /// <summary>YouTube's four caption edge effects. The bit values match YTSubConverter's XmlShadowTypes.</summary>
    [Flags]
    public enum EdgeType { None = 0, Glow = 1, Hard = 2, Soft = 4, Bevel = 8 }

    public static class Util
    {
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Num(double d) { return Math.Round(d, 2).ToString("0.##", Inv); }

        public static double ParseNum(string s, double fallback)
        {
            double d;
            return s != null && double.TryParse(s.Trim(), NumberStyles.Float, Inv, out d) ? d : fallback;
        }

        public static int ParseInt(string s, int fallback)
        {
            return (int)Math.Round(ParseNum(s, fallback));
        }

        /// <summary>&amp;HAABBGGRR, the form used in ASS style definitions (alpha is inverted: 00 = solid).</summary>
        public static string StyleColor(Color c)
        {
            return string.Format(Inv, "&H{0:X2}{1:X2}{2:X2}{3:X2}", 255 - c.A, c.B, c.G, c.R);
        }

        public static string TagColor(Color c)
        {
            return string.Format(Inv, "&H{0:X2}{1:X2}{2:X2}&", c.B, c.G, c.R);
        }

        public static string TagAlpha(byte a)
        {
            return string.Format(Inv, "&H{0:X2}&", 255 - a);
        }

        public static uint ParseHex(string s)
        {
            string hex = Regex.Replace(s ?? "", "[&Hh()\\s]", "");
            uint v;
            return uint.TryParse(hex, NumberStyles.AllowHexSpecifier, Inv, out v) ? v : 0;
        }

        public static Color ParseStyleColor(string s)
        {
            s = (s ?? "").Trim();
            uint v;
            if (s.StartsWith("&H", StringComparison.OrdinalIgnoreCase))
                v = ParseHex(s);
            else
            {
                long dec;
                v = long.TryParse(s, NumberStyles.Integer, Inv, out dec) ? unchecked((uint)dec) : 0;
            }
            return Color.FromArgb((byte)(255 - (v >> 24)), (byte)v, (byte)(v >> 8), (byte)(v >> 16));
        }

        public static Color WithBgr(string arg, byte alpha)
        {
            uint v = ParseHex(arg);
            return Color.FromArgb(alpha, (byte)v, (byte)(v >> 8), (byte)(v >> 16));
        }

        public static string Html(Color c)
        {
            return string.Format(Inv, "#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        public static bool TryHtml(string s, out Color c)
        {
            c = Colors.White;
            Match m = Regex.Match((s ?? "").Trim(), "^#?([0-9a-fA-F]{6}|[0-9a-fA-F]{3})$");
            if (!m.Success)
                return false;
            string h = m.Groups[1].Value;
            if (h.Length == 3)
                h = string.Concat(h.Select(ch => new string(ch, 2)));
            uint v = uint.Parse(h, NumberStyles.AllowHexSpecifier, Inv);
            c = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
            return true;
        }

        public static double Luma(Color c) { return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0; }

        public static Color Solid(Color c) { return Color.FromRgb(c.R, c.G, c.B); }

        public static Color FromHsv(double h, double s, double v)
        {
            h = ((h % 360) + 360) % 360;
            double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; }
            else if (h < 120) { r = x; g = c; }
            else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; }
            else if (h < 300) { r = x; b = c; }
            else { r = c; b = x; }
            return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
        }

        public static void ToHsv(Color c, out double h, out double s, out double v)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            h = 0;
            if (d > 0)
            {
                if (max == r) h = 60 * (((g - b) / d + 6) % 6);
                else if (max == g) h = 60 * ((b - r) / d + 2);
                else h = 60 * ((r - g) / d + 4);
            }
            s = max == 0 ? 0 : d / max;
            v = max;
        }

        public static string Time(long ms)
        {
            if (ms < 0) ms = 0;
            long cs = (ms + 5) / 10;
            return string.Format(Inv, "{0}:{1:00}:{2:00}.{3:00}", cs / 360000, cs / 6000 % 60, cs / 100 % 60, cs % 100);
        }

        public static string SrtTime(long ms)
        {
            if (ms < 0) ms = 0;
            return string.Format(Inv, "{0:00}:{1:00}:{2:00},{3:000}", ms / 3600000, ms / 60000 % 60, ms / 1000 % 60, ms % 1000);
        }

        /// <summary>Accepts h:mm:ss.cc, mm:ss.cc and plain seconds, with a dot or a comma.</summary>
        public static bool TryTime(string s, out long ms)
        {
            ms = 0;
            Match m = Regex.Match((s ?? "").Trim(), @"^(?:(?:(\d{1,9}):)?(\d{1,9}):)?(\d{1,9})(?:[\.,](\d{1,3})\d*)?$");
            if (!m.Success)
                return false;
            long h = m.Groups[1].Success ? long.Parse(m.Groups[1].Value, Inv) : 0;
            long min = m.Groups[2].Success ? long.Parse(m.Groups[2].Value, Inv) : 0;
            long sec = long.Parse(m.Groups[3].Value, Inv);
            long frac = m.Groups[4].Success ? long.Parse(m.Groups[4].Value.PadRight(3, '0'), Inv) : 0;
            long all = ((h * 60 + min) * 60 + sec) * 1000 + frac;
            // No video is longer than a hundred hours, so that is a slip of the fingers.
            if (all >= 360000000) return false;
            ms = all;
            return true;
        }

        /// <summary>Braces start codes in ASS and cannot be escaped, so typed braces become look-alikes.</summary>
        public static string SafeText(string s)
        {
            return s.Replace('{', '\uFF5B').Replace('}', '\uFF5D');
        }

        public static string StripTags(string ass)
        {
            string s = Regex.Replace(ass ?? "", @"\{[^}]*\}", "");
            return s.Replace("\\N", "\n").Replace("\\n", " ").Replace("\\h", " ");
        }
    }

    public class SubStyle
    {
        public string Name = "Default";
        public string Font = "Roboto";
        public double Size = 38;
        public Color Primary = Color.FromRgb(255, 255, 255);
        public Color Secondary = Color.FromArgb(0, 0, 0, 0);
        public Color Outline = Color.FromArgb(191, 8, 8, 8);
        public Color Back = Color.FromRgb(0, 0, 0);
        public bool Bold, Italic, Underline, StrikeOut;
        public double ScaleX = 100, ScaleY = 100, Spacing = 0, Angle = 0;
        public int BorderStyle = 1;
        public double OutlineW = 0, ShadowW = 0;
        public int Alignment = 2, MarginL = 25, MarginR = 25, MarginV = 15, Encoding = 1;

        /// <summary>Which YouTube edge effects the ASS "shadow" turns into. ASS itself has no field for this.</summary>
        public EdgeType ShadowTypes = EdgeType.Soft;

        /// <summary>Made by the edge and box buttons rather than by the user, so it can go away again when no line needs it.</summary>
        public bool Auto;

        public static readonly Color DefaultBox = Color.FromArgb(191, 8, 8, 8);

        public SubStyle Clone() { return (SubStyle)MemberwiseClone(); }

        public bool HasBox { get { return BorderStyle == 3 && OutlineW > 0; } }
        public bool HasOutlineEdge { get { return BorderStyle != 3 && OutlineW > 0; } }
        public bool HasShadow { get { return ShadowW > 0; } }

        public EdgeType Edge
        {
            get
            {
                EdgeType e = EdgeType.None;
                if (HasOutlineEdge) e |= EdgeType.Glow;
                if (HasShadow) e |= ShadowTypes;
                return e;
            }
        }

        public Color EdgeColor { get { return Util.Solid(HasOutlineEdge ? Outline : Back); } }
        public Color BoxColor { get { return HasBox ? Outline : DefaultBox; } }

        public void SetLook(EdgeType edge, Color edgeColor, bool box, Color boxColor)
        {
            Back = Util.Solid(edgeColor);
            if (box)
            {
                BorderStyle = 3;
                OutlineW = 2;
                Outline = boxColor;
                ShadowW = edge != EdgeType.None ? 2 : 0;
                ShadowTypes = edge != EdgeType.None ? edge : EdgeType.Soft;
            }
            else
            {
                EdgeType rest = edge & ~EdgeType.Glow;
                BorderStyle = 1;
                OutlineW = (edge & EdgeType.Glow) != 0 ? 2 : 0;
                Outline = Util.Solid(edgeColor);
                ShadowW = rest != EdgeType.None ? 2 : 0;
                ShadowTypes = rest != EdgeType.None ? rest : EdgeType.Soft;
            }
        }

        public string ToAss()
        {
            return "Style: " + string.Join(",", new[]
            {
                Name, Font, Util.Num(Size), Util.StyleColor(Primary), Util.StyleColor(Secondary), Util.StyleColor(Outline), Util.StyleColor(Back),
                Bold ? "-1" : "0", Italic ? "-1" : "0", Underline ? "-1" : "0", StrikeOut ? "-1" : "0",
                Util.Num(ScaleX), Util.Num(ScaleY), Util.Num(Spacing), Util.Num(Angle), BorderStyle.ToString(Util.Inv),
                Util.Num(OutlineW), Util.Num(ShadowW), Alignment.ToString(Util.Inv),
                MarginL.ToString(Util.Inv), MarginR.ToString(Util.Inv), MarginV.ToString(Util.Inv), Encoding.ToString(Util.Inv)
            });
        }

        public override string ToString() { return Name; }

        public static List<SubStyle> Presets()
        {
            List<SubStyle> list = new List<SubStyle>();
            SubStyle d = new SubStyle();
            d.SetLook(EdgeType.None, Colors.Black, true, DefaultBox);
            list.Add(d);
            list.Add(Preset("Yellow", "#FFE600", EdgeType.Glow, "#000000"));
            list.Add(Preset("Red", "#FF3B3B", EdgeType.Glow, "#FFFFFF"));
            list.Add(Preset("Pink glow", "#FFFFFF", EdgeType.Glow, "#FF2D95"));
            list.Add(Preset("Blue glow", "#FFFFFF", EdgeType.Glow, "#1E7BFF"));
            list.Add(Preset("Green pop", "#5CFF5C", EdgeType.Hard, "#0B3D0B"));
            list.Add(Preset("Cyan soft", "#5CF2FF", EdgeType.Soft, "#003A66"));
            return list;
        }

        private static SubStyle Preset(string name, string text, EdgeType edge, string edgeColor)
        {
            Color t, e;
            Util.TryHtml(text, out t);
            Util.TryHtml(edgeColor, out e);
            SubStyle s = new SubStyle { Name = name, Primary = t, Bold = true };
            s.SetLook(edge, e, false, DefaultBox);
            return s;
        }
    }

    public class SubLine : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        public SubDoc Doc;
        public int Layer, MarginL, MarginR, MarginV;
        public string Actor = "", Effect = "";
        public bool IsComment;
        /// <summary>What the line said before it was translated, or null.</summary>
        public string Original { get { return _original; } set { _original = value; Raise("Original"); } }
        private string _original;
        /// <summary>The words that speech to text wasn't sure about, as numbers of the words with letters, like "0 3". What else they could be is written behind them, see WordMark. Null when there are none.</summary>
        public string Unsure { get { return _unsure; } set { _unsure = string.IsNullOrEmpty(value) ? null : value; } }
        private string _unsure;
        public List<int> UnsureWords { get { return _unsure == null ? new List<int>() : WordMark.Read(_unsure).Select(m => m.Word).ToList(); } }
        private long _start, _end;
        private string _style = "Default", _text = "";
        private int _index;

        public void Raise(string name)
        {
            if (PropertyChanged != null)
                PropertyChanged(this, new PropertyChangedEventArgs(name));
        }

        public int Index { get { return _index; } set { if (_index != value) { _index = value; Raise("Index"); } } }
        public long Start { get { return _start; } set { _start = Math.Max(0, value); Raise("StartText"); Raise("DurationText"); } }
        public long End { get { return _end; } set { _end = Math.Max(0, value); Raise("EndText"); Raise("DurationText"); } }
        public string Style { get { return _style; } set { _style = value; Raise("Style"); Raise("Look"); } }
        public string Text { get { return _text; } set { _text = value; Raise("Text"); Raise("Look"); } }

        public long Duration { get { return Math.Max(0, _end - _start); } }
        public string StartText { get { return Util.Time(_start); } }
        public string EndText { get { return Util.Time(_end); } }
        public string DurationText { get { return Util.Num(Duration / 1000.0); } }

        private int _revision;
        /// <summary>Changes whenever the colored list cell must be redrawn.</summary>
        public string Look { get { return _revision.ToString(Util.Inv) + "|" + _style + "|" + _text; } }
        public void RefreshLook() { _revision++; Raise("Look"); }
        public SubStyle StyleObject { get { return Doc.FindStyle(_style); } }
    }

    public class SubDoc
    {
        public ObservableCollection<SubLine> Lines = new ObservableCollection<SubLine>();
        public List<SubStyle> Styles = new List<SubStyle>();
        public List<string> ExtraInfo = new List<string>();
        public List<string> OtherSections = new List<string>();
        public int ResX = 1280, ResY = 720;
        private const string EdgeKey = "YouTube Edge Types";

        private const string LanguageKey = "Subtitle Language", OriginalKey = "Original Text", PeopleKey = "Voices of People", CheckKey = "Words to Check";

        /// <summary>How the people in this video sound, by the name that their lines have.</summary>
        public Dictionary<string, HeardPerson> People = new Dictionary<string, HeardPerson>(StringComparer.CurrentCultureIgnoreCase);

        /// <summary>The language of the subtitles as a code like "en", or null when nobody knows.</summary>
        public string Language
        {
            get { string i = ExtraInfo.FirstOrDefault(x => x.StartsWith(LanguageKey + ":")); return i == null ? null : i.Substring(LanguageKey.Length + 1).Trim(); }
            set
            {
                ExtraInfo.RemoveAll(x => x.StartsWith(LanguageKey + ":"));
                if (!string.IsNullOrEmpty(value)) ExtraInfo.Add(LanguageKey + ": " + value);
            }
        }

        public bool HasOriginals { get { return Lines.Any(l => l.Original != null); } }

        private const string BothKey = "Both Languages", SecondStyle = "~second language";

        /// <summary>True when the text from before the translation is shown on the video too, above the new one.</summary>
        public bool Both
        {
            get { return ExtraInfo.Any(x => x.StartsWith(BothKey + ":")); }
            set
            {
                ExtraInfo.RemoveAll(x => x.StartsWith(BothKey + ":"));
                if (value) ExtraInfo.Add(BothKey + ": yes");
            }
        }

        /// <summary>The old text of a translated line, with the codes that put it right above the new one. In a line at the top it goes below.</summary>
        private string OldText(SubLine l)
        {
            SubStyle st = l.StyleObject;
            RichLine r = RichLine.Parse(l.Text, st, l.Duration);
            int align = r.Align ?? st.Alignment, side = (align - 1) % 3, level = (align - 1) / 3;
            string text = TextRows(l.Original.Replace("\r", "").Replace('\n', ' ').Trim());
            Func<string, int> rows = t => t.Split('\n').Length;
            // The height of a row on YouTube, for each of the two sizes.
            double row = 0.062 * ResY * st.Size / BaseStyle.Size, own = 0.062 * ResY * SecondSize, gap = 0.022 * ResY, mine = row * rows(r.Plain), old = own * rows(text);
            double x = r.PosX ?? (side == 0 ? Math.Max(l.MarginL, st.MarginL) : side == 1 ? ResX / 2.0 : ResX - Math.Max(l.MarginR, st.MarginR));
            double margin = Math.Max(l.MarginV, st.MarginV), y = r.PosY ?? (level == 0 ? ResY - margin : level == 1 ? ResY / 2.0 : margin);
            y = level == 0 ? y - mine - gap : level == 1 ? y - mine / 2 - gap - old / 2 : y + mine + gap;
            return "{\\an" + align + "\\pos(" + Util.Num(Math.Round(x, 1)) + "," + Util.Num(Math.Round(Math.Max(0, Math.Min(ResY, y)), 1)) + ")" + (r.FadeIn + r.FadeOut > 0 ? "\\fad(" + r.FadeIn + "," + r.FadeOut + ")" : "") + "}" + Util.SafeText(text).Replace("\n", "\\N");
        }

        private const double SecondSize = 0.8;

        /// <summary>A long text in two rows, cut near the middle.</summary>
        private static string TextRows(string s)
        {
            if (s.Length <= 56) return s;
            int middle = Enumerable.Range(1, s.Length - 1).Where(i => s[i] == ' ').DefaultIfEmpty(-1).OrderBy(i => Math.Abs(i - s.Length / 2)).First();
            return middle < 0 ? s : s.Substring(0, middle) + "\n" + s.Substring(middle + 1);
        }

        public static SubDoc CreateNew()
        {
            SubDoc d = new SubDoc { Styles = SubStyle.Presets() };
            d.Add(0, 3000, "Default", "Write your subtitle here");
            return d;
        }

        public SubLine Add(long start, long end, string style, string text)
        {
            SubLine l = new SubLine { Doc = this, Start = start, End = end, Style = style, Text = text };
            Lines.Add(l);
            l.Index = Lines.Count;
            return l;
        }

        /// <summary>Puts the lines in the order of the video.</summary>
        public void Sort()
        {
            List<SubLine> want = Lines.OrderBy(l => l.Start).ToList();
            for (int i = 0; i < want.Count; i++) { int at = Lines.IndexOf(want[i]); if (at != i) Lines.Move(at, i); }
            Renumber();
        }

        public void Renumber()
        {
            for (int i = 0; i < Lines.Count; i++)
                Lines[i].Index = i + 1;
        }

        /// <summary>The style that YouTube's 100% text size is measured from. Same rule as YTSubConverter.</summary>
        public SubStyle BaseStyle
        {
            get { return Styles.FirstOrDefault(s => s.Name == "Default") ?? Styles[0]; }
        }

        public SubStyle FindStyle(string name)
        {
            return Styles.FirstOrDefault(s => s.Name == name) ?? BaseStyle;
        }

        public string UniqueStyleName(string wanted)
        {
            wanted = Regex.Replace(wanted ?? "", @"[,\r\n|=]", " ").Trim();
            if (wanted.Length == 0) wanted = "Style";
            string name = wanted;
            for (int i = 2; Styles.Any(s => s.Name == name); i++)
                name = wanted + " " + i.ToString(Util.Inv);
            return name;
        }

        /// <summary>Finds or creates a copy of a style that differs only in its edge effect and box.</summary>
        public SubStyle Variant(SubStyle from, EdgeType edge, bool box)
        {
            SubStyle v = from.Clone();
            v.SetLook(edge, from.EdgeColor, box, from.BoxColor);
            foreach (SubStyle s in Styles)
            {
                SubStyle test = v.Clone();
                test.Name = s.Name;
                if (test.ToAss() == s.ToAss() && test.Edge == s.Edge)
                    return s;
            }
            string baseName = Regex.Replace(from.Name, @"( \+ (glow|hard|soft|bevel|box|plain))+( \d+)?$", "");
            string suffix = "";
            if ((edge & EdgeType.Glow) != 0) suffix += " + glow";
            if ((edge & EdgeType.Hard) != 0) suffix += " + hard";
            if ((edge & EdgeType.Soft) != 0) suffix += " + soft";
            if ((edge & EdgeType.Bevel) != 0) suffix += " + bevel";
            if (box) suffix += " + box";
            if (suffix.Length == 0) suffix = " + plain";
            v.Name = UniqueStyleName(baseName + suffix);
            v.Auto = true;
            Styles.Add(v);
            return v;
        }

        /// <summary>Trying out several edge effects must not leave a trail of unused styles.</summary>
        public void DropUnusedVariants()
        {
            Styles.RemoveAll(s => s.Auto && Lines.All(l => l.Style != s.Name));
        }

        // ---------------------------------------------------------------- Advanced Sub Station Alpha

        private const string StyleFormat = "Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding";
        private const string EventFormat = "Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text";

        public string ToAss()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("[Script Info]\r\n");
            // In the order in which they are read again, so a file that was only opened never looks changed.
            sb.Append("ScriptType: v4.00+\r\n");
            if (!ExtraInfo.Any(i => i.StartsWith("Title:"))) sb.Append("Title: ColorSubs\r\n");
            foreach (string line in ExtraInfo)
                sb.Append(line).Append("\r\n");
            sb.AppendFormat(Util.Inv, "PlayResX: {0}\r\nPlayResY: {1}\r\n", ResX, ResY);
            sb.Append(EdgeKey + ": ").Append(string.Join("|", Styles.Select(s => s.Name + "=" + ((int)s.ShadowTypes).ToString(Util.Inv)))).Append("\r\n\r\n");
            foreach (string s in OtherSections)
                sb.Append(s).Append("\r\n");
            AppendStylesAndEvents(sb, Styles, Lines, l => new[] { l.Style, l.Text });
            // A part of our own, which other programs skip: the text of every line before it was translated.
            if (HasOriginals)
            {
                sb.Append("\r\n[" + OriginalKey + "]\r\n");
                for (int i = 0; i < Lines.Count; i++)
                    if (Lines[i].Original != null) sb.Append("Line ").Append(i + 1).Append(": ").Append(Lines[i].Original.Replace("\r", "").Replace("\n", "\\N")).Append("\r\n");
            }
            if (Lines.Any(l => l.Unsure != null))
            {
                sb.Append("\r\n[" + CheckKey + "]\r\n");
                for (int i = 0; i < Lines.Count; i++) if (Lines[i].Unsure != null) sb.Append("Line ").Append(i + 1).Append(": ").Append(Lines[i].Unsure).Append("\r\n");
            }
            if (People.Count > 0)
            {
                sb.Append("\r\n[" + PeopleKey + "]\r\n");
                foreach (KeyValuePair<string, HeardPerson> p in People) sb.Append(p.Key).Append(": ").Append(p.Value).Append("\r\n");
            }
            return sb.ToString();
        }

        /// <summary>A clean copy for YTSubConverter, which rejects empty values, unknown sections and missing styles.</summary>
        public string ToConverterAss(IEnumerable<SubLine> lines, out List<SubStyle> styles)
        {
            // Some word effects need an outline or a box that the line's own style doesn't have. Those lines get a temporary style.
            List<SubStyle> all = new List<SubStyle>(Styles);
            Dictionary<string, string> made = new Dictionary<string, string>();
            Dictionary<SubLine, string[]> rewritten = new Dictionary<SubLine, string[]>();
            List<SubLine> usable = lines.Where(l => !l.IsComment && l.End > l.Start && Util.StripTags(l.Text).Trim().Length > 0).ToList();
            if (Both && usable.Any(l => !string.IsNullOrWhiteSpace(l.Original)))
            {
                SubStyle second = new SubStyle { Name = SecondStyle, Primary = Color.FromRgb(0xE4, 0xE8, 0xF0), Size = Math.Round(BaseStyle.Size * SecondSize, 2) };
                second.SetLook(EdgeType.None, Colors.Black, true, SubStyle.DefaultBox);
                all.Add(second);
                foreach (SubLine l in usable.Where(x => !string.IsNullOrWhiteSpace(x.Original)).ToList())
                {
                    SubLine old = new SubLine { Doc = this, Start = l.Start, End = l.End, Text = l.Original };
                    rewritten[old] = new[] { SecondStyle, OldText(l) };
                    usable.Insert(usable.IndexOf(l), old);
                }
            }
            foreach (SubLine l in usable)
            {
                if (rewritten.ContainsKey(l) || l.Text.IndexOf("\\ytword(", StringComparison.Ordinal) < 0) continue;
                SubStyle st = l.StyleObject, use;
                RichLine r = RichLine.Parse(l.Text, st, l.Duration);
                if (r.Advanced || !r.NeedsExpansion) continue;
                string text = r.Expand(st, l.Duration, out use), name = st.Name;
                if (use != st)
                {
                    string key = use.ToAss() + "|" + (int)use.ShadowTypes;
                    if (!made.TryGetValue(key, out name))
                    {
                        name = st.Name + " ~words";
                        for (int i = 2; all.Any(x => x.Name == name); i++) name = st.Name + " ~words" + i.ToString(Util.Inv);
                        use.Name = made[key] = name;
                        all.Add(use);
                    }
                }
                rewritten[l] = new[] { name, text };
            }
            // YouTube doesn't know the fonts made of special letters. The letters themselves are changed instead.
            Dictionary<string, SubStyle> fonts = all.GroupBy(s => s.Name).ToDictionary(g => g.Key, g => g.First());
            for (int i = 0; i < all.Count; i++)
                if (FancyFonts.Find(all[i].Font) != null) { all[i] = all[i].Clone(); all[i].Font = "Roboto"; }
            styles = all;

            StringBuilder sb = new StringBuilder();
            sb.AppendFormat(Util.Inv, "[Script Info]\r\nScriptType: v4.00+\r\nPlayResX: {0}\r\nPlayResY: {1}\r\n", ResX, ResY);
            if (ExtraInfo.Any(i => Regex.IsMatch(i, @"^Collisions:\s*Reverse\s*$")))
                sb.Append("Collisions: Reverse\r\n");
            sb.Append("\r\n");
            AppendStylesAndEvents(sb, all, usable, l =>
            {
                string[] w;
                if (!rewritten.TryGetValue(l, out w)) w = new[] { FindStyle(l.Style).Name, l.Text };
                return new[] { w[0], FancyFonts.Convert(w[1], fonts[w[0]].Font, fonts[w[0]].Bold) };
            });
            return sb.ToString();
        }

        private static void AppendStylesAndEvents(StringBuilder sb, IEnumerable<SubStyle> styles, IEnumerable<SubLine> lines, Func<SubLine, string[]> styleAndText)
        {
            sb.Append("[V4+ Styles]\r\n").Append(StyleFormat).Append("\r\n");
            foreach (SubStyle s in styles)
                sb.Append(s.ToAss()).Append("\r\n");
            sb.Append("\r\n[Events]\r\n").Append(EventFormat).Append("\r\n");
            foreach (SubLine l in lines)
            {
                string[] use = styleAndText(l);
                sb.Append(l.IsComment ? "Comment: " : "Dialogue: ");
                sb.Append(string.Join(",", new[]
                {
                    l.Layer.ToString(Util.Inv), Util.Time(l.Start), Util.Time(l.End),
                    use[0],
                    l.Actor.Replace(',', ';'), l.MarginL.ToString(Util.Inv), l.MarginR.ToString(Util.Inv), l.MarginV.ToString(Util.Inv),
                    l.Effect.Replace(',', ';'), use[1].Replace("\r", "").Replace("\n", "\\N")
                }));
                sb.Append("\r\n");
            }
        }

        public static SubDoc ParseAss(string text)
        {
            SubDoc d = new SubDoc { ResX = 384, ResY = 288 };
            string section = "", edges = null;
            StringBuilder other = null;
            string[] styleFmt = null, eventFmt = null;
            bool sawEvents = false;
            foreach (string raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string line = raw.Trim('\uFEFF');
                Match head = Regex.Match(line.Trim(), @"^\[(.+)\]$");
                if (head.Success)
                {
                    if (other != null) d.OtherSections.Add(other.ToString());
                    other = null;
                    section = head.Groups[1].Value.Trim().ToLowerInvariant();
                    if (section == "events") sawEvents = true;
                    if (section != "script info" && section != "events" && !section.StartsWith("v4"))
                        other = new StringBuilder(line.Trim() + "\r\n");
                    continue;
                }
                if (other != null)
                {
                    if (line.Trim().Length > 0) other.Append(line).Append("\r\n");
                    continue;
                }
                if (line.Trim().Length == 0 || line.TrimStart().StartsWith(";"))
                    continue;
                int colon = line.IndexOf(':');
                if (colon < 0)
                    continue;
                string key = line.Substring(0, colon).Trim();
                string value = line.Substring(colon + 1).TrimStart();
                if (section == "script info")
                {
                    if (key == "PlayResX") d.ResX = Math.Max(1, Util.ParseInt(value, 384));
                    else if (key == "PlayResY") d.ResY = Math.Max(1, Util.ParseInt(value, 288));
                    else if (key == EdgeKey) edges = value;
                    else if (key != "ScriptType") d.ExtraInfo.Add(line.Trim());
                }
                else if (section.StartsWith("v4"))
                {
                    if (key == "Format") styleFmt = value.Split(',').Select(f => f.Trim()).ToArray();
                    else if (key == "Style") d.Styles.Add(ParseStyle(value, styleFmt, section == "v4 styles"));
                }
                else if (section == "events")
                {
                    if (key == "Format") eventFmt = value.Split(',').Select(f => f.Trim()).ToArray();
                    else if (key == "Dialogue" || key == "Comment") d.ParseEvent(value, eventFmt, key == "Comment");
                }
            }
            if (other != null) d.OtherSections.Add(other.ToString());
            if (!sawEvents && d.Styles.Count == 0)
                throw new InvalidDataException("This doesn't look like an Advanced Sub Station Alpha file.");
            d.Styles = d.Styles.GroupBy(s => s.Name).Select(g => g.Last()).ToList();
            if (d.Styles.Count == 0)
            {
                d.Styles = SubStyle.Presets();
                foreach (SubStyle s in d.Styles) s.Size = Math.Round(38.0 * d.ResY / 720, 1);
            }
            if (edges != null)
            {
                foreach (string part in edges.Split('|'))
                {
                    int eq = part.LastIndexOf('=');
                    SubStyle s = eq > 0 ? d.Styles.FirstOrDefault(x => x.Name == part.Substring(0, eq)) : null;
                    int bits = eq > 0 ? Util.ParseInt(part.Substring(eq + 1), 0) & 15 : 0;
                    if (s != null && bits != 0) s.ShadowTypes = (EdgeType)bits;
                }
            }
            string own = d.OtherSections.FirstOrDefault(s => s.StartsWith("[" + OriginalKey + "]"));
            if (own != null)
            {
                d.OtherSections.Remove(own);
                foreach (Match m in Regex.Matches(own, @"^Line (\d+): (.*?)\r?$", RegexOptions.Multiline))
                {
                    int n = Util.ParseInt(m.Groups[1].Value, 0);
                    if (n >= 1 && n <= d.Lines.Count) d.Lines[n - 1].Original = m.Groups[2].Value.Replace("\\N", "\n");
                }
            }
            string check = d.OtherSections.FirstOrDefault(s => s.StartsWith("[" + CheckKey + "]"));
            if (check != null)
            {
                d.OtherSections.Remove(check);
                foreach (Match m in Regex.Matches(check, @"^Line (\d+): (\d+(?::\S+)?(?: \d+(?::\S+)?)*)\s*$", RegexOptions.Multiline))
                {
                    int n = Util.ParseInt(m.Groups[1].Value, 0);
                    if (n >= 1 && n <= d.Lines.Count) d.Lines[n - 1].Unsure = m.Groups[2].Value;
                }
            }
            string voices = d.OtherSections.FirstOrDefault(s => s.StartsWith("[" + PeopleKey + "]"));
            if (voices != null)
            {
                d.OtherSections.Remove(voices);
                foreach (Match m in Regex.Matches(voices, @"^(.+): (\S{344}(?: \S+)*)\s*$", RegexOptions.Multiline))
                {
                    HeardPerson p = HeardPerson.Parse(m.Groups[2].Value);
                    if (p != null) d.People[m.Groups[1].Value] = p;
                }
            }
            CrewPreset.Renew(d);
            d.Renumber();
            return d;
        }

        private static readonly string[] DefaultStyleFields = StyleFormat.Substring(8).Split(',').Select(f => f.Trim()).ToArray();
        private static readonly string[] DefaultEventFields = EventFormat.Substring(8).Split(',').Select(f => f.Trim()).ToArray();

        private static SubStyle ParseStyle(string value, string[] fmt, bool oldSsa)
        {
            fmt = fmt ?? DefaultStyleFields;
            string[] v = value.Split(',');
            Func<string, string> get = f => { int i = Array.IndexOf(fmt, f); return i >= 0 && i < v.Length ? v[i].Trim() : null; };
            SubStyle s = new SubStyle();
            s.Name = (get("Name") ?? "Default").TrimStart('*');
            s.Font = string.IsNullOrEmpty(get("Fontname")) ? "Roboto" : get("Fontname");
            s.Size = Math.Max(1, Util.ParseNum(get("Fontsize"), 38));
            s.Primary = Util.ParseStyleColor(get("PrimaryColour") ?? "&H00FFFFFF");
            s.Secondary = Util.ParseStyleColor(get("SecondaryColour") ?? "&HFF000000");
            s.Outline = Util.ParseStyleColor(get("OutlineColour") ?? get("TertiaryColour") ?? "&H00000000");
            s.Back = Util.ParseStyleColor(get("BackColour") ?? "&H00000000");
            s.Bold = Util.ParseInt(get("Bold"), 0) != 0;
            s.Italic = Util.ParseInt(get("Italic"), 0) != 0;
            s.Underline = Util.ParseInt(get("Underline"), 0) != 0;
            s.StrikeOut = Util.ParseInt(get("StrikeOut"), 0) != 0;
            s.ScaleX = Util.ParseNum(get("ScaleX"), 100);
            s.ScaleY = Util.ParseNum(get("ScaleY"), 100);
            s.Spacing = Util.ParseNum(get("Spacing"), 0);
            s.Angle = Util.ParseNum(get("Angle"), 0);
            s.BorderStyle = Util.ParseInt(get("BorderStyle"), 1);
            s.OutlineW = Util.ParseNum(get("Outline"), 0);
            s.ShadowW = Util.ParseNum(get("Shadow"), 0);
            int a = Util.ParseInt(get("Alignment"), 2);
            if (oldSsa) a = a >= 9 ? a - 5 : a >= 5 ? a + 2 : a;
            s.Alignment = a >= 1 && a <= 9 ? a : 2;
            s.MarginL = Util.ParseInt(get("MarginL"), 0);
            s.MarginR = Util.ParseInt(get("MarginR"), 0);
            s.MarginV = Util.ParseInt(get("MarginV"), 0);
            s.Encoding = Util.ParseInt(get("Encoding"), 1);
            return s;
        }

        private void ParseEvent(string value, string[] fmt, bool comment)
        {
            fmt = fmt ?? DefaultEventFields;
            string[] v = value.Split(new[] { ',' }, fmt.Length);
            Func<string, string> get = f => { int i = Array.IndexOf(fmt, f); return i >= 0 && i < v.Length ? v[i] : null; };
            long start, end;
            if (!Util.TryTime(get("Start"), out start) || !Util.TryTime(get("End"), out end))
                return;
            SubLine l = Add(start, end, (get("Style") ?? "Default").Trim().TrimStart('*'), (get("Text") ?? "").TrimEnd('\r', '\n'));
            l.Layer = Util.ParseInt(get("Layer"), 0);
            l.Actor = (get("Name") ?? "").Trim();
            l.MarginL = Util.ParseInt(get("MarginL"), 0);
            l.MarginR = Util.ParseInt(get("MarginR"), 0);
            l.MarginV = Util.ParseInt(get("MarginV"), 0);
            l.Effect = (get("Effect") ?? "").Trim();
            l.IsComment = comment;
        }

        // ---------------------------------------------------------------- Plain formats

        /// <summary>Reads SubRip (.srt), WebVTT (.vtt) and YouTube's .sbv timing.</summary>
        public static SubDoc ParseTimedText(string text)
        {
            SubDoc d = new SubDoc { Styles = SubStyle.Presets() };
            Regex time = new Regex(@"^\s*((?:\d+:)?\d+:\d+[\.,]\d+)\s*(?:-->|,)\s*((?:\d+:)?\d+:\d+[\.,]\d+)");
            string[] rows = text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < rows.Length; i++)
            {
                Match m = time.Match(rows[i]);
                long start, end;
                if (!m.Success || !Util.TryTime(m.Groups[1].Value, out start) || !Util.TryTime(m.Groups[2].Value, out end))
                    continue;
                List<string> body = new List<string>();
                int j = i + 1;
                while (j < rows.Length && rows[j].Trim().Length > 0 && !time.IsMatch(rows[j]))
                    body.Add(rows[j++].TrimEnd());
                // A cue number directly before the next time row belongs to that cue, not to this text.
                if (j < rows.Length && time.IsMatch(rows[j]) && body.Count > 0 && Regex.IsMatch(body[body.Count - 1], @"^\d+$"))
                    body.RemoveAt(body.Count - 1);
                d.Add(start, end, "Default", HtmlToAss(string.Join("\n", body)));
                i = j - 1;
            }
            if (d.Lines.Count == 0)
                throw new InvalidDataException("No subtitles with times were found in this file.");
            return d;
        }

        private static string HtmlToAss(string s)
        {
            string an = "";
            s = Regex.Replace(s, @"\{\\an?([1-9])\}", m => { an = "{\\an" + m.Groups[1].Value + "}"; return ""; });
            s = Util.SafeText(Regex.Replace(s, @"\{\\[^}]*\}", ""));
            s = Regex.Replace(s, @"<(/?)([biu])>", m => "{\\" + m.Groups[2].Value.ToLowerInvariant() + (m.Groups[1].Length > 0 ? "0" : "1") + "}", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "<font[^>]*color=[\"']?(#?[0-9a-fA-F]{6})[\"']?[^>]*>", m =>
            {
                Color c;
                return Util.TryHtml(m.Groups[1].Value, out c) ? "{\\c" + Util.TagColor(c) + "}" : "";
            }, RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "</font>", "{\\c}", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"</?[a-zA-Z][^>]*>|<[\d:\.]+>", "");
            s = s.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&nbsp;", " ").Replace("&amp;", "&");
            return an + s.Replace("\n", "\\N");
        }

        /// <summary>Each line of a plain text file becomes a two-second subtitle, ready to be timed.</summary>
        public static SubDoc ParsePlainText(string text)
        {
            SubDoc d = new SubDoc { Styles = SubStyle.Presets() };
            long t = 0;
            foreach (string row in text.TrimStart('\uFEFF').Replace("\r\n", "\n").Split('\n'))
            {
                if (row.Trim().Length == 0) continue;
                d.Add(t, t + 2000, "Default", Util.SafeText(row.Trim()));
                t += 2000;
            }
            if (d.Lines.Count == 0)
                throw new InvalidDataException("This text file is empty.");
            return d;
        }

        /// <summary>Writes SubRip (.srt): the text and the times, and with them the colors of the text for players that know those.</summary>
        public string ToSrt(bool colors = false)
        {
            StringBuilder sb = new StringBuilder();
            int n = 1;
            foreach (SubLine l in Lines.Where(x => !x.IsComment && x.End > x.Start).OrderBy(x => x.Start))
            {
                string t = SrtText(l, colors);
                if (t.Length == 0) continue;
                if (Both && !string.IsNullOrWhiteSpace(l.Original)) t = l.Original.Replace("\r", "").Replace("\n", " ").Trim() + "\r\n" + t;
                sb.Append(n++).Append("\r\n").Append(Util.SrtTime(l.Start)).Append(" --> ").Append(Util.SrtTime(l.End)).Append("\r\n");
                sb.Append(t).Append("\r\n\r\n");
            }
            return sb.ToString();
        }

        private static string SrtText(SubLine l, bool colors)
        {
            SubStyle st = l.StyleObject;
            List<string> rows = new List<string> { "" };
            // White is what every player uses by itself, so it isn't written down.
            Color now = Colors.White;
            Action close = () => { if (now != Colors.White) rows[rows.Count - 1] += "</font>"; now = Colors.White; };
            foreach (RunFmt run in RichLine.Parse(FancyFonts.Convert(l.Text, st.Font, st.Bold), st, l.Duration).Runs)
            {
                Color c = colors ? Util.Solid(run.Text ?? st.Primary) : Colors.White;
                string[] parts = run.T.Replace("\r", "").Replace('\u00A0', ' ').Split('\n');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i > 0) { close(); rows.Add(""); }
                    string part = rows[rows.Count - 1].Length == 0 ? parts[i].TrimStart() : parts[i];
                    if (part.Length == 0) continue;
                    // A space has no color, so it doesn't need codes of its own.
                    if (c != now && part.Trim().Length > 0)
                    {
                        close();
                        if (c != Colors.White) rows[rows.Count - 1] += string.Format(Util.Inv, "<font color=\"#{0:x2}{1:x2}{2:x2}\">", c.R, c.G, c.B);
                        now = c;
                    }
                    rows[rows.Count - 1] += part;
                }
            }
            close();
            // An empty row would end the subtitle there, and the rest of it would be lost.
            return string.Join("\r\n", rows.Select(r => Regex.Replace(r, @"\s+(</font>)?$", "$1")).Where(r => r.Length > 0));
        }
    }

    /// <summary>One stretch of text. A null value means "same as the style".</summary>
    public class RunFmt
    {
        public string T = "";
        public Color? Text, Edge, Box;
        public bool? B, I, U;
        public string Font;
        public double? Size;

        public RunFmt With(string text)
        {
            RunFmt r = (RunFmt)MemberwiseClone();
            r.T = text;
            return r;
        }

        public bool SameLook(RunFmt o)
        {
            return Text == o.Text && Edge == o.Edge && Box == o.Box && B == o.B && I == o.I && U == o.U && Font == o.Font && Size == o.Size;
        }
    }

    /// <summary>The friendly form of an ASS line: colored runs plus whole-line effects. Karaoke.cs has the part about words.</summary>
    public partial class RichLine
    {
        public List<RunFmt> Runs = new List<RunFmt>();
        public int? Align;
        public double? PosX, PosY;
        public int FadeIn, FadeOut;
        public int Shake;
        public bool Chroma;
        /// <summary>The text gets bigger in the first half second, for somebody who shouts.</summary>
        public bool Grow;
        public Color? ShiftTo;
        public List<string> Extra = new List<string>();

        /// <summary>True when the line has codes this editor can't show as buttons. Such lines are edited as code and never rewritten.</summary>
        public bool Advanced;

        public string Plain { get { return string.Concat(Runs.Select(r => r.T)); } }
        public bool HasMove { get { return Extra.Any(e => e.StartsWith("\\move")); } }

        private static readonly Regex TagRegex = new Regex(@"\\(?<tag>fn|r|\d?[a-z]+)\s*(?<arg>\([^\(\)]*(?:\)|$)|[^\\\(\)]*)");

        public static RichLine Parse(string ass, SubStyle st, long durationMs)
        {
            RichLine r = new RichLine();
            RunFmt cur = new RunFmt();
            List<KeyValuePair<int, int>> marks = new List<KeyValuePair<int, int>>();
            string effect = null, stored = null;
            Color? secondary = null;
            int? secondaryAlpha = null;
            HashSet<string> seen = new HashSet<string>();
            int length = 0, pos = 0;
            ass = ass ?? "";

            Action<string> addText = s =>
            {
                s = s.Replace("\\N", "\n").Replace("\\n", "\u00A0").Replace("\\h", "\u00A0");
                if (s.Length == 0) return;
                r.Runs.Add(cur.With(s));
                length += s.Length;
            };

            foreach (Match block in Regex.Matches(ass, @"\{(.*?)\}"))
            {
                addText(ass.Substring(pos, block.Index - pos));
                pos = block.Index + block.Length;
                string body = block.Groups[1].Value;
                if (TagRegex.Replace(body, "").Trim().Length > 0)
                    r.Advanced = true;
                foreach (Match m in TagRegex.Matches(body))
                {
                    string tag = m.Groups["tag"].Value, arg = m.Groups["arg"].Value.Trim(), raw = m.Value.Trim();
                    bool wholeLine = tag == "an" || tag == "pos" || tag == "move" || tag == "fad" || tag == "fade" || tag.StartsWith("ytshake") ||
                                     tag.StartsWith("ytchroma") || tag == "ytvert" || tag == "ytdir" || tag == "ytkt" || tag == "ytword" || tag == "ytwords";
                    if (wholeLine && !seen.Add(tag))
                        continue;
                    string[] args = arg.Trim('(', ')').Split(',').Select(a => a.Trim()).ToArray();
                    switch (tag)
                    {
                        case "an":
                            int an = Util.ParseInt(arg, 0);
                            if (an >= 1 && an <= 9) r.Align = an; else r.Advanced = true;
                            break;
                        case "pos":
                            if (args.Length == 2) { r.PosX = Util.ParseNum(args[0], 0); r.PosY = Util.ParseNum(args[1], 0); }
                            else r.Advanced = true;
                            break;
                        case "fad":
                            if (args.Length == 2) { r.FadeIn = Util.ParseInt(args[0], 0); r.FadeOut = Util.ParseInt(args[1], 0); }
                            else r.Advanced = true;
                            break;
                        case "ytshake":
                            if (arg.Length == 0 || arg == "()") r.Shake = 20;
                            else if (args.Length == 1) r.Shake = Math.Max(1, Util.ParseInt(args[0], 20));
                            else r.Extra.Add(raw);
                            break;
                        case "ytchroma":
                            if (arg.Length == 0 || arg == "()") r.Chroma = true; else r.Extra.Add(raw);
                            break;
                        case "move": case "fade": case "ytvert": case "ytdir": case "ytkt":
                            r.Extra.Add(raw);
                            break;
                        case "ytword":
                            effect = args[0];
                            if (args.Length > 1) r.Sung = Util.WithBgr(args[1], 255);
                            break;
                        case "ytwords": stored = arg.Trim('(', ')'); break;
                        case "b": cur.B = Flag(arg, st.Bold); break;
                        case "i": cur.I = Flag(arg, st.Italic); break;
                        case "u": cur.U = Flag(arg, st.Underline); break;
                        case "fn": cur.Font = arg.Length == 0 || arg == st.Font ? null : arg; break;
                        case "fs":
                            double fs = Util.ParseNum(arg, st.Size);
                            cur.Size = Math.Abs(fs - st.Size) < 0.01 ? (double?)null : fs;
                            break;
                        case "c": case "1c":
                            byte ta = (cur.Text ?? st.Primary).A;
                            cur.Text = Unless(arg.Length == 0 ? Alpha(st.Primary, ta) : Util.WithBgr(arg, ta), st.Primary);
                            break;
                        case "1a":
                            cur.Text = Unless(Alpha(cur.Text ?? st.Primary, arg.Length == 0 ? st.Primary.A : (byte)(255 - (Util.ParseHex(arg) & 255))), st.Primary);
                            break;
                        case "2c": if (length == 0) secondary = Util.WithBgr(arg, 255); else r.Advanced = true; break;
                        case "2a": if (length == 0) secondaryAlpha = 255 - (int)(Util.ParseHex(arg) & 255); else r.Advanced = true; break;
                        case "3c":
                            if (st.HasBox)
                            {
                                byte ba = (cur.Box ?? st.Outline).A;
                                cur.Box = Unless(arg.Length == 0 ? Alpha(st.Outline, ba) : Util.WithBgr(arg, ba), st.Outline);
                            }
                            else if (st.HasOutlineEdge) cur.Edge = Unless(arg.Length == 0 ? st.EdgeColor : Util.WithBgr(arg, 255), st.EdgeColor);
                            break;
                        case "3a":
                            if (st.HasBox) cur.Box = Unless(Alpha(cur.Box ?? st.Outline, arg.Length == 0 ? st.Outline.A : (byte)(255 - (Util.ParseHex(arg) & 255))), st.Outline);
                            else if (st.HasOutlineEdge) r.Advanced = true;
                            break;
                        case "4c":
                            if (!st.HasShadow) break;
                            Color? shadow = Unless(arg.Length == 0 ? Util.Solid(st.Back) : Util.WithBgr(arg, 255), Util.Solid(st.Back));
                            // Two different edge colors on one stretch of text can't be shown on a single button.
                            if (st.HasOutlineEdge && cur.Edge != shadow) r.Advanced = true;
                            else cur.Edge = shadow;
                            break;
                        case "r": cur = new RunFmt(); r.Advanced = true; break;
                        case "k": marks.Add(new KeyValuePair<int, int>(length, Util.ParseInt(arg, 0))); break;
                        case "t":
                            if (length == 0 && Regex.IsMatch(arg, @"^\(0,450,\\fs[\d\.]+\)$")) { r.Grow = true; break; }
                            Match shift = Regex.Match(arg, @"^\(\\1?c(&H[0-9A-Fa-f]{1,6}&)\)$");
                            if (!shift.Success) { r.Advanced = true; break; }
                            Color to = Util.WithBgr(shift.Groups[1].Value, 255);
                            if (length > 0 && r.ShiftTo != to) r.Advanced = true;
                            r.ShiftTo = to;
                            break;
                        default: r.Advanced = true; break;
                    }
                }
            }
            addText(ass.Substring(pos));

            if (!r.ReadEffect(marks, effect, stored, secondary, secondaryAlpha, durationMs)) r.Advanced = true;
            r.Merge();
            return r;
        }

        private static bool? Flag(string arg, bool style)
        {
            if (arg.Length == 0) return null;
            bool v = Util.ParseInt(arg, 0) != 0;
            return v == style ? (bool?)null : v;
        }

        private static Color Alpha(Color c, byte a) { return Color.FromArgb(a, c.R, c.G, c.B); }
        private static Color? Unless(Color c, Color same) { return c == same ? (Color?)null : c; }

        public void Merge()
        {
            for (int i = Runs.Count - 1; i >= 0; i--)
                if (Runs[i].T.Length == 0 && Runs.Count > 1) Runs.RemoveAt(i);
            for (int i = Runs.Count - 1; i > 0; i--)
            {
                if (!Runs[i].SameLook(Runs[i - 1])) continue;
                Runs[i - 1] = Runs[i - 1].With(Runs[i - 1].T + Runs[i].T);
                Runs.RemoveAt(i);
            }
        }

        /// <summary>Splits runs so that the character range [from, to) starts and ends on run borders, and returns those runs.</summary>
        public List<RunFmt> Slice(int from, int to)
        {
            foreach (int cut in new[] { from, to })
            {
                int at = 0;
                for (int i = 0; i < Runs.Count; i++)
                {
                    int len = Runs[i].T.Length;
                    if (cut > at && cut < at + len)
                    {
                        RunFmt whole = Runs[i];
                        Runs[i] = whole.With(whole.T.Substring(0, cut - at));
                        Runs.Insert(i + 1, whole.With(whole.T.Substring(cut - at)));
                        break;
                    }
                    at += len;
                }
            }
            List<RunFmt> result = new List<RunFmt>();
            int p = 0;
            foreach (RunFmt r in Runs)
            {
                if (p >= from && p + r.T.Length <= to && r.T.Length > 0) result.Add(r);
                p += r.T.Length;
            }
            return result;
        }

        /// <summary>Gives every letter in a range its own color. Spaces keep the color before them.</summary>
        public void ColorLetters(int from, int to, Func<double, Color> color)
        {
            List<RunFmt> slice = Slice(from, to);
            int total = slice.Sum(r => r.T.Count(c => !char.IsWhiteSpace(c)));
            int n = 0;
            Color? last = null;
            foreach (RunFmt run in slice)
            {
                int at = Runs.IndexOf(run);
                Runs.RemoveAt(at);
                StringBuilder letter = new StringBuilder();
                for (int i = 0; i < run.T.Length;)
                {
                    // Keep surrogate pairs, combining marks and trailing spaces together with their letter.
                    string element = StringInfo.GetNextTextElement(run.T, i);
                    letter.Clear();
                    letter.Append(element);
                    i += element.Length;
                    while (i < run.T.Length && char.IsWhiteSpace(run.T[i])) letter.Append(run.T[i++]);
                    RunFmt piece = run.With(letter.ToString());
                    if (!string.IsNullOrWhiteSpace(element))
                    {
                        last = color(total <= 1 ? 0 : Math.Min(1, n / (double)(total - 1)));
                        n += element.Length;
                    }
                    if (last != null) piece.Text = last;
                    Runs.Insert(at++, piece);
                }
            }
        }

        /// <summary>The codes that belong to the whole line, without the word effect.</summary>
        private StringBuilder LineCodes()
        {
            StringBuilder head = new StringBuilder();
            if (Align != null) head.Append("\\an").Append(Align.Value);
            if (PosX != null && PosY != null && !HasMove) head.Append("\\pos(").Append(Util.Num(PosX.Value)).Append(",").Append(Util.Num(PosY.Value)).Append(")");
            if (FadeIn > 0 || FadeOut > 0) head.AppendFormat(Util.Inv, "\\fad({0},{1})", FadeIn, FadeOut);
            if (Shake > 0) head.AppendFormat(Util.Inv, "\\ytshake({0})", Shake);
            if (Chroma) head.Append("\\ytchroma");
            foreach (string e in Extra) head.Append(e);
            return head;
        }

        public string ToAss(SubStyle st, long durationMs)
        {
            Merge();
            StringBuilder head = LineCodes();
            Dictionary<int, string> marks = WriteEffect(head, durationMs);

            StringBuilder sb = new StringBuilder();
            RunFmt prev = new RunFmt();
            int at = 0;
            bool first = true;
            foreach (RunFmt run in Runs)
            {
                for (int i = 0; i < run.T.Length; i++, at++)
                {
                    StringBuilder tags = new StringBuilder();
                    if (first) tags.Append(head);
                    if (i == 0)
                    {
                        bool colorChanged = AppendLook(tags, prev, run, st);
                        if (ShiftTo != null && (first || colorChanged)) tags.Append("\\t(\\c").Append(Util.TagColor(ShiftTo.Value)).Append(")");
                        if (Grow && first) tags.Append(GrowCode(st));
                        prev = run;
                    }
                    string k;
                    if (marks.TryGetValue(at, out k)) tags.Append(k);
                    first = false;
                    if (tags.Length > 0) sb.Append('{').Append(tags).Append('}');
                    AppendChar(sb, run.T[i]);
                }
            }
            if (first && head.Length > 0) sb.Append('{').Append(head).Append('}');
            return sb.ToString();
        }

        // From his normal 97.5% to 131%, which is what shouting looks like on Dream's videos.
        private static string GrowCode(SubStyle st) { return "\\t(0,450,\\fs" + Util.Num(Math.Round(st.Size * 1.346, 1)) + ")"; }

        private static void AppendChar(StringBuilder sb, char c)
        {
            if (c == '\n') sb.Append("\\N");
            else if (c == '\u00A0') sb.Append("\\h");
            else if (c != '\r') sb.Append(c);
            // An empty block keeps a typed backslash from joining the next letter into a line break code.
            if (c == '\\') sb.Append("{}");
        }

        private static bool AppendLook(StringBuilder t, RunFmt a, RunFmt b, SubStyle st)
        {
            bool colorChanged = false;
            if (a.B != b.B) t.Append("\\b").Append((b.B ?? st.Bold) ? 1 : 0);
            if (a.I != b.I) t.Append("\\i").Append((b.I ?? st.Italic) ? 1 : 0);
            if (a.U != b.U) t.Append("\\u").Append((b.U ?? st.Underline) ? 1 : 0);
            if (a.Font != b.Font) t.Append("\\fn").Append(b.Font ?? st.Font);
            if (a.Size != b.Size) t.Append("\\fs").Append(Util.Num(b.Size ?? st.Size));
            Color ta = a.Text ?? st.Primary, tb = b.Text ?? st.Primary;
            if (Util.Solid(ta) != Util.Solid(tb)) { t.Append("\\c").Append(Util.TagColor(tb)); colorChanged = true; }
            if (ta.A != tb.A) t.Append("\\1a").Append(Util.TagAlpha(tb.A));
            if (st.HasBox)
            {
                Color xa = a.Box ?? st.Outline, xb = b.Box ?? st.Outline;
                if (Util.Solid(xa) != Util.Solid(xb)) t.Append("\\3c").Append(Util.TagColor(xb));
                if (xa.A != xb.A) t.Append("\\3a").Append(Util.TagAlpha(xb.A));
            }
            if (a.Edge != b.Edge)
            {
                if (st.HasOutlineEdge) t.Append("\\3c").Append(Util.TagColor(b.Edge ?? Util.Solid(st.Outline)));
                if (st.HasShadow) t.Append("\\4c").Append(Util.TagColor(b.Edge ?? Util.Solid(st.Back)));
            }
            return colorChanged;
        }
    }
}
