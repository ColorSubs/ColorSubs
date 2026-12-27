using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Media;

namespace YTColorSubtitles
{
    /// <summary>A ready-made look for a subtitle: its colors, font and edge, and the effects that belong to it.</summary>
    public class Preset
    {
        public string Group, Name;
        /// <summary>The color of the text. With a blend this is only for what is typed later.</summary>
        public string Text = "#FFFFFF";
        /// <summary>255 for text nobody can see through.</summary>
        public byte TextAlpha = 255;
        /// <summary>Colors the letters go through from the first to the last one.</summary>
        public string[] Blend;
        public EdgeType Edge;
        public string EdgeColor = "#000000";
        public string Box;
        /// <summary>How much of the video the box covers, 255 for all of it.</summary>
        public byte BoxAlpha = 255;
        public string Font = "Roboto";
        /// <summary>1 is the normal size.</summary>
        public double Size = 1;
        public bool Bold, Italic, Underline;
        public KaraokeMode Words;
        /// <summary>The color of the word that is said now, and of the words that come later.</summary>
        public string Sung, Unsung;
        public int Shake, FadeIn, FadeOut;
        public bool Grow, Chroma;
        /// <summary>The text slowly changes to this color.</summary>
        public string ShiftTo;

        /// <summary>What moves, in a few words.</summary>
        public string Effects
        {
            get
            {
                List<string> list = new List<string>();
                if (Shake > 0) list.Add("shakes");
                if (Grow) list.Add("gets bigger");
                if (Chroma) list.Add("splits into colors");
                if (ShiftTo != null) list.Add("changes color");
                switch (Words)
                {
                    case KaraokeMode.WordByWord: list.Add("words appear one by one"); break;
                    case KaraokeMode.Highlight: list.Add("words fill with color"); break;
                    case KaraokeMode.CurrentWord: list.Add("the word being said has another color"); break;
                    case KaraokeMode.SmoothFade: list.Add("a color glides over the words"); break;
                    case KaraokeMode.GlowWord: list.Add("the word being said glows"); break;
                    case KaraokeMode.BoxWord: list.Add("the word being said gets a box"); break;
                    case KaraokeMode.PopWord: list.Add("the word being said pops out"); break;
                    case KaraokeMode.Glitch: list.Add("words glitch in"); break;
                }
                if (FadeIn > 0 && FadeOut > 0) list.Add("fades in and out");
                else if (FadeIn > 0) list.Add("fades in");
                else if (FadeOut > 0) list.Add("fades out");
                string s = string.Join(", ", list);
                return s.Length == 0 ? "" : char.ToUpperInvariant(s[0]) + s.Substring(1);
            }
        }
    }

    public static class Presets
    {
        private const string Glow = "Neon", Mix = "Color blends", Mood = "Voices and moods", Boxed = "Boxes", Plain = "Simple", Word = "Word by word";
        private const string Comic = "Comic Sans MS", Type = "Courier New", Screen = "Lucida Console", Book = "Times New Roman", Pen = "Monotype Corsiva", Caps = "Carrois Gothic SC";

        public static readonly Preset[] All =
        {
            // The normal look of YouTube, with its red gliding over the words.
            new Preset { Group = Plain, Name = "YouTube", Text = "#FFFFFF", Box = "#080808", BoxAlpha = 191, Words = KaraokeMode.SmoothFade, Sung = "#FF4655", FadeIn = 200, FadeOut = 200 },
            new Preset { Group = Plain, Name = "Clean white", Text = "#FFFFFF", Edge = EdgeType.Glow, FadeIn = 150, FadeOut = 150 },
            new Preset { Group = Plain, Name = "Big and bold", Text = "#FFFFFF", Edge = EdgeType.Glow, Bold = true, Grow = true },
            new Preset { Group = Plain, Name = "Movie", Text = "#FFE45C", Edge = EdgeType.Soft, FadeIn = 300, FadeOut = 300 },
            new Preset { Group = Plain, Name = "Old movie", Text = "#FFFFFF", Edge = EdgeType.Soft, Font = Book, Italic = true, Shake = 2, FadeIn = 500, FadeOut = 500 },
            new Preset { Group = Plain, Name = "Raised", Text = "#E2E6EA", Edge = EdgeType.Bevel, EdgeColor = "#222222", Bold = true, Words = KaraokeMode.SmoothFade, Sung = "#FFC94D" },
            new Preset { Group = Plain, Name = "Small", Text = "#F0F0F0", Edge = EdgeType.Glow, Size = 0.8, FadeIn = 200, FadeOut = 200 },

            // A neon sign: the light runs along with the voice.
            Neon("Neon pink", "#FFE3F1", "#8F1853", "#FF2D95"), Neon("Neon red", "#FFE8E8", "#8A1010", "#FF1F1F"),
            Neon("Neon orange", "#FFF1E0", "#8F3C00", "#FF6A00"), Neon("Neon gold", "#FFF9DB", "#7A5600", "#FFB800"),
            Neon("Neon green", "#EEFFE6", "#0E620E", "#1FD61F"), Neon("Neon aqua", "#E3FFFD", "#00636B", "#00D5E5"),
            Neon("Neon blue", "#E6F1FF", "#114692", "#1E7BFF"), Neon("Neon purple", "#F3E6FF", "#561A8F", "#9B30FF"),

            new Preset { Group = Mix, Name = "Rainbow", Text = "#FFE84A", Blend = new[] { "#FF5C5C", "#FFA63D", "#FFE84A", "#6BEA6B", "#4ADFFF", "#8CA0FF", "#E08CFF" }, Edge = EdgeType.Glow, Bold = true, Words = KaraokeMode.Highlight, Unsung = "#8A8A94" },
            new Preset { Group = Mix, Name = "Fire", Text = "#FFA51F", Blend = new[] { "#FFEE58", "#FFA51F", "#FF4B2B" }, Edge = EdgeType.Glow, EdgeColor = "#4A0A00", Bold = true, Shake = 6 },
            new Preset { Group = Mix, Name = "Sunset", Text = "#FF8A9A", Blend = new[] { "#FFD36E", "#FF7A8F", "#C77DFF" }, Edge = EdgeType.Glow, EdgeColor = "#2E0B3D", Bold = true, ShiftTo = "#9A7BFF", FadeIn = 300, FadeOut = 500 },
            new Preset { Group = Mix, Name = "Peach", Text = "#FFC3A0", Blend = new[] { "#FFE8C2", "#FFC3A0", "#FF9A9E" }, Edge = EdgeType.Soft, EdgeColor = "#4A1C1C", Bold = true, Words = KaraokeMode.SmoothFade, Sung = "#FF5F7A" },
            new Preset { Group = Mix, Name = "Candy", Text = "#FFE08A", Blend = new[] { "#FF9BD2", "#FFE08A", "#9BE8FF" }, Edge = EdgeType.Glow, EdgeColor = "#6B1F52", Bold = true, Words = KaraokeMode.PopWord, Sung = "#FFFFFF" },
            new Preset { Group = Mix, Name = "Galaxy", Text = "#E29BFF", Blend = new[] { "#A48BFF", "#FF8AEA", "#80D8FF" }, Edge = EdgeType.Glow, EdgeColor = "#1A0B3D", Bold = true, Words = KaraokeMode.GlowWord, Sung = "#7A3BFF", FadeIn = 400, FadeOut = 400 },
            new Preset { Group = Mix, Name = "Ice", Text = "#A8E8FF", Blend = new[] { "#FFFFFF", "#A8E8FF", "#5CB8FF" }, Edge = EdgeType.Glow, EdgeColor = "#06304F", Bold = true, Words = KaraokeMode.Highlight, Unsung = "#6D8494", FadeIn = 300 },
            new Preset { Group = Mix, Name = "Ocean", Text = "#55C2FF", Blend = new[] { "#7DFFF2", "#55C2FF", "#5C8DFF" }, Edge = EdgeType.Glow, EdgeColor = "#001C4D", Bold = true, Words = KaraokeMode.SmoothFade, Sung = "#FFFFFF" },
            new Preset { Group = Mix, Name = "Mint", Text = "#8CF5C6", Blend = new[] { "#E6FFF3", "#8CF5C6", "#3FD8A0" }, Edge = EdgeType.Soft, EdgeColor = "#053B2A", Bold = true, Words = KaraokeMode.WordByWord },
            new Preset { Group = Mix, Name = "Toxic", Text = "#A6F52A", Blend = new[] { "#F0FF4D", "#A6F52A", "#3FD62B" }, Edge = EdgeType.Glow, EdgeColor = "#0E3300", Bold = true, Shake = 4, Chroma = true },
            new Preset { Group = Mix, Name = "Gold", Text = "#F7CB52", Blend = new[] { "#FFE58A", "#F7CB52", "#D99A1C", "#F7CB52" }, Edge = EdgeType.Hard, EdgeColor = "#4A2E00", Bold = true, Words = KaraokeMode.SmoothFade, Sung = "#FFFFFF" },
            new Preset { Group = Mix, Name = "Silver", Text = "#C3CCD6", Blend = new[] { "#E4E9EE", "#C3CCD6", "#98A3B0", "#C3CCD6" }, Edge = EdgeType.Hard, EdgeColor = "#23282E", Bold = true, Words = KaraokeMode.SmoothFade, Sung = "#7FD4FF" },

            new Preset { Group = Mood, Name = "Shouting", Text = "#FFE600", Edge = EdgeType.Hard, EdgeColor = "#B00000", Size = 1.1, Bold = true, Grow = true, Shake = 5 },
            new Preset { Group = Mood, Name = "Whisper", Text = "#C9D2DC", Edge = EdgeType.Soft, Size = 0.8, Italic = true, FadeIn = 300, FadeOut = 300 },
            new Preset { Group = Mood, Name = "Thinking", Text = "#BFE3FF", Edge = EdgeType.Soft, EdgeColor = "#0B2239", Italic = true, Words = KaraokeMode.WordByWord, FadeOut = 400 },
            new Preset { Group = Mood, Name = "Scary", Text = "#FF2A2A", Edge = EdgeType.Glow, Font = Book, Size = 1.15, Bold = true, Shake = 8 },
            new Preset { Group = Mood, Name = "Ghost", Text = "#E6F2FF", Edge = EdgeType.Glow, EdgeColor = "#5B7FA6", Font = Pen, Size = 1.15, FadeIn = 700, FadeOut = 700 },
            new Preset { Group = Mood, Name = "Love", Text = "#FF9CC6", Edge = EdgeType.Glow, EdgeColor = "#8E1350", Font = Pen, Size = 1.2, Bold = true, Words = KaraokeMode.PopWord, Sung = "#FFFFFF" },
            new Preset { Group = Mood, Name = "Fairy tale", Text = "#FFE9A8", Edge = EdgeType.Glow, EdgeColor = "#4B2A66", Font = Pen, Size = 1.2, Words = KaraokeMode.GlowWord, Sung = "#E08A00", FadeIn = 300, FadeOut = 300 },
            new Preset { Group = Mood, Name = "Royal", Text = "#FFD75E", Edge = EdgeType.Glow, EdgeColor = "#5A1E8C", Font = Caps, Size = 1.1, Bold = true, Words = KaraokeMode.SmoothFade, Sung = "#FFFFFF" },
            new Preset { Group = Mood, Name = "Medieval", Text = "#F0DFB8", Edge = EdgeType.Hard, EdgeColor = "#3B1F0B", Font = "Fancy Gothic", Size = 1.1, FadeIn = 500, FadeOut = 500 },
            new Preset { Group = Mood, Name = "Comic", Text = "#FFFFFF", Edge = EdgeType.Hard, EdgeColor = "#111111", Font = Comic, Size = 1.1, Bold = true, Words = KaraokeMode.PopWord, Sung = "#FFE600" },
            new Preset { Group = Mood, Name = "Bubbles", Text = "#8FE3FF", Edge = EdgeType.Soft, EdgeColor = "#003A66", Font = "Fancy Bubbles", Words = KaraokeMode.PopWord, Sung = "#FFFFFF" },
            new Preset { Group = Mood, Name = "Retro game", Text = "#FFF04D", Edge = EdgeType.Hard, EdgeColor = "#D4002F", Font = Screen, Bold = true, Words = KaraokeMode.WordByWord },
            new Preset { Group = Mood, Name = "Robot", Text = "#7DF9FF", Edge = EdgeType.Glow, EdgeColor = "#00424A", Font = Screen, Words = KaraokeMode.Glitch, Unsung = "#4F7E82" },
            new Preset { Group = Mood, Name = "Radio", Text = "#F2E3C6", Box = "#2B2118", BoxAlpha = 200, Font = Type, Italic = true, Shake = 3 },
            new Preset { Group = Mood, Name = "Glitch", Text = "#FFFFFF", Edge = EdgeType.None, Bold = true, Chroma = true, Shake = 6 },
            new Preset { Group = Mood, Name = "Getting angry", Text = "#FFFFFF", Edge = EdgeType.Glow, Bold = true, ShiftTo = "#FF1F1F", Grow = true },

            new Preset { Group = Boxed, Name = "News", Text = "#FFFFFF", Box = "#0B4DA2", Bold = true, Words = KaraokeMode.CurrentWord, Sung = "#FFD94A", FadeIn = 200, FadeOut = 200 },
            new Preset { Group = Boxed, Name = "Breaking news", Text = "#FFFFFF", Box = "#C4120E", Bold = true, Grow = true },
            new Preset { Group = Boxed, Name = "Warning", Text = "#1A1400", Box = "#FFD400", Bold = true, Shake = 5 },
            new Preset { Group = Boxed, Name = "Message", Text = "#FFFFFF", Box = "#1A7F37", Words = KaraokeMode.WordByWord },
            new Preset { Group = Boxed, Name = "Paper", Text = "#2A2118", Box = "#F5EBD3", Font = Book, Words = KaraokeMode.CurrentWord, Sung = "#C2300C" },
            new Preset { Group = Boxed, Name = "Black on white", Text = "#111111", Box = "#FFFFFF", Words = KaraokeMode.BoxWord, Sung = "#FFE14D" },
            new Preset { Group = Boxed, Name = "Chalkboard", Text = "#F4F7F2", Box = "#1F4D3A", Font = Comic, Words = KaraokeMode.Highlight, Unsung = "#6F9282" },
            new Preset { Group = Boxed, Name = "Hacker", Text = "#39FF14", Box = "#000000", BoxAlpha = 225, Font = Type, Bold = true, Words = KaraokeMode.WordByWord },
            new Preset { Group = Boxed, Name = "See-through", Text = "#FFFFFF", Box = "#000000", BoxAlpha = 90, FadeIn = 400, FadeOut = 400 },

            new Preset { Group = Word, Name = "Short video", Text = "#FFFFFF", Edge = EdgeType.Glow, Size = 1.25, Bold = true, Words = KaraokeMode.CurrentWord, Sung = "#FFE600" },
            new Preset { Group = Word, Name = "Party words", Text = "#FFFFFF", Edge = EdgeType.Glow, EdgeColor = "#5A1E8C", Bold = true, Words = KaraokeMode.PopWord, Sung = "#FF6AD5" },
            new Preset { Group = Word, Name = "Marker pen", Text = "#FFFFFF", Edge = EdgeType.Glow, Bold = true, Words = KaraokeMode.BoxWord, Sung = "#FFE600" },
            new Preset { Group = Word, Name = "Magic glow", Text = "#FFFFFF", Edge = EdgeType.Glow, Bold = true, Words = KaraokeMode.GlowWord, Sung = "#00C2FF" },
            new Preset { Group = Word, Name = "Sing along", Text = "#FFFFFF", Edge = EdgeType.Glow, EdgeColor = "#1E4FD8", Bold = true, Words = KaraokeMode.Highlight, Unsung = "#8C96AA" },
            new Preset { Group = Word, Name = "Slow song", Text = "#FFFFFF", Edge = EdgeType.Soft, Italic = true, Words = KaraokeMode.SmoothFade, Sung = "#7DE8FF" },
            new Preset { Group = Word, Name = "One by one", Text = "#FFFFFF", Edge = EdgeType.Hard, Bold = true, Words = KaraokeMode.WordByWord },
            new Preset { Group = Word, Name = "Broken TV", Text = "#E8FFE8", Edge = EdgeType.None, Font = Screen, Words = KaraokeMode.Glitch, Unsung = "#6A7A6A" }
        };

        private static Preset Neon(string name, string text, string dim, string bright)
        {
            return new Preset { Group = Glow, Name = name, Text = text, Edge = EdgeType.Glow, EdgeColor = dim, Bold = true, Words = KaraokeMode.GlowWord, Sung = bright };
        }

        private static Color Hex(string s, byte alpha = 255)
        {
            Color c;
            Util.TryHtml(s, out c);
            return Color.FromArgb(alpha, c.R, c.G, c.B);
        }

        /// <summary>The preset a style belongs to, or null for any other style.</summary>
        public static Preset Of(SubStyle st)
        {
            return All.Concat(Mine).FirstOrDefault(p => st.Name == p.Name || st.Name.StartsWith(p.Name + " + ", StringComparison.Ordinal));
        }

        // ---------------------------------------------------------------- The ones the user made

        public const string MyGroup = "My presets";
        // Not a constant, so the tests have presets of their own.
        public static string FileName = Path.Combine(SpeechTools.Root, "presets.json");
        private static List<Preset> _mine;

        /// <summary>The looks the user saved. They are the same in every file and every video.</summary>
        public static List<Preset> Mine { get { return _mine ?? (_mine = ReadMine()); } }

        public static void ReadAgain() { _mine = null; }

        private static List<Preset> ReadMine()
        {
            if (!File.Exists(FileName)) return new List<Preset>();
            try
            {
                List<Preset> list = new JavaScriptSerializer().Deserialize<List<Preset>>(File.ReadAllText(FileName, Encoding.UTF8)) ?? new List<Preset>();
                Color c;
                list = list.Where(p => p != null && !string.IsNullOrWhiteSpace(p.Name) && p.Text != null && Util.TryHtml(p.Text, out c) && p.Font != null && p.Size > 0).ToList();
                foreach (Preset p in list) p.Group = MyGroup;
                return list;
            }
            catch (Exception ex)
            {
                if (ex is IOException || ex is UnauthorizedAccessException) return new List<Preset>();
                // Somebody changed the file by hand and made a mistake. It is kept under another name, so nothing in it is lost.
                try { File.Copy(FileName, FileName + ".damaged", true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                return new List<Preset>();
            }
        }

        private static void WriteMine(List<Preset> list)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            string part = FileName + ".part";
            File.WriteAllText(part, new JavaScriptSerializer().Serialize(list), new UTF8Encoding(false));
            if (File.Exists(FileName)) File.Delete(FileName);
            File.Move(part, FileName);
            _mine = list;
        }

        /// <summary>Saves a look, instead of an older one with the same name.</summary>
        public static void Add(Preset p)
        {
            List<Preset> list = Mine.ToList();
            int at = list.FindIndex(x => Same(x.Name, p.Name));
            if (at >= 0) list[at] = p; else list.Add(p);
            WriteMine(list);
        }

        public static void Remove(Preset p) { WriteMine(Mine.Where(x => !Same(x.Name, p.Name)).ToList()); }

        private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        /// <summary>A name without the signs that have a meaning in subtitle files.</summary>
        public static string CleanName(string name) { return Regex.Replace(Regex.Replace(name ?? "", @"[,\r\n\t|={}\\+]", " "), @"\s+", " ").Trim(); }

        /// <summary>Why a name can't be used, or null when it can.</summary>
        public static string Problem(string name)
        {
            string n = CleanName(name);
            if (n.Length == 0) return "Write a name first.";
            if (All.Any(p => Same(p.Name, n)) || CrewPreset.People.Any(p => Same(p.StyleName, n)) || SubStyle.Presets().Any(s => Same(s.Name, n))) return "\"" + n + "\" is already the name of a look in the app. Choose another one.";
            return null;
        }

        /// <summary>A name that isn't used yet: "My look", "My look 2" and so on.</summary>
        public static string FreeName()
        {
            for (int i = 1; ; i++)
            {
                string n = i == 1 ? "My look" : "My look " + i;
                if (!Mine.Any(p => Same(p.Name, n))) return n;
            }
        }

        /// <summary>Reads the whole look of a line. When its words look different, the look that most of the text has counts.</summary>
        public static Preset FromLine(SubLine l, string name)
        {
            SubStyle st = l.StyleObject;
            RichLine r = RichLine.Parse(l.Text, st, l.Duration);
            List<RunFmt> letters = r.Runs.SelectMany(run => run.T.Where(c => !char.IsWhiteSpace(c)).Select(c => run)).ToList(), parts = new List<RunFmt>();
            foreach (RunFmt x in letters) if (parts.Count == 0 || !parts[parts.Count - 1].SameLook(x)) parts.Add(x);
            RunFmt look = new RunFmt();
            if (letters.Count > 0) look = parts.OrderByDescending(p => letters.Count(x => x.SameLook(p))).First();
            Color text = look.Text ?? st.Primary, box = look.Box ?? st.BoxColor;
            Preset n = new Preset
            {
                Group = MyGroup, Name = CleanName(name), Text = Html(text), TextAlpha = text.A,
                Edge = st.Edge, EdgeColor = Html(look.Edge ?? st.EdgeColor), Box = st.HasBox ? Html(box) : null, BoxAlpha = st.HasBox ? box.A : (byte)255,
                Font = look.Font ?? st.Font, Size = Math.Round((look.Size ?? st.Size) / l.Doc.BaseStyle.Size, 4),
                Bold = look.B ?? st.Bold, Italic = look.I ?? st.Italic, Underline = look.U ?? st.Underline,
                Words = r.Karaoke, Shake = r.Shake, FadeIn = r.FadeIn, FadeOut = r.FadeOut, Grow = r.Grow, Chroma = r.Chroma,
                ShiftTo = r.ShiftTo == null ? null : Html(r.ShiftTo.Value)
            };
            if (r.Karaoke == KaraokeMode.Highlight || r.Karaoke == KaraokeMode.Glitch) n.Unsung = Html(r.Unsung);
            else if (r.Karaoke != KaraokeMode.None && r.Karaoke != KaraokeMode.WordByWord) n.Sung = Html(r.Sung);
            // A rainbow or a gradient: enough of its colors to paint it again over any text.
            if (parts.Count >= 4 && letters.Count < 2.5 * parts.Count)
            {
                int stops = Math.Min(16, letters.Count);
                n.Blend = Enumerable.Range(0, stops).Select(i => Html(letters[(int)Math.Round(i * (letters.Count - 1) / (double)(stops - 1))].Text ?? st.Primary)).ToArray();
                n.Text = n.Blend[stops / 2];
                n.TextAlpha = 255;
            }
            return n;
        }

        private static string Html(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }

        private static bool SameStyle(SubStyle a, SubStyle b)
        {
            SubStyle x = a.Clone();
            x.Name = b.Name;
            return x.ToAss() == b.ToAss() && a.Edge == b.Edge;
        }

        /// <summary>Finds the style of a preset, or makes it. It is only added to a file when it is used.</summary>
        public static SubStyle StyleFor(SubDoc doc, Preset p)
        {
            SubStyle there = doc.Styles.FirstOrDefault(s => s.Name == p.Name);
            bool mine = p.Group == MyGroup;
            if (there != null && !mine) return there;
            SubStyle st = new SubStyle
            {
                Name = p.Name, Primary = Hex(p.Text, p.TextAlpha), Font = p.Font, Bold = p.Bold, Italic = p.Italic, Underline = p.Underline, Auto = true,
                Size = Math.Round(doc.BaseStyle.Size * p.Size, 2)
            };
            st.SetLook(p.Edge, Hex(p.EdgeColor), p.Box != null, p.Box != null ? Hex(p.Box, p.BoxAlpha) : SubStyle.DefaultBox);
            // A look with this name can be different by now, or somebody else's. Lines that use the old one must not change by themselves.
            for (int i = 2; there != null; i++)
            {
                if (SameStyle(there, st)) return there;
                st.Name = p.Name + " + " + i.ToString(Util.Inv);
                there = doc.Styles.FirstOrDefault(s => s.Name == st.Name);
            }
            doc.Styles.Add(st);
            return st;
        }

        /// <summary>The color at a place in a blend, from 0 to 1.</summary>
        public static Color BlendAt(IList<Color> colors, double t)
        {
            double at = Math.Max(0, Math.Min(1, t)) * (colors.Count - 1);
            int i = Math.Min(colors.Count - 1, (int)at), j = Math.Min(colors.Count - 1, i + 1);
            double f = at - i;
            Color a = colors[i], b = colors[j];
            return Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * f), (byte)Math.Round(a.G + (b.G - a.G) * f), (byte)Math.Round(a.B + (b.B - a.B) * f));
        }

        /// <summary>Takes away the effects that came with the preset a line has now. What the user added stays.</summary>
        public static void TakeOff(RichLine r, SubStyle old)
        {
            Preset was = Of(old);
            if (was == null) return;
            if (was.Shake > 0) r.Shake = 0;
            if (was.Grow) r.Grow = false;
            if (was.Chroma) r.Chroma = false;
            if (was.FadeIn + was.FadeOut > 0) r.FadeIn = r.FadeOut = 0;
            if (was.ShiftTo != null) r.ShiftTo = null;
            if (was.Words != KaraokeMode.None && r.Karaoke == was.Words) r.Karaoke = KaraokeMode.None;
            if (was.Blend != null) foreach (RunFmt run in r.Runs) run.Text = null;
        }

        /// <summary>
        /// Gives lines the look of a preset. "words" is a word effect that was asked for separately and wins from the one of the preset.
        /// Returns how many lines have codes that can't be rewritten and were left alone.
        /// </summary>
        public static int Apply(SubDoc doc, IEnumerable<SubLine> lines, Preset p, KaraokeMode? words = null)
        {
            int skipped = 0;
            foreach (SubLine l in lines.ToList())
            {
                SubStyle old = l.StyleObject;
                RichLine r = RichLine.Parse(l.Text, old, l.Duration);
                if (r.Advanced) { skipped++; continue; }
                SubStyle st = StyleFor(doc, p);
                TakeOff(r, old);
                if (CrewPreset.PersonOf(old) != null)
                {
                    // The rows and the dark words belong to that look.
                    if (!Track.Has(l))
                    {
                        r.Align = null;
                        r.PosX = r.PosY = null;
                    }
                    if (words == null) r.Karaoke = KaraokeMode.None;
                }
                foreach (RunFmt run in r.Runs)
                {
                    run.Text = run.Edge = run.Box = null;
                    run.Font = null;
                    run.Size = null;
                    if (run.B == st.Bold) run.B = null;
                    if (run.I == st.Italic) run.I = null;
                    if (run.U == st.Underline) run.U = null;
                }
                if (p.Shake > 0) r.Shake = p.Shake;
                if (p.Grow) r.Grow = true;
                if (p.Chroma) r.Chroma = true;
                if (p.FadeIn + p.FadeOut > 0) { r.FadeIn = p.FadeIn; r.FadeOut = p.FadeOut; }
                if (p.ShiftTo != null) r.ShiftTo = Hex(p.ShiftTo);
                if (words != null) r.Karaoke = words.Value;
                else if (p.Words != KaraokeMode.None) r.Karaoke = p.Words;
                if (p.Sung != null) r.Sung = Hex(p.Sung);
                r.Unsung = p.Unsung != null ? Hex(p.Unsung) : Color.FromRgb(140, 140, 140);
                r.Merge();
                if (p.Blend != null)
                {
                    List<Color> colors = p.Blend.Select(c => Hex(c)).ToList();
                    r.ColorLetters(0, r.Plain.Length, t => BlendAt(colors, t));
                }
                l.Style = st.Name;
                l.Text = r.ToAss(st, l.Duration);
            }
            return skipped;
        }

        /// <summary>A file with only this preset in it, showing its own name. For the gallery.</summary>
        public static SubDoc Sample(Preset p, long length)
        {
            SubDoc d = new SubDoc { Styles = new List<SubStyle> { new SubStyle() } };
            SubLine l = d.Add(0, length, "Default", p.Name);
            Apply(d, d.Lines, p);
            RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
            r.Align = 5;
            l.Text = r.ToAss(l.StyleObject, l.Duration);
            return d;
        }
    }
}
