using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using YTSubConverter.Shared;
using YTSubConverter.Shared.Formats;
using YTSubConverter.Shared.Formats.Ass;

namespace YTColorSubtitles
{
    public static class CoreTests
    {
        static int passed, failed;

        static void Check(string name, bool ok, string detail = "")
        {
            if (ok) passed++; else { failed++; Console.WriteLine("FAIL  " + name + "  " + detail); }
        }

        static string Ytt(string ass, List<AssStyleOptions> options)
        {
            StringWriter w = new StringWriter();
            new YttDocument(new AssDocument(new StringReader(ass), options)).Save(w);
            return w.ToString();
        }

        static string Ours(SubDoc d)
        {
            YouTubeConverter.Job j = YouTubeConverter.Prepare(d, d.Lines);
            return Ytt(j.Ass, j.Options);
        }

        public static int Main(string[] args)
        {
            int rich = 0, code = 0;
            foreach (string file in Directory.GetFiles(args[0], "*.ass"))
            {
                string name = Path.GetFileName(file), text = File.ReadAllText(file);
                SubDoc d = SubDoc.ParseAss(text);
                List<AssStyleOptions> opts = YouTubeConverter.Prepare(d, d.Lines).Options;
                // Shake and glitch effects are random, so their files differ on every run even for the same input.
                bool random = Regex.IsMatch(text, @"\\ytshake|\\ytktGlitch");
                string direct = Ytt(text, opts);

                if (!random) Check(name + ": export equals YTSubConverter on the original", Ours(d) == direct);
                SubDoc again = SubDoc.ParseAss(d.ToAss());
                Check(name + ": save and reopen is stable", again.ToAss() == d.ToAss());
                if (!random) Check(name + ": reopened file exports the same", Ours(again) == direct);

                // Every line the button editor accepts must export the same after it is rewritten.
                foreach (SubLine l in d.Lines)
                {
                    if (l.IsComment) continue;
                    RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                    if (r.Advanced) { code++; continue; }
                    rich++;
                    string before = l.Text, after = r.ToAss(l.StyleObject, l.Duration);
                    if (Regex.IsMatch(before, @"\\ytshake|\\ytktGlitch")) continue;
                    SubDoc one = SubDoc.ParseAss(d.ToAss());
                    one.Lines.Clear();
                    SubLine x = one.Add(l.Start, l.End, l.Style, before);
                    string a = Ours(one);
                    x.Text = after;
                    string b = Ours(one);
                    Check(name + " line " + l.Index + ": rewritten line exports the same", a == b, "\n   before " + before + "\n   after  " + after);
                }
            }
            Console.WriteLine("lines editable with buttons: " + rich + ", lines edited as code: " + code);

            // Building effects with the editor's own model.
            SubDoc n = SubDoc.CreateNew();
            SubStyle glow = n.FindStyle("Pink glow"), box = n.FindStyle("Default");
            RichLine e = RichLine.Parse("Hello big world", box, 3000);
            e.Slice(6, 9)[0].Text = Color.FromRgb(255, 0, 0);
            Check("red word", e.ToAss(box, 3000) == @"Hello {\c&H0000FF&}big{\c&HFFFFFF&} world", e.ToAss(box, 3000));
            n.Lines[0].Text = e.ToAss(box, 3000);
            string y = Ours(n);
            Check("red word reaches the YouTube file", y.Contains("fc=\"#FF0000\"") && y.Contains(">big"), y);

            e.ColorLetters(0, 15, t => Util.FromHsv(t * 300, 1, 1));
            string rainbow = e.ToAss(box, 3000);
            Check("rainbow has a color per letter", Regex.Matches(rainbow, @"\\c&H").Count == 13, rainbow);
            Check("rainbow text is unchanged", Util.StripTags(rainbow) == "Hello big world", rainbow);
            RichLine back = RichLine.Parse(rainbow, box, 3000);
            Check("rainbow stays editable with buttons", !back.Advanced && back.ToAss(box, 3000) == rainbow);

            foreach (KaraokeMode mode in new[] { KaraokeMode.WordByWord, KaraokeMode.Highlight })
            {
                RichLine k = RichLine.Parse("Sing this song\\Nwith me", glow, 4000);
                k.Karaoke = mode; k.FadeIn = 200; k.Chroma = mode == KaraokeMode.Highlight;
                string s = k.ToAss(glow, 4000);
                RichLine kb = RichLine.Parse(s, glow, 4000);
                Check(mode + " stays editable", !kb.Advanced && kb.Karaoke == mode && kb.ToAss(glow, 4000) == s, s);
                n.Lines[0].Style = "Pink glow"; n.Lines[0].End = 4000; n.Lines[0].Text = s;
                YouTubeConverter.Result res = YouTubeConverter.Preview(YouTubeConverter.Prepare(n, n.Lines));
                Check(mode + " converts to several steps", res.Lines.Count >= 5, res.Lines.Count.ToString());
            }

            RichLine all = RichLine.Parse("Everything", glow, 3000);
            all.Align = 8; all.PosX = 640; all.PosY = 100.5; all.FadeIn = 150; all.FadeOut = 250; all.Shake = 12; all.Chroma = true; all.ShiftTo = Color.FromRgb(0, 255, 0);
            all.Runs[0].Edge = Color.FromRgb(1, 2, 3); all.Runs[0].B = false; all.Runs[0].Font = "Comic Sans MS"; all.Runs[0].Size = 57;
            string allText = all.ToAss(glow, 3000);
            RichLine allBack = RichLine.Parse(allText, glow, 3000);
            Check("all effects together survive", !allBack.Advanced && allBack.ToAss(glow, 3000) == allText, allText);

            foreach (EdgeType edge in new[] { EdgeType.Glow, EdgeType.Hard, EdgeType.Soft, EdgeType.Bevel })
                foreach (bool withBox in new[] { false, true })
                {
                    SubDoc v = SubDoc.CreateNew();
                    SubStyle s = v.Variant(v.FindStyle("Yellow"), edge, withBox);
                    v.Lines[0].Style = s.Name;
                    string id = edge == EdgeType.Hard ? "1" : edge == EdgeType.Bevel ? "2" : edge == EdgeType.Glow ? "3" : "4";
                    string pen = Regex.Match(Ours(v), "<pen[^>]*fc=\"#FFE600\"[^>]*>").Value;
                    Check(edge + (withBox ? " + box" : "") + " uses YouTube edge type " + id, pen.Contains("et=\"" + id + "\"") && (pen.Contains("bc=") == withBox), pen);
                    int count = v.Styles.Count;
                    v.Variant(s, edge, withBox);
                    Check("no duplicate style is made", v.Styles.Count == count);
                    Check("edge types survive saving", SubDoc.ParseAss(v.ToAss()).FindStyle(s.Name).Edge == edge);
                }

            SubDoc srt = SubDoc.ParseTimedText("1\r\n00:00:01,000 --> 00:00:02,500\r\n<i>Hi</i> {there} <font color=\"#ff0000\">red</font>\r\nrow 2\r\n\r\n2\r\n00:00:03,000 --> 00:00:04,000\r\n42\r\n");
            Check("srt import", srt.Lines.Count == 2 && srt.Lines[0].Start == 1000 && srt.Lines[0].End == 2500 && srt.Lines[1].Text == "42", srt.Lines[0].Text);
            Check("srt colors import", srt.Lines[0].Text.Contains(@"{\c&H0000FF&}red"), srt.Lines[0].Text);
            Check("srt export", SubDoc.ParseTimedText(srt.ToSrt()).Lines.Count == 2);
            SubDoc song = SubDoc.CreateNew();
            song.Lines[0].Text = "{\\an8\\fad(200,200)}Make this {\\c&H00E6FF&}yellow{\\c} word\\N \\N{\\c&H0000FF&}two \\Nred{\\r} rows{}";
            song.Add(4000, 6000, "Yellow", "{\\k50}Sing {\\k50}it");
            song.Add(3000, 3000, "Default", "no length");
            song.Add(6000, 7000, "Default", " \\N ");
            song.Add(3661234, 3662000, "Default", "\u00DEetta er s\u00ED\u00F0ast \u266A");
            string plainSrt = song.ToSrt(), colorSrt = song.ToSrt(true);
            Check("srt has only text and times", plainSrt == "1\r\n00:00:00,000 --> 00:00:03,000\r\nMake this yellow word\r\ntwo\r\nred rows\r\n\r\n2\r\n00:00:04,000 --> 00:00:06,000\r\nSing it\r\n\r\n3\r\n01:01:01,234 --> 01:01:02,000\r\n\u00DEetta er s\u00ED\u00F0ast \u266A\r\n\r\n", plainSrt);
            Check("srt with colors", colorSrt.Contains("Make this <font color=\"#ffe600\">yellow</font> word\r\n<font color=\"#ff0000\">two</font>\r\n<font color=\"#ff0000\">red</font> rows\r\n\r\n") && colorSrt.Contains("<font color=\"#ffe600\">Sing it</font>\r\n\r\n") && colorSrt.Contains("\r\n\u00DEetta er"), colorSrt);
            SubDoc colorBack = SubDoc.ParseTimedText(colorSrt);
            Check("srt with colors opens again", colorBack.Lines.Count == 3 && colorBack.ToSrt() == plainSrt && colorBack.ToSrt(true) == colorSrt, colorBack.ToSrt(true));
            SubDoc vtt = SubDoc.ParseTimedText("WEBVTT\n\n00:01.000 --> 00:02.000 align:start\nHello\n\n00:02.000 --> 00:03.000\nThere\n");
            Check("vtt import", vtt.Lines.Count == 2 && vtt.Lines[0].Text == "Hello");
            SubDoc sbv = SubDoc.ParseTimedText("0:00:01.000,0:00:02.000\nHello\n\n0:00:02.000,0:00:03.000\nThere\n");
            Check("sbv import", sbv.Lines.Count == 2 && sbv.Lines[1].Text == "There");

            string tmp = Path.Combine(args[1], "reverse.ytt");
            YouTubeConverter.Export(YouTubeConverter.Prepare(srt, srt.Lines), tmp);
            SubDoc rev = SubDoc.ParseAss(YouTubeConverter.ToAss(tmp));
            Check("a YouTube file can be opened again", rev.Lines.Count == 2 && rev.Lines[1].Text.Contains("42"), string.Join(" | ", rev.Lines.Select(l => l.Text)));

            long ms;
            Check("time parsing", Util.TryTime("0:01:02.34", out ms) && ms == 62340 && Util.TryTime("5", out ms) && ms == 5000 && Util.TryTime("1:05,5", out ms) && ms == 65500 && !Util.TryTime("abc", out ms));

            WordTimes();
            WordEffects();
            QuickWords();
            CrewLook();
            Voiceover(args[1]);
            Fonts();
            Dashes();
            SpokenLines();
            PresetLooks();
            OwnPresets(args[1]);
            Finding();
            Timing();
            Sounds();
            Songs(args[1]);
            WhoIsWho(args[1]);
            Spelled(args[1]);
            ShortSongLines();
            FixingText();
            Sight();
            AroundTheVideo();
            Following();
            KnownVoices(args[1]);
            TracksAndTwoLanguages();
            TwoHearings();
            Translating();

            Console.WriteLine("passed " + passed + ", failed " + failed);
            return failed == 0 ? 0 : 1;
        }

        static double Bright(Color c)
        {
            Func<byte, double> f = v => { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); };
            return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
        }

        static double Contrast(Color a, Color b) { double x = Bright(a), y = Bright(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

        /// <summary>Every preset must work on YouTube, be readable, have an effect, and come off again completely.</summary>
        static void PresetLooks()
        {
            string[] taken = SubStyle.Presets().Select(s => s.Name).Concat(CrewPreset.People.Select(p => p.StyleName)).ToArray();
            Check("preset names are unique", Presets.All.Select(p => p.Name).Distinct().Count() == Presets.All.Length && !Presets.All.Any(p => taken.Contains(p.Name)));
            Func<Preset, SubDoc> fresh = p =>
            {
                SubDoc d = SubDoc.CreateNew();
                d.Lines[0].Text = "Look at {\\u1}this{\\u0} subtitle\\Nin two rows";
                if (p != null) Presets.Apply(d, d.Lines, p);
                return d;
            };
            Preset last = Presets.All.First(p => p.Name == "See-through");
            string bare = fresh(last).Lines[0].Text;
            List<string> sizes = new List<string>();
            foreach (Preset p in Presets.All)
            {
                SubDoc d = fresh(p);
                SubLine l = d.Lines[0];
                RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                Check(p.Name + ": has an effect", p.Effects.Length > 0);
                Check(p.Name + ": stays editable", !r.Advanced && l.Style == p.Name && Presets.Of(l.StyleObject) == p && r.Plain == "Look at this subtitle\nin two rows", l.Text);
                YouTubeConverter.Result shown = YouTubeConverter.Preview(YouTubeConverter.Prepare(d, d.Lines));
                Check(p.Name + ": YouTube shows it moving", shown.Lines.Count + shown.Lines.Max(x => x.Sections.Count) > 5, shown.Lines.Count.ToString());
                SubStyle st = l.StyleObject;
                Color behind = st.HasBox ? Util.Solid(st.BoxColor) : st.EdgeColor;
                double least = r.Runs.Min(x => Contrast(Util.Solid(x.Text ?? st.Primary), behind));
                if (st.HasBox || st.Edge != EdgeType.None) Check(p.Name + ": can be read", least >= 3, least.ToString("0.0"));
                if (p.Sung != null && st.HasBox && p.Words != KaraokeMode.BoxWord) Check(p.Name + ": the said word can be read", Contrast(r.Sung, behind) >= 3);
                Presets.Apply(d, d.Lines, p);
                Check(p.Name + ": a second time changes nothing", d.Lines[0].Text == l.Text && r.ToAss(st, l.Duration) == l.Text);
                Check(p.Name + ": saved and opened again", SubDoc.ParseAss(d.ToAss()).Lines[0].Text == l.Text && SubDoc.ParseAss(d.ToAss()).FindStyle(p.Name).ToAss() == st.ToAss() && SubDoc.ParseAss(d.ToAss()).FindStyle(p.Name).Edge == st.Edge);
                Presets.Apply(d, d.Lines, last);
                Check(p.Name + ": comes off completely", d.Lines[0].Text == bare, d.Lines[0].Text);
                CrewPreset.Apply(d, d.Lines, CrewPreset.People[0], null);
                string dream = d.Lines[0].Text;
                Presets.Apply(d, d.Lines, p);
                CrewPreset.Apply(d, d.Lines, CrewPreset.People[0], null);
                Check(p.Name + ": and back to Color Crew", d.Lines[0].Text == dream, d.Lines[0].Text);
                SubDoc many = SubDoc.CreateNew();
                many.Lines.Clear();
                for (int i = 0; i < 300; i++) many.Add(i * 3000, i * 3000 + 2500, "Default", "This is what somebody says now");
                Presets.Apply(many, many.Lines, p);
                using (MemoryStream ms = new MemoryStream())
                {
                    string file = Path.GetTempFileName();
                    System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                    YouTubeConverter.Export(YouTubeConverter.Prepare(many, many.Lines), file);
                    sizes.Add((new FileInfo(file).Length / 1024).ToString().PadLeft(6) + " KB in " + sw.ElapsedMilliseconds + " ms " + p.Name);
                    File.Delete(file);
                }
            }
            Console.WriteLine("  300 lines for YouTube:" + string.Join(",", sizes.OrderByDescending(s => s).Take(8)) + " ... " + sizes.Min());
            // Karaoke that somebody chose stays, when the preset has none of its own.
            SubDoc k = SubDoc.CreateNew();
            RichLine sing = RichLine.Parse("Sing this with me", k.FindStyle("Default"), 3000);
            sing.Karaoke = KaraokeMode.Highlight;
            k.Lines[0].Text = sing.ToAss(k.FindStyle("Default"), 3000);
            Presets.Apply(k, k.Lines, last);
            Check("karaoke of the user stays", RichLine.Parse(k.Lines[0].Text, k.Lines[0].StyleObject, 3000).Karaoke == KaraokeMode.Highlight, k.Lines[0].Text);
            SubDoc empty = SubDoc.CreateNew();
            empty.Lines[0].Text = "";
            foreach (Preset p in Presets.All) Presets.Apply(empty, empty.Lines, p);
            Check("presets on an empty line", empty.Lines[0].Style == Presets.All.Last().Name);
        }

        /// <summary>Presets the user made: the saved look must be the look the line has.</summary>
        static void OwnPresets(string dir)
        {
            Presets.FileName = Path.Combine(dir, "presets.json");
            File.Delete(Presets.FileName);
            Presets.ReadAgain();
            Check("no own presets at first", Presets.Mine.Count == 0 && Presets.FreeName() == "My look");
            Func<Preset, SubDoc> with = p =>
            {
                SubDoc d = SubDoc.CreateNew();
                d.Lines[0].Text = "Look at this subtitle in two rows";
                if (p != null) Presets.Apply(d, d.Lines, p);
                return d;
            };
            foreach (Preset p in Presets.All)
            {
                SubDoc a = with(p);
                SubLine l = a.Lines[0];
                Preset mine = Presets.FromLine(l, "Copy of " + p.Name);
                Presets.Add(mine);
                Presets.ReadAgain();
                Check(p.Name + ": saved and read again", Presets.Mine.Count == 1 && Presets.Mine[0].Name == "Copy of " + p.Name && Presets.Mine[0].Group == Presets.MyGroup && Presets.Mine[0].Effects == p.Effects, Presets.Mine[0].Effects);
                SubDoc b = with(Presets.Mine[0]);
                SubLine m = b.Lines[0];
                SubStyle x = l.StyleObject.Clone(), y = m.StyleObject;
                x.Name = y.Name;
                if (p.Blend == null) Check(p.Name + ": the copy is the same", m.Text == l.Text && x.ToAss() == y.ToAss() && x.Edge == y.Edge, m.Text + "\n   " + l.Text + "\n   " + x.ToAss() + "\n   " + y.ToAss());
                else
                {
                    x.Primary = y.Primary;
                    RichLine one = RichLine.Parse(l.Text, l.StyleObject, l.Duration), two = RichLine.Parse(m.Text, y, m.Duration);
                    List<Color> c1 = one.Runs.SelectMany(r => r.T.Select(c => r.Text ?? l.StyleObject.Primary)).ToList(), c2 = two.Runs.SelectMany(r => r.T.Select(c => r.Text ?? y.Primary)).ToList();
                    int off = c1.Zip(c2, (s, t) => Math.Max(Math.Abs(s.R - t.R), Math.Max(Math.Abs(s.G - t.G), Math.Abs(s.B - t.B)))).Max();
                    Check(p.Name + ": the copy has the same colors", x.ToAss() == y.ToAss() && c1.Count == c2.Count && off < 26, "off by " + off);
                    Check(p.Name + ": and the same effects", one.Karaoke == two.Karaoke && one.Shake == two.Shake && one.FadeIn == two.FadeIn && one.ShiftTo == two.ShiftTo && one.Chroma == two.Chroma && one.Unsung == two.Unsung);
                }
                Presets.Remove(Presets.Mine[0]);
            }

            // A look made by hand, on one word and on the whole line.
            SubDoc hand = SubDoc.CreateNew();
            SubStyle v = hand.Variant(hand.FindStyle("Yellow"), EdgeType.Hard | EdgeType.Glow, true);
            hand.Lines[0].Style = v.Name;
            RichLine h = RichLine.Parse("This is mine, {\\c&H00FF00&}really{\\c}", v, 3000);
            foreach (RunFmt r in h.Runs) { r.Font = "Comic Sans MS"; r.Size = 50; r.U = true; r.Edge = Color.FromRgb(9, 8, 200); r.Box = Color.FromArgb(120, 50, 60, 70); }
            h.Runs[0].Text = Color.FromArgb(200, 255, 230, 0);
            h.Shake = 7; h.FadeIn = 120; h.ShiftTo = Colors.Red;
            hand.Lines[0].Text = h.ToAss(v, 3000);
            Preset own = Presets.FromLine(hand.Lines[0], "  Mine, |the= {best}  ");
            Check("a name without special signs", own.Name == "Mine the best", own.Name);
            Presets.Add(own);
            SubDoc other = SubDoc.CreateNew();
            other.Lines[0].Text = "Another file";
            Presets.Apply(other, other.Lines, Presets.Mine[0]);
            SubStyle got = other.Lines[0].StyleObject;
            Check("everything of a look made by hand", got.Font == "Comic Sans MS" && Math.Abs(got.Size - 50) < 0.1 && got.Underline && got.Bold && got.HasBox && got.BoxColor == Color.FromArgb(120, 50, 60, 70) && got.Edge == (EdgeType.Hard | EdgeType.Glow) && got.EdgeColor == Color.FromRgb(9, 8, 200) && got.Primary == Color.FromArgb(200, 255, 230, 0), got.ToAss());
            Check("with its effects", other.Lines[0].Text == "{\\fad(120,0)\\ytshake(7)\\t(\\c&H0000FF&)}Another file", other.Lines[0].Text);
            Check("it converts for YouTube", Ours(other).Contains("Another file"));
            Check("and it is known as a preset", Presets.Of(got) != null && Presets.Of(got).Name == "Mine the best");
            Presets.Apply(other, other.Lines, Presets.All.First(p => p.Name == "Clean white"));
            Check("its effects come off again", !other.Lines[0].Text.Contains("shake") && !other.Lines[0].Text.Contains("\\t("), other.Lines[0].Text);

            // Saved again under the same name with another color: lines that have the old one stay as they are.
            Presets.Apply(other, other.Lines, own);
            other.Add(4000, 5000, "Default", "Second");
            own = Presets.FromLine(hand.Lines[0], "MINE THE BEST");
            own.Text = "#00FF00";
            Presets.Add(own);
            Check("one preset for each name", Presets.Mine.Count == 1 && Presets.Mine[0].Text == "#00FF00");
            own.Name = "Mine the best";
            Presets.Apply(other, new[] { other.Lines[1] }, own);
            Check("old lines keep the old look", Util.Solid(other.Lines[0].StyleObject.Primary) == Color.FromRgb(255, 230, 0) && Util.Solid(other.Lines[1].StyleObject.Primary) == Color.FromRgb(0, 255, 0) && other.Lines[1].Style == "Mine the best + 2" && Presets.Of(other.Lines[1].StyleObject) != null, other.Lines[1].Style);
            int count = other.Styles.Count;
            Presets.Apply(other, new[] { other.Lines[1] }, own);
            Check("and no style is made twice", other.Styles.Count == count);

            Check("names that are taken", Presets.Problem("fire") != null && Presets.Problem("Default") != null && Presets.Problem("Crew green") != null && Presets.Problem(" , ") != null && Presets.Problem("Mine the best") == null && Presets.Problem("\u00DE\u00F3r") == null);
            File.WriteAllText(Presets.FileName, "[{ this is broken");
            Presets.ReadAgain();
            Check("a damaged file is no problem, and is kept", Presets.Mine.Count == 0 && File.Exists(Presets.FileName + ".damaged"));
            File.Delete(Presets.FileName); File.Delete(Presets.FileName + ".damaged");
            Presets.ReadAgain();
        }

        static string Print(int seed) { byte[] b = new byte[256]; new Random(seed).NextBytes(b); return Convert.ToBase64String(b); }

        static void KnownVoices(string dir)
        {
            Voices.FileName = Path.Combine(dir, "voices.json");
            File.Delete(Voices.FileName);
            Voices.ReadAgain();
            Check("nobody is known at first", Voices.Count == 0 && !Voices.Knows("Blitz") && Voices.ForHelper().Count == 0);
            Voices.Learn("Blitz", Print(1), "one.mp4", 30);
            Voices.Learn("Moxxie", Print(2), "one.mp4", 20);
            Voices.Learn("blitz", Print(3), "two.mp4", 50);
            Voices.ReadAgain();
            Check("voices are remembered", Voices.Count == 2 && Voices.Knows("BLITZ") && Voices.VideosOf("Blitz") == 2 && Voices.VideosOf("Moxxie") == 1);
            Voices.Learn("Blitz", Print(4), "two.mp4", 60);
            Check("one video counts once", Voices.VideosOf("Blitz") == 2);
            Voices.Learn("Loona", Print(2), "one.mp4", 20);
            Check("a voice belongs to one person", !Voices.Knows("Moxxie") && Voices.Knows("Loona"));
            for (int i = 0; i < 12; i++) Voices.Learn("Stolas", Print(100 + i), "v" + i, 100 - i);
            Check("only the best ones are kept, and the newest", Voices.VideosOf("Stolas") == 8 && ((List<string>)Voices.ForHelper().Single(k => (string)k["name"] == "Stolas")["voices"]).Contains(Print(111)));
            Voices.Learn("Nobody", "not a voice", "x", 5);
            Voices.Learn(" ", Print(5), "x", 5);
            Voices.Forget("stolas");
            Check("bad ones are nothing, and people can be forgotten", Voices.Count == 2);
            File.WriteAllText(Voices.FileName, "{ broken");
            Voices.ReadAgain();
            Check("a damaged file is no problem", Voices.Count == 0);

            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Actor = "Blitz: the boss";
            d.People["Blitz: the boss"] = new HeardPerson { Voice = Print(7), Best = new List<long[]> { new long[] { 1200, 3400 }, new long[] { 9000, 12000 } } };
            d.People["Person 1"] = new HeardPerson { Voice = Print(8) };
            SubDoc u = SubDoc.ParseAss(d.ToAss());
            Check("the file knows the voices of its people", u.People.Count == 2 && u.People["blitz: The Boss"].Voice == Print(7) && u.People["Blitz: the boss"].Best[1][1] == 12000 && u.People["Person 1"].Best.Count == 0 && u.OtherSections.Count == 0 && u.ToAss() == SubDoc.ParseAss(u.ToAss()).ToAss(), u.People.Count + " " + u.OtherSections.Count);
            Check("YouTube never sees them", !Ours(u).Contains(Print(7)));
            Check("odd places are left out", HeardPerson.Parse(Print(9) + " 5-9 x-y 7").Best.Count == 1 && HeardPerson.Parse("abc") == null && HeardPerson.Parse(null) == null);
        }

        static void TracksAndTwoLanguages()
        {
            List<SoundTrack> all = SoundTracks.Parse(new[]
            {
                "  Stream #0:0: Video: h264 (High), yuv420p", "    Metadata:", "      title           : Not a sound",
                "  Stream #0:1(hin): Audio: eac3, 48000 Hz, 5.1(side), fltp, 640 kb/s (default)", "    Metadata:", "      title           : Hindi DDP",
                "  Stream #0:2[0x1101](ice): Audio: aac (LC), 48000 Hz, stereo, fltp", "  Stream #0:3: Audio: mp3, 44100 Hz, mono", "    Metadata:", "      title           : Comments of the director",
                "  Stream #0:4(eng): Subtitle: subrip", "      title           : English"
            });
            Check("the sounds of a video", all.Count == 3 && string.Join(" | ", all.Select(t => t.Label)) == "Hindi (5.1) | Icelandic (stereo) | Comments of the director (mono)" && all[0].IsDefault && !all[1].IsDefault && SoundTracks.Played(all) == 0, string.Join(" | ", all.Select(t => t.Label)));

            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Text = "Hall\u00F3 heimur"; d.Lines[0].Original = "Hello world";
            d.Add(3000, 5000, "Default", "{\\an8}Efst"); d.Lines[1].Original = "At the top";
            d.Add(5000, 7000, "Default", "Only one language");
            string one = Ours(d);
            Check("only the new language at first", one.Contains("heimur") && !one.Contains("Hello world"));
            d.Both = true;
            string both = Ours(d);
            Check("then both", both.Contains("Hello world") && both.Contains("heimur") && both.Contains("At the top") && !one.Contains("At the top"));
            SubDoc u = SubDoc.ParseAss(d.ToAss());
            Check("the choice is saved, and no line is added", u.Both && u.Lines.Count == 3 && u.Styles.Count == d.Styles.Count);
            Check("both in SRT too", u.ToSrt().Contains("Hello world\r\nHall\u00F3 heimur") && u.ToSrt().Contains("Only one language"), u.ToSrt());
            List<SubStyle> styles;
            string ass = u.ToConverterAss(u.Lines, out styles);
            Match bottom = Regex.Match(ass, @"\\an2\\pos\(([\d.]+),([\d.]+)\)\}Hello world"), top = Regex.Match(ass, @"\\an8\\pos\(([\d.]+),([\d.]+)\)\}At the top");
            Check("above at the bottom, below at the top", bottom.Success && top.Success && Util.ParseNum(bottom.Groups[2].Value, 0) > u.ResY * 0.8 && Util.ParseNum(bottom.Groups[2].Value, 0) < u.ResY * 0.93 && Util.ParseNum(top.Groups[2].Value, 0) < u.ResY * 0.2, ass.Substring(ass.IndexOf("Dialogue")));
            u.Both = false;
            Check("and off again", !u.ToAss().Contains("Both Languages") && !Ours(u).Contains("Hello world"));
        }

        static void TwoHearings()
        {
            Func<string, double, SpokenSegment> seg = (text, start) =>
            {
                SpokenSegment s = new SpokenSegment { Start = start, Text = text };
                string[] w = text.Split(' ');
                for (int i = 0; i < w.Length; i++) s.Words.Add(new SpokenWord { Text = w[i], Space = i < w.Length - 1, Start = start + i * 300, End = start + i * 300 + 250 });
                s.End = s.Words.Last().End;
                return s;
            };
            Func<List<SpokenSegment>, string> marks = l => string.Join(" ", l.SelectMany(s => s.Words).Where(w => w.Unsure).Select(w => w.Text));
            List<SpokenSegment> a = new List<SpokenSegment> { seg("First I looked for some boards.", 0), seg("My friend Moxxie asked me, why?", 3000), seg("\u266A La la \u266A", 6000) };
            SpeechJob.Compare(a, new List<SpokenSegment> { new SpokenSegment { Start = 0, End = 1800, Text = "first I looked for some birds" }, new SpokenSegment { Start = 3100, End = 5000, Text = "My friend, Moxie asked me why." }, seg("la la", 6100) }, new[] { "Moxxie" });
            Check("only what is different is marked", marks(a) == "boards.", marks(a));
            SpeechJob.Compare(a, new List<SpokenSegment> { seg("First I looked for some boards", 0), seg("My friend Moxie asked me why", 3000), seg("La la", 6000) });
            Check("the name only counts as the same when it is known", marks(a) == "Moxxie", marks(a));
            List<SpokenSegment> many = new List<SpokenSegment>(), none = new List<SpokenSegment> { seg("music", 0) };
            for (int i = 0; i < 10; i++) many.Add(seg("one two three four", i * 2000));
            SpeechJob.Compare(many, none);
            Check("a second hearing that went wrong says nothing", marks(many) == "", marks(many));
            // The whole team: two of three have to be against a word.
            Func<string, SpokenSegment> open = text => new SpokenSegment { Start = 100, End = 5000, Text = text };
            Func<List<SpokenSegment>, string> told = l => string.Join(" | ", l.SelectMany(s => s.Words).Where(w => w.Unsure).Select(w => w.Text + ": " + string.Join(", ", w.Choices.Select(c => (c.Text.Length == 0 ? "nothing" : c.Text) + " by " + string.Join("+", c.By)))));
            Func<string, string, string, string, string> team = (now, x, y, z) =>
            {
                List<SpokenSegment> l = new List<SpokenSegment> { seg(now, 0) };
                Team.Check(l, new[] { new { By = Team.SecondTry, T = x }, new { By = Team.Cpp, T = y }, new { By = Team.Large, T = z } }.Where(e => e.T != null).Select(e => new Opinion { By = e.By, Heard = new List<SpokenSegment> { open(e.T) } }).ToList());
                return told(l);
            };
            string of = team("Hold them in place with these flaps.", "Hold them in place with these flaps.", "Hold them in place with these clamps.", "Hold them in place with these clamps.");
            Check("two of three have another word", of == "flaps.: clamps by whisper.cpp+large-v3", of);
            of = team("Hold them in place with these flaps.", "Hold them in place with these flaps.", "Hold them in place with these flaps.", "Hold them in place with these clamps.");
            Check("one of three is not enough", of == "", of);
            of = team("Some woodwork behind the garage.", "Some wood work behind the garage.", "Some ones behind the garage.", "Some points behind the garage.");
            Check("all three have another one", of == "woodwork: ones by whisper.cpp, points by large-v3", of);
            of = team("I have 20 boats, okay?", "I have twenty boats, ok?", "I have twenty boats, OK?", "I have 20 boats okay");
            Check("numbers and okay are the same in both ways", of == "", of);
            of = team("we keep them here now", "We keep them here now.", "Heat them here now.", "We heat them here now.");
            Check("a capital from the start of a sentence stays away", of == "keep: heat by whisper.cpp+large-v3" || of.Contains("keep: heat by large-v3"), of);
            of = team("Go get the red boat now", "Go get the red boat now", "Go get the boat now", "Go get the boat now");
            Check("a word nobody else heard", of == "red: nothing by whisper.cpp+large-v3", of);
            of = team("Hold them in place with these flaps.", "Hold them in place with these clamps.", null, null);
            Check("the second try alone still counts", of == "flaps.: clamps by second try", of);
            of = team("Here it comes. The might of weapons is big", "Here it comes.", "Here it comes.", "Here it comes.");
            Check("a part that the others skipped is not wrong", of == "", of);
            of = team("Can you pick me up now please", "Can you pick me up now please", "Can you pick-me-up now please", "Can you pick-me-up now, please?");
            Check("pick-me-up is pick me up", of == "", of);
            // What uv says while it gets a new PC ready.
            NewPc.Follower f = new NewPc.Follower();
            bool news = f.Read("Downloading torch (230.1MiB)") && f.Read("Downloading scipy (35.0MiB)") && f.Read("Downloading cpython-3.12.16-windows-x86_64-none (download) (21.5MiB)") && !f.Read("Resolved 103 packages in 12ms");
            Check("the download is explained", news && f.Text.StartsWith("Getting torch, scipy and more, 0 of about 4") && f.Percent == 0, f.Text + " " + f.Percent);
            f.Read(" Downloaded torch"); double half = f.Percent;
            f.Read(" Downloaded scipy"); f.Read(" Downloaded cpython-3.12.16-windows-x86_64-none"); f.Read(" Downloaded something-small");
            Check("the bar goes forward", half > 35 && half < 60 && f.Percent > half && f.Percent <= 90 && f.Text == "Getting the last parts", half + " " + f.Percent + " " + f.Text);
            Check("and to the end", f.Read("Prepared 103 packages in 1m 02s") && f.Percent == 92 && !f.Read(""), f.Text);
            Check("problems in simple words", SpeechJob.Reason("error: Failed to fetch\n  Caused by: dns error: No such host is known. (os error 11001)").StartsWith("Check your internet") && SpeechJob.Reason("error: Hash mismatch for `torch==2.8.0`").Contains("damaged") && SpeechJob.Reason("There is not enough space on the disk. (os error 112)") == "The drive is full."
                && SpeechJob.Reason("failed to remove file: Access is denied. (os error 5)").Contains("virus") && SpeechJob.Reason("\nsomething else\n") == "something else" && SpeechJob.Reason("") == "");
            Check("only the own Python gets files", NewPc.IsOwn(Path.Combine(NewPc.Pythons, "cpython-3.12")) && !NewPc.IsOwn(@"C:\Program Files\Python312") && !NewPc.IsOwn(null) && NewPc.BringRuntime(null) == 0);
            // Words that are held.
            string[][] longer = { new[] { "No!", "Nooooo!" }, new[] { "please", "pleeeease" }, new[] { "wait", "waaaait" }, new[] { "you,", "youuuu," }, new[] { "somewhere", "somewheeeere" }, new[] { "Moxxie", "Moxxieeee" }, new[] { "GO", "GOOOO" }, new[] { "hey", "heyyyy" }, new[] { "60.", "60." }, new[] { "Shh", "Shh" }, new[] { "Nooo", "Nooo" }, new[] { "yes", "yeeees" }, new[] { "the", "theeee" } };
            foreach (string[] x in longer) { string made = LongWords.Make(x[0], 0.65, "en"); Check("held: " + x[0], made == x[1] || made == x[1].Replace("ooooo!", "oooo!"), made); }
            Check("longer and longer, but not forever", LongWords.Make("no", 1.0, "en").Length == 8 && LongWords.Make("no", 9, "en").Length == 10 && LongWords.Make("no", 0, "en") == "no");
            // The marks survive being saved, also with strange letters in them.
            SubDoc kept = SubDoc.CreateNew();
            kept.Lines[0].Unsure = WordMark.Write(new[] { new WordMark { Word = 3, Choices = new List<Choice> { new Choice { Text = "wood, work=50%: \u00FEa\u00F0+", By = new List<string> { Team.SecondTry, Team.Cpp } }, new Choice { Text = "", By = new List<string> { Team.Large } } } }, new WordMark { Word = 1 } });
            SubDoc back = SubDoc.ParseAss(kept.ToAss());
            List<WordMark> read = WordMark.Read(back.Lines[0].Unsure);
            Check("choices are saved", back.Lines[0].Unsure == kept.Lines[0].Unsure && back.Lines[0].UnsureWords.SequenceEqual(new[] { 1, 3 }) && read[1].Choices[0].Text == "wood, work=50%: \u00FEa\u00F0+" && read[1].Choices[0].By.SequenceEqual(new[] { "second try", "whisper.cpp" }) && read[1].Choices[1].Text == "", back.Lines[0].Unsure);
            Check("marks from older versions", string.Join(" ", WordMark.Read("0 3").Select(m => m.Word)) == "0 3" && WordMark.Write(new WordMark[0]) == null);
            for (int i = 0; i < 400; i++) { many.Add(seg("this is line number " + i + " of the video", 30000 + i * 3000)); none.Add(seg("this is line number " + (i % 50 == 7 ? 9999 : i) + " of the video", 30200 + i * 3000)); }
            for (int i = 0; i < 10; i++) none.Insert(1 + i, seg("one two three four", i * 2000 + 100));
            System.Diagnostics.Stopwatch t = System.Diagnostics.Stopwatch.StartNew();
            SpeechJob.Compare(many, none);
            Check("a long video, one word at a time", marks(many) == "7 57 107 157 207 257 307 357" && t.ElapsedMilliseconds < 3000, marks(many) + " " + t.ElapsedMilliseconds + " ms");

            List<SpokenSegment> cut = SpeechJob.JoinHyphens(new List<SpokenSegment> { new SpokenSegment { Start = 0, End = 1000, Text = "It was worn" }, new SpokenSegment { Start = 1100, End = 2000, Text = "-out again" }, new SpokenSegment { Start = 2100, End = 3000, Text = "- Hello" }, new SpokenSegment { Start = 3100, End = 4000, Text = "-Hi there" }, new SpokenSegment { Start = 4100, End = 5000, Text = "-you know" }, new SpokenSegment { Start = 9000, End = 9900, Text = "He was worn -out - Really" }, new SpokenSegment { Start = 12000, End = 13000, Text = "--and how odd--" } });
            Check("a word in two halves is one word", string.Join("|", cut.Select(s => s.Text)) == "It was worn-out|again|- Hello|-Hi there-you|know|He was worn out - Really|and how odd--", string.Join("|", cut.Select(s => s.Text)));
            a[0].Words[5].Unsure = true;
            a[2].Words[1].Unsure = true;
            foreach (SpokenWord w in a[1].Words) w.Unsure = false;
            foreach (SpokenWord w in a[0].Words.Take(5)) w.Unsure = false;
            List<SpokenLine> lines = SpeechJob.MakeLines(a, 42);
            Check("the marks go into the lines", string.Join("|", lines.Select(l => string.Join(" ", l.Unsure))) == "5||0" || string.Join("|", lines.Select(l => string.Join(" ", l.Unsure))) == "5||0 1", string.Join("|", lines.Select(l => string.Join(" ", l.Unsure))));
            List<SpokenLine> two = new List<SpokenLine> { new SpokenLine { Start = 0, End = 200, Text = "\u266A Oh", Unsure = new List<int> { 0 } }, new SpokenLine { Start = 200, End = 2000, Text = "I will run", Unsure = new List<int> { 1 } } };
            Check("also when lines are joined", string.Join(" ", SpeechJob.JoinShort(two, 40)[0].Unsure) == "0 2");
            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Unsure = "0 3";
            d.Add(3000, 4000, "Default", "x");
            SubDoc u = SubDoc.ParseAss(d.ToAss());
            Check("and are saved with the file", u.Lines[0].Unsure == "0 3" && u.Lines[1].Unsure == null && u.OtherSections.Count == 0 && string.Join(",", u.Lines[0].UnsureWords) == "0,3");
            SpeechOptions o = new SpeechOptions { Hints = new List<string> { "Blitz", "blitz", " ", "Mo\"xxie", null, "Loona" } };
            Check("names for the hint", o.Hint == "Names: Blitz, Mo xxie, Loona." && new SpeechOptions().Hint == "", o.Hint);
            o.Hints = Enumerable.Range(0, 200).Select(i => "Name" + i).ToList();
            Check("not too many", o.Hint.Length < 280);
        }

        /// <summary>Follows a spot through made-up pictures, where everybody knows the right answer.</summary>
        static void Following()
        {
            Random rnd = new Random(7);
            Func<int, int, double[,]> pattern = (n, blur) =>
            {
                double[,] a = new double[n, n];
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) a[y, x] = rnd.NextDouble() * 255;
                for (int k = 0; k < blur; k++)
                {
                    double[,] b = new double[n, n];
                    for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++) b[y, x] += a[(y + j + n) % n, (x + i + n) % n] / 9;
                    a = b;
                }
                double lo = a.Cast<double>().Min(), hi = a.Cast<double>().Max();
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) a[y, x] = (a[y, x] - lo) / (hi - lo) * 255;
                return a;
            };
            Func<double[,], double, double, double> look = (map, x, y) => { int n = map.GetLength(0), a = (int)Math.Floor(x), b = (int)Math.Floor(y); double u = x - a, v = y - b; Func<int, int> m = q => (q % n + n) % n; return (map[m(b), m(a)] * (1 - u) + map[m(b), m(a + 1)] * u) * (1 - v) + (map[m(b + 1), m(a)] * (1 - u) + map[m(b + 1), m(a + 1)] * u) * v; };
            const int W = 384, H = 216;
            double[,] back = pattern(256, 3), thing = pattern(64, 2);
            Func<Func<int, double[]>, int, Func<int, bool>, double, TrackJob> run = (at, n, hidden, camera) =>
            {
                List<SpotFinder.Gray> all = new List<SpotFinder.Gray>();
                for (int i = 0; i < n; i++)
                {
                    double[] p = at(i);
                    byte[] b = new byte[W * H];
                    for (int y = 0; y < H; y++)
                        for (int x = 0; x < W; x++)
                        {
                            double v = look(back, x * 0.5 + i * camera, y * 0.5) * 0.8 + 20, dx = (x - p[0]) / p[2], dy = (y - p[1]) / p[2];
                            if (dx * dx + dy * dy < 24 * 24 && !hidden(i)) v = look(thing, dx + 32, dy + 32);
                            b[y * W + x] = (byte)Math.Max(0, Math.Min(255, v + (rnd.NextDouble() - 0.5) * 14));
                        }
                    all.Add(new SpotFinder.Gray { W = W, H = H, P = b });
                }
                int c = n / 3;
                TrackJob j = new TrackJob { Width = 1920, Height = 1080, From = 5000, To = 5000 + n * 1000.0 / 30, At = 5000 + c * 1000.0 / 30, X = at(c)[0] / W * 100, Y = at(c)[1] / H * 100 };
                j.Find(all, W, H);
                return j;
            };
            Func<TrackJob, Func<int, double[]>, int, int, double> off = (j, at, a, b) => j.Result == null ? 999 : Enumerable.Range(a, b - a).Max(i => { Track.Spot q = j.Result.At(5000 + i * 1000.0 / 30); double[] p = at(i); return Math.Sqrt(Math.Pow(q.X / 100 * W - p[0], 2) + Math.Pow(q.Y / 100 * H - p[1], 2)); });
            Func<int, bool> no = i => false;
            Func<int, double[]> way = i => new[] { 190 + 80 * Math.Cos(i / 20.0), 108 + 50 * Math.Sin(i / 20.0), 1.0 };
            TrackJob t = run(way, 100, no, 0.35);
            Check("it follows a circle while the camera moves", off(t, way, 0, 100) < 1.5 && t.LostAt == null, off(t, way, 0, 100).ToString());
            Check("and remembers only what it needs", t.Result.Spots.Count < 50, t.Result.Spots.Count.ToString());
            way = i => new[] { 60 + i * 2.6, 150 - 70 * Math.Abs(Math.Sin(i / 9.0)), 1.0 };
            Check("it follows something that jumps", off(run(way, 80, no, 0), way, 0, 80) < 2);
            way = i => new[] { 150 + i * 0.6, 110 + i * 0.1, 0.8 + i * 0.008 };
            Check("it follows somebody who comes closer", off(run(way, 90, no, 0), way, 0, 90) < 1);
            way = i => new[] { 200.0, 110, 1.0 };
            Check("the camera moves along with somebody, and the subtitle stands still", off(run(way, 80, no, 0.35), way, 0, 80) < 0.5);
            way = i => new[] { 90 + i * 1.2, 110, 1.0 };
            t = run(way, 90, i => i > 50 && i < 65, 0.35);
            Check("hidden for half a second is no problem", off(t, way, 0, 90) < 2 && t.LostAt == null, off(t, way, 0, 90).ToString());
            t = run(way, 100, i => i > 50, 0.35);
            Check("it knows when something is gone", t.LostAt != null && Math.Abs(t.LostAt.Value - (5000 + 50 * 1000.0 / 30)) < 100 && off(t, way, 0, 50) < 1, t.LostAt.ToString());
            Check("a plain wall is no use", new Func<string>(() => { TrackJob j = new TrackJob { Width = 16, Height = 9, From = 0, To = 1000, At = 500, X = 50, Y = 50 }; j.Find(Enumerable.Range(0, 30).Select(i => new SpotFinder.Gray { W = W, H = H, P = new byte[W * H] }).ToList(), W, H); return j.Problem; })() != null);

            // What the subtitle remembers, and what YouTube gets.
            Track track = new Track(1000, new[] { new Track.Spot { At = 0, X = 20, Y = 30 }, new Track.Spot { At = 1000, X = 30, Y = 30 }, new Track.Spot { At = 4000, X = 36, Y = 45 } });
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            SubLine l = d.Add(1000, 3000, "Default", @"{\an5\pos(640,360)}Hello"), other = d.Add(1000, 3000, "Default", "I stand still");
            l.Effect = track.For(l.Start, l.End);
            Track again = Track.Of(SubDoc.ParseAss(d.ToAss()).Lines[0]);
            Check("the file remembers the way", again != null && again.Home == 1000 && Math.Abs(again.Away(2500)[0] - 3) < 0.02 && Math.Abs(again.Away(2500)[1] - 7.5) < 0.02 && Track.Of(other) == null, l.Effect);
            string file = Path.Combine(Path.GetTempPath(), "follow-" + Guid.NewGuid().ToString("N") + ".ytt");
            YouTubeConverter.Export(YouTubeConverter.Prepare(d, d.Lines), file);
            System.Xml.XmlDocument y2 = new System.Xml.XmlDocument { PreserveWhitespace = true };
            y2.Load(file);
            File.Delete(file);
            Func<System.Xml.XmlNode, string, double> num = (n, a) => Util.ParseNum(((System.Xml.XmlElement)n).GetAttribute(a), 0);
            Dictionary<string, System.Xml.XmlNode> places = y2.SelectNodes("//wp").Cast<System.Xml.XmlNode>().ToDictionary(n => ((System.Xml.XmlElement)n).GetAttribute("id")), pens = y2.SelectNodes("//pen").Cast<System.Xml.XmlNode>().ToDictionary(n => ((System.Xml.XmlElement)n).GetAttribute("id"));
            List<System.Xml.XmlElement> steps = y2.SelectNodes("//p").Cast<System.Xml.XmlElement>().Where(p => p.InnerText.Contains("Hello")).ToList();
            double worstX = 0, worstY = 0;
            foreach (System.Xml.XmlElement p in steps)
            {
                double[] a = again.Away(num(p, "t") + num(p, "d") / 2);
                string text = p.InnerText;
                int hairs = text.TakeWhile(c => c != 'H').Count(c => c == (char)0x200A) - text.SkipWhile(c => c != 'H').Count(c => c == (char)0x200A);
                System.Xml.XmlElement first = p.FirstChild as System.Xml.XmlElement;
                double size = first == null || first.InnerText != ((char)0x200B).ToString() ? 100 : num(pens[first.GetAttribute("p")], "sz");
                // Measured on YouTube: one thin space moves the words by 0.078%, and a bigger letter that nobody sees by 0.385% for every 100.
                worstX = Math.Max(worstX, Math.Abs(2 + 0.96 * num(places[p.GetAttribute("wp")], "ah") + hairs * 0.078 - (50 + a[0])));
                worstY = Math.Max(worstY, Math.Abs(2 + 0.96 * num(places[p.GetAttribute("wp")], "av") + Math.Max(0, size - 100) * 0.00385 - (50 + a[1])));
            }
            Check("on YouTube it is never far from where it should be", steps.Count > 40 && worstX < 0.12 && worstY < 0.2, steps.Count + " " + worstX + " " + worstY);
            Check("every step has its own look, and the look exists", y2.SelectNodes("//s[@p]").Cast<System.Xml.XmlElement>().All(s => pens.ContainsKey(s.GetAttribute("p"))) && y2.SelectNodes("//p").Cast<System.Xml.XmlElement>().All(p => places.ContainsKey(p.GetAttribute("wp"))));
            Check("a subtitle without a way stays one piece", y2.SelectNodes("//p").Cast<System.Xml.XmlElement>().Count(p => p.InnerText.Contains("still")) == 1);
            YouTubeConverter.Result shown = YouTubeConverter.Preview(YouTubeConverter.Prepare(d, d.Lines));
            Check("the preview moves it too", shown.Free.Count > 40 && shown.Lines.Count(q => !shown.Free.Contains(q)) == 1);
        }

        /// <summary>The title and the description of a video in other languages.</summary>
        static void AroundTheVideo()
        {
            VideoPage p = new VideoPage { Title = "He Said MALK | ColorSubs Trailer \U0001F602", About = "Hello! This is my video. It has colors.\n\n\u2022 Writes your subtitles for you\n0:00 The start\nhttps://example.com/a\n#malk #colors\nMALK\n\U0001F534 MALK\nVideo: \"MALK!\" by \u300CAStickyNote\u300D. Credits to Alan Becker\nMusic: 'Vanguard' by Scott Buckley - released under CC-BY 4.0. www.scottbuckley.com.au\n\U0001F3A8 Turn on subtitles to see the colors!" };
            SubDoc d = SubDoc.CreateNew();
            Check("a new file has no title yet", VideoPage.Of(d).IsEmpty && p.KeepIn(d) && !p.KeepIn(d));
            VideoPage again = VideoPage.Of(SubDoc.ParseAss(d.ToAss()));
            Check("the file remembers title and description", again.Title == p.Title && again.About == p.About, again.About);
            PageTranslation t = new PageTranslation(p, new[] { "malk", null });
            Check("only real sentences are translated", string.Join("|", t.Requests) == "He Said MALK|ColorSubs Trailer|Hello!|This is my video.|It has colors.|Writes your subtitles for you|The start|Turn on subtitles to see the colors!", string.Join("|", t.Requests));
            VideoPage x = t.Apply(t.Requests.Select(r => "x" + r.ToLower()).ToList(), "fr");
            Check("the title keeps its line and its emoji", x.Title == "xhe said malk | xcolorsubs trailer \U0001F602", x.Title);
            Check("links, hashtags, names, credits, bullets and times stay", x.About == "xhello! xthis is my video. xit has colors.\n\n\u2022 xwrites your subtitles for you\n0:00 xthe start\nhttps://example.com/a\n#malk #colors\nMALK\n\U0001F534 MALK\nVideo: \"MALK!\" by \u300CAStickyNote\u300D. Credits to Alan Becker\nMusic: 'Vanguard' by Scott Buckley - released under CC-BY 4.0. www.scottbuckley.com.au\n\U0001F3A8 xturn on subtitles to see the colors!", x.About);
            Check("the ready sentence was written by hand in German", t.Apply(t.Requests, "de").About.EndsWith("Schalte die Untertitel ein, um die Farben zu sehen!"));
            VideoPage big = new VideoPage { Title = string.Join(" ", Enumerable.Repeat("w\u00F6rter", 30)) + " <b>", About = string.Join("\n", Enumerable.Repeat("a line with <words>", 400)) }.Fitting();
            Check("it fits on YouTube, and no word is cut", big.Title.Length <= 100 && big.Title.EndsWith("w\u00F6rter\u2026") && big.About.Length <= 5000 && big.About.EndsWith("a line with \u2039words\u203A"), big.Title + " " + big.About.Length);
            VideoPage one = new VideoPage { Title = string.Concat(Enumerable.Repeat("\U0001F602", 80)) }.Fitting();
            Check("an emoji is never cut in half", one.Title.Length <= 100 && !char.IsHighSurrogate(one.Title[one.Title.Length - 2]), one.Title.Length.ToString());

            List<Speaker> who = new List<Speaker> { new Speaker { Name = "MALK", Color = Color.FromRgb(255, 59, 59) }, new Speaker { Name = "Person 2", Color = Colors.White }, new Speaker { Name = "Bob", Color = Color.FromRgb(51, 181, 255) }, new Speaker { Color = Colors.White } };
            VideoPage y = new VideoPage { Title = "T", About = "My text" };
            Check("who has which color, only people with a name", y.AddWho("en", who) && y.About == "My text\n\nWho has which color:\n\U0001F534 MALK\n\U0001F535 Bob", y.About);
            who[2].Color = Color.FromRgb(0, 200, 83);
            Check("a second click makes a new list out of the old one", y.AddWho("de", who) && y.About == "My text\n\nWer hat welche Farbe:\n\U0001F534 MALK\n\U0001F7E2 Bob", y.About);
            y.AddTurnOn("en"); y.AddTurnOn("is");
            Check("turn on the subtitles is at the top, and only once", y.About.StartsWith("\U0001F3A8 Kveiktu \u00E1 textanum") && y.About.Contains("\n\nMy text") && !y.About.Contains("Turn on"), y.About);
            Check("without names there is no list", !new VideoPage().AddWho("en", who.Where(s => s.Name == null || s.Name == "Person 2").ToList()));
            string json = VideoPage.ForBrowser(new Dictionary<string, VideoPage> { { "de", x } });
            Check("the browser gets all of it", json.StartsWith("{\"titles\":[{\"language\":\"de\",\"title\":\"xhe said malk"), json);
        }

        /// <summary>Colors that colorblind people mix up.</summary>
        static void Sight()
        {
            // Pairs from Sharma, Wu and Dalal, "The CIEDE2000 Color-Difference Formula" (2005). They are there to find mistakes in the formula.
            foreach (double[] t in new[] { new[] { 50, 2.6772, -79.7751, 50, 0, -82.7485, 2.0425 }, new[] { 50, -1.3802, -84.2814, 50, 0, -82.7485, 1.0 }, new[] { 50, 2.49, -0.001, 50, -2.49, 0.0011, 7.2195 }, new[] { 50, 2.5, 0, 73, 25, -18, 27.1492 }, new[] { 50, 2.5, 0, 58, 24, 15, 19.4535 }, new[] { 60.2574, -34.0099, 36.2677, 60.4626, -34.1751, 39.4387, 1.2644 }, new[] { 22.7233, 20.0904, -46.694, 23.0331, 14.973, -42.5619, 2.0373 }, new[] { 2.0776, 0.0795, -1.135, 0.9033, -0.0636, -0.5514, 0.9082 } })
                Check("color difference " + t[6], Math.Abs(ColorSight.Apart(new[] { t[0], t[1], t[2] }, new[] { t[3], t[4], t[5] }) - t[6]) < 0.0001, ColorSight.Apart(new[] { t[0], t[1], t[2] }, new[] { t[3], t[4], t[5] }).ToString());
            Color red = Color.FromRgb(255, 59, 59), green = Color.FromRgb(0, 200, 83), blue = Color.FromRgb(51, 181, 255);
            Check("red and green get mixed up, red and blue don't", ColorSight.MixedUp(red, green) && !ColorSight.MixedUp(red, blue) && !ColorSight.MixedUp(red, red));
            Check("gray looks the same to everybody", new[] { ColorSight.Kind.NoGreen, ColorSight.Kind.NoRed }.All(k => { Color g = ColorSight.See(Color.FromRgb(128, 128, 128), k); return Math.Abs(g.R - 128) < 3 && Math.Abs(g.G - 128) < 3 && Math.Abs(g.B - 128) < 3; }));
            Check("the first five crew colors are fine for everybody", Enumerable.Range(0, 5).All(a => Enumerable.Range(0, a).All(b => !ColorSight.MixedUp(CrewPreset.Auto(a).Color, CrewPreset.Auto(b).Color))));

            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            for (int i = 0; i < 6; i++) d.Add(i * 2000, i * 2000 + 1500, "Default", (i % 3 == 2 ? @"{\c&H53C800&}" : @"{\c&H3B3BFF&}") + "Hello there").Actor = i % 3 == 2 ? "Bob" : "MALK";
            d.Add(20000, 21000, "Default", "nobody says this");
            List<Speaker> all = ColorSight.Check(d);
            Check("it finds the two, the one who talks more first", all.Count == 2 && all[0].Name == "MALK" && all[0].Lines.Count == 4 && all[1].Name == "Bob" && all.All(p => p.SameAs.Count == 1), string.Join(" ", all.Select(p => p.Title + p.Lines.Count)));
            Check("only the other one gets a new color, and a good one", all[0].Better == null && all[1].Better != null && ColorSight.ApartForAll(all[1].Better.Color, red) >= ColorSight.Enough);
            FixPlan plan = new FixPlan(d, null, 0, null);
            Check("Fix counts them", plan.SightFound == 2 && plan.Shows && !plan.AllGood);
            d.Lines[2].Text = d.Lines[5].Text = @"{\c&HFFB533&}Hello there";
            Check("and is happy with red and blue", new FixPlan(d, null, 0, null).SightFound == 0);
            // Every crew color at once: nobody may end up closer to somebody than before.
            SubDoc big = SubDoc.CreateNew();
            big.Lines.Clear();
            foreach (CrewPerson c in CrewPreset.People.Take(8)) for (int i = 0; i < 2; i++) { SubLine l = big.Add(i * 1000, i * 1000 + 900, "Default", "Hi " + c.Name); l.Actor = c.Name; CrewPreset.Apply(big, new[] { l }, c, KaraokeMode.None); }
            all = ColorSight.Check(big);
            Func<List<Color>, double> least = cs => cs.SelectMany((a, i) => cs.Take(i).Select(b => ColorSight.ApartForAll(a, b))).Min();
            Check("many people: it gets better, never worse", all.Count == 8 && least(all.Select(p => p.Better != null ? p.Better.Color : p.Color).ToList()) > least(all.Select(p => p.Color).ToList()), least(all.Select(p => p.Color).ToList()) + " to " + least(all.Select(p => p.Better != null ? p.Better.Color : p.Color).ToList()));
            List<string> dots = ColorSight.Dots(new[] { red, blue, Color.FromRgb(76, 125, 255), Color.FromRgb(220, 40, 40), Colors.White });
            Check("a picture for every color, and none twice", dots.Count == 5 && dots.Distinct().Count() == 5 && dots[0] == "\U0001F534" && dots[1] == "\U0001F535" && dots[4] == "\u26AA", string.Join(" ", dots));
        }

        static void FixingText()
        {
            Func<string, bool, bool, string> tidy = (s, english, marks) =>
            {
                RichLine x = new RichLine();
                x.Runs.Add(new RunFmt { T = s });
                TextFix.Tidy(x, english, marks, 2000);
                return x.Plain;
            };
            Action<string, string> becomes = (a, b) => { string r = tidy(a, true, true); Check("tidy: " + a.Replace("\n", "/"), r == b && TextFix.IsUntidy(a, true, true) == (a != b), r); };
            becomes("  Hello   there ", "Hello there");
            becomes("Hello ,fishes !", "Hello, fishes!");
            becomes("one \n  two", "one\ntwo");
            becomes("Hello,fishes", "Hello, fishes");
            becomes("i think i'm right, i", "I think I'm right, I");
            becomes("i-i don\u2019t know if i\u2019ll go", "I-I don\u2019t know if I\u2019ll go");
            becomes("- i, robot. i.", "- I, robot. I.");
            foreach (string fine in new[] { "Hello, fishes!", "It costs 1,000 dollars at 12:30", "Wait... what?!", "Well ... okay", "i.e. this one", "www.i.com :)", "Hi in it Wi-Fi", "\u266A La la la \u266A", "", "   " }) becomes(fine, fine);
            Check("French keeps its spaces", tidy("Bonjour !  \u00C7a va ?", false, false) == "Bonjour ! \u00C7a va ?", tidy("Bonjour !  \u00C7a va ?", false, false));
            Check("an i of another language stays", tidy("Jeg bor i  Norge", false, true) == "Jeg bor i Norge");
            Check("knows English", TextFix.LooksEnglish(new[] { "i think you are right", "What is this?" }) && TextFix.LooksEnglish(new[] { "Blitz, where are you?" }));
            Check("and what is not", !TextFix.LooksEnglish(new[] { "Jeg bor i Norge og liker fisk", "Hvor er du?" }) && !TextFix.LooksEnglish(new[] { "\u00DE\u00FA ert h\u00E9r \u00ED dag" }) && !TextFix.LooksEnglish(new string[0]));

            // Colors and word times.
            SubStyle st = SubDoc.CreateNew().BaseStyle;
            RichLine r1 = new RichLine { Karaoke = KaraokeMode.CurrentWord, Words = new List<WordTime> { new WordTime(10, 20), new WordTime(50, 60), new WordTime(100, 120), new WordTime(150, 160) } };
            r1.Runs.Add(new RunFmt { T = "  i  see " }); r1.Runs.Add(new RunFmt { T = "red  fish ", Text = Colors.Red });
            TextFix.Tidy(r1, true, true, 2000);
            Check("colors and times stay", r1.Plain == "I see red fish" && r1.Runs.Count == 2 && r1.Runs[1].T.Trim() == "red fish" && string.Join(" ", r1.Words.Select(w => w.Start)) == "10 50 100 150", string.Join("|", r1.Runs.Select(x => x.T)) + " " + string.Join(" ", r1.Words.Select(w => w.Start)));

            // Long rows.
            string longer = "This is a really long subtitle that nobody reads, because it goes on and on", two = TextFix.Wrap(longer);
            Check("a long row becomes two", two.Split('\n').Length == 2 && two.Replace('\n', ' ') == longer && two.Split('\n').All(x => x.Length <= 55) && two.Contains("reads,\n"), two);
            Check("and stays like that", TextFix.Wrap(two) == two);
            string three = TextFix.Wrap(longer + " and on until the whole video is over");
            Check("a very long one three", three.Split('\n').Length == 3 && TextFix.Wrap(three) == three, three);
            Check("a normal one stays", TextFix.Wrap("Just a normal subtitle\nin two rows") == "Just a normal subtitle\nin two rows" && TextFix.Wrap(new string('a', 80)) == new string('a', 80));
            string talk = TextFix.Wrap("- Hi!\n- " + longer);
            Check("people keep their own rows", talk.StartsWith("- Hi!\n- This") && talk.Split('\n').Length == 3, talk);

            // The whole file.
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            d.Add(0, 2000, "Default", "i am  here");
            d.Add(0, 2000, "Default", "i am  here");
            d.Add(2500, 4000, "Default", " \\N ");
            d.Add(4500, 6500, "Default", longer);
            d.Add(7000, 7300, "Default", "Quick");
            d.Add(9000, 10000, "Default", "So many words that nobody can read it");
            d.Add(11000, 13000, "Default", "la la la");
            d.Add(13000, 15000, "Default", "la la la");
            d.Add(16000, 18000, "Default", "{\\t(0,500,\\fs60)}custom  codes stay");
            FixPlan p = new FixPlan(d, null, 0, null);
            Check("finds everything", p.IsEnglish && p.ExtraLines.Count == 2 && p.UntidyLines.Count == 1 && p.LongLines.Count == 1 && p.Timing.ShortFound == 1 && p.FastLines.Count == 2 && p.WordsFound == -1 && p.Changes == 5,
                p.IsEnglish + " extra " + p.ExtraLines.Count + " untidy " + p.UntidyLines.Count + " long " + p.LongLines.Count + " short " + p.Timing.ShortFound + " fast " + p.FastLines.Count + " changes " + p.Changes);
            p.Extra = p.Short = p.Spaces = false; p.PlanTimes();
            Check("only what is ticked", p.Changes == 1);
            p = new FixPlan(d, new[] { d.Lines[4], d.Lines[6] }, 0, null);
            Check("only the selected ones", p.Changes == 1 && p.ExtraLines.Count == 0 && p.LongLines.Count == 0 && p.Timing.ShortFound == 1);
            CrewPreset.Apply(d, new[] { d.Lines[3] }, CrewPreset.People[0], KaraokeMode.None);
            Check("no second row for people in rows", new FixPlan(d, null, 0, null).LongLines.Count == 0);
            Speller en = Speller.For(Speller.Best("en"));
            d.Lines[6].Text = "my frend and my frend"; d.Lines[7].Text = "helo";
            Check("counts wrong words", new FixPlan(d, null, 0, en).WordsFound == 2);
        }

        static void ShortSongLines()
        {
            long ms;
            Check("odd times are no times", !Util.TryTime("99999999999999999999", out ms) && !Util.TryTime("\u221E", out ms) && !Util.TryTime("99:99:99.99", out ms) == false == false && !Util.TryTime("100:00:00", out ms) && Util.TryTime("99:59:59.99", out ms) && !Util.TryTime("1:2:3:4", out ms) && !Util.TryTime("-3", out ms));
            Func<long, long, string, SpokenLine> line = (a, b, text) => new SpokenLine { Start = a, End = b, Text = text, Words = text.Split(' ').Select((w, i) => new WordTime(i * 10, i * 10 + 8)).ToList() };
            Func<List<SpokenLine>, string> show = x => string.Join(" / ", x.Select(l => l.Start + "-" + l.End + " " + l.Text + " " + string.Join(",", l.Words.Select(w => w.Start))));
            string r = show(SpeechJob.JoinShort(new List<SpokenLine> { line(1000, 1200, "Oh"), line(1200, 3000, "I will run"), line(5000, 7000, "away tonight") }, 40));
            Check("a word that blinks joins the next line", r == "1000-3000 Oh I will run 0,20,30,40 / 5000-7000 away tonight 0,10", r);
            r = show(SpeechJob.JoinShort(new List<SpokenLine> { line(1000, 3000, "I will run"), line(3000, 3300, "yeah"), line(5000, 7000, "away tonight") }, 40));
            Check("or the one before, when the next one is later", r == "1000-3300 I will run yeah 0,10,20,200 / 5000-7000 away tonight 0,10", r);
            r = show(SpeechJob.JoinShort(new List<SpokenLine> { line(1000, 1200, "a"), line(1200, 1400, "b"), line(1400, 1600, "c") }, 40));
            Check("several short ones", r == "1000-1600 a b c 0,20,40", r);
            r = show(SpeechJob.JoinShort(new List<SpokenLine> { line(1000, 1200, "Alone"), line(3000, 5000, "far away") }, 40));
            Check("a lonely one stays", r == "1000-1200 Alone 0 / 3000-5000 far away 0,10", r);
            r = show(SpeechJob.JoinShort(new List<SpokenLine> { line(1000, 1200, "Oh"), line(1200, 3000, "this one is long") }, 12));
            Check("and so does one that would not fit", r.StartsWith("1000-1200 Oh 0 / "), r);
        }

        static void WhoIsWho(string dir)
        {
            Names.FileName = Path.Combine(dir, "names.json");
            File.Delete(Names.FileName);
            Names.ReadAgain();
            Presets.FileName = Path.Combine(dir, "presets.json");
            Presets.ReadAgain();
            int at, length;
            Func<string, string> name = t => Names.InFront(t, out at, out length);
            Check("names in front", name("Blitz: Hello") == "Blitz" && name("- Moxxie : hi") == "Moxxie" && name("Mr. Smith 2: yes") == "Mr. Smith 2" && name("\u00DE\u00F3r: h\u00E6") == "\u00DE\u00F3r");
            Check("no names", name("12:30 is the time") == null && name("https://x.com") == null && name("Hello there") == null && name("Blitz:") == null && name("This is a very long sentence before it: yes") == null);
            Names.Set("Blitz", "Crew red");
            Names.Set("Moxxie", "Neon pink");
            Names.ReadAgain();
            Check("they are remembered", Names.All.Count == 2 && Names.Find("BLITZ ").Look == "Crew red" && Names.Find("Loona") == null);
            Names.Set("blitz", "Crew green");
            Check("one look for each", Names.All.Count == 2 && Names.Find("Blitz").Look == "Crew green");

            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Text = "Blitz: {\\i1}Hello{\\i0} there";
            d.Add(3000, 4000, "Default", "and more");
            d.Add(4000, 5000, "Default", "- moxxie: Hi sir");
            d.Add(5000, 6000, "Default", "Loona: whatever");
            d.Add(6000, 7000, "Default", "{\\t(0,500,\\fs60)}Blitz: codes");
            Check("all names in a file", string.Join(" ", Names.In(d.Lines).Select(n => n.Key + n.Value)) == "Blitz2 moxxie1 Loona1", string.Join(" ", Names.In(d.Lines).Select(n => n.Key + n.Value)));
            Check("known people get their look", Names.GiveAll(d, d.Lines, true, false) == 2 && d.Lines[0].Style == "Crew green" && d.Lines[2].Style == "Neon pink" && d.Lines[1].Style == "Default" && d.Lines[3].Style == "Default" && d.Lines[4].Style == "Default");
            Check("the name is out, the dash and the rest stay", Util.StripTags(d.Lines[0].Text) == "Hello there" && d.Lines[0].Text.Contains("\\i1") && Util.StripTags(d.Lines[2].Text) == "- Hi sir", d.Lines[0].Text + " | " + d.Lines[2].Text);
            SubDoc back = SubDoc.ParseAss(d.ToAss());
            Check("the file still knows who it was", back.Lines[0].Actor == "Blitz" && Names.Of(back.Lines[2]) == "moxxie");
            Names.Set("Blitz", "Fire");
            Check("so a new look can be given later", Names.GiveAll(back, back.Lines, true, true) == 3 && back.Lines[0].Style == "Fire" && back.Lines[1].Style == "Fire" && back.Lines[2].Style == "Neon pink", string.Join(" ", back.Lines.Select(l => l.Style)));
            SubDoc keep = SubDoc.CreateNew();
            keep.Lines[0].Text = "Blitz: Hello";
            Names.GiveAll(keep, keep.Lines, false, false);
            Check("or the name stays in the text", Util.StripTags(keep.Lines[0].Text) == "Blitz: Hello" && keep.Lines[0].Style == "Fire");
            Names.Set("Moxxie", "a look that is gone");
            Check("a look that is gone does nothing", Names.GiveAll(back, new[] { back.Lines[2] }, true, false) == 0 && back.Lines[2].Style == "Neon pink");
            Names.Set("Moxxie", null); Names.Set("Blitz", null);
            Check("people can be forgotten", Names.All.Count == 0);

            // The text from before a translation.
            SubDoc tr = SubDoc.CreateNew();
            tr.Lines[0].Text = "Hello\\Nyou";
            tr.Add(3000, 4000, "Default", "Second");
            tr.Add(4000, 5000, "Default", "Third");
            Check("no original text at first", !tr.HasOriginals && !tr.ToAss().Contains("[Original Text]"));
            tr.Lines[0].Original = "Hall\u00F3\n\u00FE\u00FA"; tr.Lines[2].Original = "\u00DEri\u00F0ji: 3";
            tr.Language = "is";
            SubDoc u = SubDoc.ParseAss(tr.ToAss());
            Check("original text and language are saved", u.Lines[0].Original == "Hall\u00F3\n\u00FE\u00FA" && u.Lines[1].Original == null && u.Lines[2].Original == "\u00DEri\u00F0ji: 3" && u.Language == "is" && u.ToAss() == SubDoc.ParseAss(u.ToAss()).ToAss() && u.OtherSections.Count == 0, u.ToAss());
            Check("YouTube never sees them", !Ours(u).Contains("Hall\u00F3") && Ours(u).Contains("Second"));
        }

        static void Spelled(string dir)
        {
            MyWords.FileName = Path.Combine(dir, "words.lex");
            File.Delete(MyWords.FileName);
            MyWords.ReadAgain();
            Console.WriteLine("  spell checkers: " + string.Join(" ", Speller.Languages));
            Check("English is there", Speller.Best("en") != null && Speller.Best("en").StartsWith("en"), string.Join(" ", Speller.Languages));
            Check("the best one for a language", Speller.Best("en-US") == "en-US" && Speller.Best("xx") == null && Speller.Best(null) == null && Speller.For(null) == null);
            Speller s = Speller.For(Speller.Best("en"));
            Check("finds wrong words", string.Join(" ", s.Check("Helo my frend, how are you today?")) == "Helo frend", string.Join(" ", s.Check("Helo my frend, how are you today?")));
            Check("and knows better ones", s.Suggest("frend").Contains("friend") && s.Suggest("frend").Length <= 5, string.Join(" ", s.Suggest("frend")));
            Check("songs may repeat themselves", s.Check("run run run away").Count == 0);
            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Text = "Blitzo has a {\\c&H0000FF&}frend{\\c}";
            d.Add(3000, 4000, "Default", "My frend\\Nis Blitzo");
            d.Add(4000, 5000, "Default", "\u266A La la \u266A");
            List<Mistake> all = s.CheckAll(d.Lines);
            Check("everything in a file", string.Join(" ", all.Select(m => m.Word + m.Count).OrderBy(x => x)) == "Blitzo2 frend2", string.Join(" ", all.Select(m => m.Word + m.Count)));
            MyWords.Add("Blitzo");
            MyWords.ReadAgain();
            Check("a remembered word is right", s.CheckAll(d.Lines).Single().Word == "frend" && s.Check("Blitzo's dog").Count == 0);
            Names.Set("Moxxie", "Fire");
            Check("and so are the names of people", s.Check("Moxxie is here").Count == 0);
            Names.Set("Moxxie", null);
        }

        static void WriteWav(string path, int seconds, Func<double, double> sound)
        {
            using (BinaryWriter w = new BinaryWriter(File.Create(path)))
            {
                w.Write(new byte[44]);
                for (int i = 0; i < seconds * 16000; i++) w.Write((short)(sound(i / 16000.0) * 32000));
            }
        }

        static object Hidden(string name, params object[] args) { return typeof(SpeechJob).GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Invoke(null, args); }
        static double Of(object o, string field) { return (double)o.GetType().GetField(field).GetValue(o); }

        /// <summary>Finding the parts of a song where Whisper got stuck.</summary>
        static void Songs(string dir)
        {
            string wav = Path.Combine(dir, "song.wav"), again = Path.Combine(dir, "again.wav");
            // Two minutes: music, but silence from 80 to 110 s. The tone says which second it is.
            WriteWav(wav, 120, t => t >= 80 && t < 110 ? 0 : 0.2 * Math.Sin(2 * Math.PI * (200 + 10 * Math.Floor(t)) * t));
            Func<double, double, string, SpokenSegment> s = (a, b, t) => new SpokenSegment { Start = a * 1000, End = b * 1000, Text = t };
            Func<List<SpokenSegment>, string> holes = h => string.Join(" ", ((System.Collections.IEnumerable)Hidden("FindHoles", wav, h, 120000.0)).Cast<object>().Select(x => Of(x, "Start") / 1000 + "-" + Of(x, "End") / 1000));
            Check("nothing written, everything is heard again", holes(new List<SpokenSegment>()) == "0-120", holes(new List<SpokenSegment>()));
            List<SpokenSegment> some = new List<SpokenSegment> { s(1, 5, "One"), s(6, 12, "two"), s(40, 45, "three"), s(50, 79, "a long line that goes on and on, with a lot of words in it until the end"), s(111, 115, "four") };
            Check("only long parts with something to hear", holes(some) == "12-40", holes(some));
            List<SpokenSegment> circle = Enumerable.Range(0, 30).Select(i => s(i * 2, i * 2 + 2, "Hey hey")).ToList();
            circle.Add(s(60, 78, "And then it goes on"));
            Check("going around in circles counts as nothing", holes(circle) == "2-60 78-120", holes(circle));
            Check("a chorus doesn't", holes(new List<SpokenSegment> { s(0, 10, "Run"), s(10, 20, "Run"), s(20, 30, "Run"), s(30, 45, "Run"), s(45, 60, "Run"), s(60, 79, "Run") }) == "79-120");
            object list = Hidden("FindHoles", wav, some, 120000.0);
            Hidden("JoinHoles", wav, again, list);
            object first = ((System.Collections.IEnumerable)list).Cast<object>().First();
            byte[] all = File.ReadAllBytes(wav), part = File.ReadAllBytes(again);
            Check("the new sound has exactly those parts", part.Length == 44 + 28 * 32000 + 64000 && Of(first, "At") == 0 && part.Skip(44).Take(5000).SequenceEqual(all.Skip(44 + 12 * 32000).Take(5000)) && Encoding.ASCII.GetString(part, 0, 4) == "RIFF" && BitConverter.ToInt32(part, 40) == part.Length - 44, part.Length.ToString());
            System.Text.RegularExpressions.Regex ghost = (System.Text.RegularExpressions.Regex)typeof(SpeechJob).GetField("Ghost", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
            Check("what Whisper makes up in silence", ghost.IsMatch("Thank you for watching!") && ghost.IsMatch("Thanks.") && ghost.IsMatch(" you") && !ghost.IsMatch("Thank you for the flowers") && !ghost.IsMatch("You are my sunshine"));
            File.Delete(wav); File.Delete(again);
        }

        static void Sounds()
        {
            Check("sound words are unique", SoundWords.All.Select(w => w.Text).Distinct().Count() == SoundWords.All.Length && SoundWords.Groups.Length == 7);
            int[] kinds = SoundWords.All.SelectMany(w => w.Kinds).ToArray();
            Check("and so are the kinds of sound", kinds.Distinct().Count() == kinds.Length && kinds.All(k => k >= 0 && k < 527));
            Check("door slams and sighs are there", SoundWords.All.Any(w => w.Text == "door slams" && w.Kinds.Length > 0) && SoundWords.All.Any(w => w.Text == "sighs" && w.Kinds.Length > 0));
            Check("brackets", SoundWords.InBrackets(" [door  slams] ") == "[door slams]" && SoundWords.InBrackets("[]") == "" && SoundWords.InBrackets("{x}") == "[\uFF5Bx\uFF5D]");
            SubDoc d = SubDoc.CreateNew();
            Func<string, long, long, HeardSound> heard = (w, a, b) => new HeardSound { Word = SoundWords.All.First(x => x.Text == w), Start = a, End = b, Score = 0.8 };
            List<SubLine> added = SoundWords.AddAll(d, new[] { heard("dog barks", 6080, 6300), heard("door slams", 5000, 5200), heard("rain falls", 20000, 60000), heard("laughs", 30000, 39000) }, true);
            Check("they are in order and never on top of each other", string.Join(" ", added.Select(l => l.Text + l.Start + "-" + l.End)) == "[door slams]4920-6000 [dog barks]6000-7200 [rain falls]19920-22920 [laughs]29920-32420", string.Join(" ", added.Select(l => l.Text + l.Start + "-" + l.End)));
            Check("at the top, in a look of their own", added.All(l => l.Style == "Sound words" && l.StyleObject.Alignment == 8 && l.StyleObject.Italic) && d.Lines[0].Text == "Write your subtitle here");
            Check("the second time nothing comes twice", SoundWords.AddAll(d, new[] { heard("dog barks", 6100, 6400), heard("sneezes", 9000, 9100) }, true).Single().Text == "[sneezes]");
            Check("at the bottom when somebody wants that", SoundWords.AddAll(d, new[] { heard("coughs", 50000, 50100) }, false).Single().Text == "{\\an2}[coughs]");
            Check("they convert for YouTube", Ours(d).Contains("[door slams]"));
            Check("the timing repair leaves them alone", new TimingFix().Plan(d.Lines, null).Count == 0);
        }

        /// <summary>Repairing times: every rule by itself, and then a lot of random files.</summary>
        static void Timing()
        {
            Func<long[], SubDoc> make = t =>
            {
                SubDoc d = SubDoc.CreateNew();
                d.Lines.Clear();
                for (int i = 0; i < t.Length; i += 2) d.Add(t[i], t[i + 1], "Default", "Line " + i / 2);
                return d;
            };
            Func<SubDoc, TimingFix, string> fix = (d, f) =>
            {
                foreach (KeyValuePair<SubLine, long[]> c in f.Plan(d.Lines, null)) { c.Key.Start = c.Value[0]; c.Key.End = c.Value[1]; }
                return string.Join(" ", d.Lines.Select(l => l.Start + "-" + l.End));
            };
            TimingFix one = new TimingFix();
            string r = fix(make(new long[] { 0, 2200, 2000, 4000 }), one);
            Check("an overlap ends where the next one starts", r == "0-2000 2000-4000" && one.OverlapsFound == 1 && one.ShortFound == 0 && one.GapsFound == 0, r);
            r = fix(make(new long[] { 0, 3000, 500, 3000 }), one);
            Check("two that belong together stay together", r == "0-3000 500-3000" && one.OverlapsFound == 0, r);
            r = fix(make(new long[] { 0, 300, 5000, 7000 }), one);
            Check("a short one stays longer", r == "0-1000 5000-7000" && one.ShortFound == 1 && one.StillShort == 0, r);
            r = fix(make(new long[] { 0, 2000, 2500, 2900, 3300, 5000 }), one);
            Check("and comes a bit earlier without room after it", r == "0-2000 2300-3300 3300-5000", r);
            r = fix(make(new long[] { 0, 2000, 2400, 2700, 2900, 5000 }), one);
            Check("but not when that is still too short", r == "0-2000 2400-2900 2900-5000" && one.StillShort == 1, r);
            r = fix(make(new long[] { 0, 2000, 2000, 2400, 2400, 5000 }), one);
            Check("without any room it stays", r == "0-2000 2000-2400 2400-5000" && one.StillShort == 1, r);
            r = fix(make(new long[] { 0, 2000, 2120, 4000, 4300, 6000 }), one);
            Check("tiny gaps are closed, real ones stay", r == "0-2120 2120-4000 4300-6000" && one.GapsFound == 1, r);
            r = fix(make(new long[] { 0, 300, 5000, 7000 }), new TimingFix { VideoEnd = 5400, Shortest = 2000 });
            Check("nothing goes past the end of the video", r == "0-2000 5000-7000", r);
            r = fix(make(new long[] { 9600, 9900 }), new TimingFix { VideoEnd = 10000 });
            Check("not even the last one", r == "9600-10000", r);
            r = fix(make(new long[] { 9200, 9500 }), new TimingFix { VideoEnd = 10000 });
            Check("which comes a bit earlier", r == "9000-10000", r);
            r = fix(make(new long[] { 0, 2200, 2000, 2300, 2400, 4000 }), new TimingFix { Overlaps = false, Short = false, Gaps = false });
            Check("nothing chosen, nothing changed", r == "0-2200 2000-2300 2400-4000", r);

            // Only the selected ones, and different places on the video.
            SubDoc sel = make(new long[] { 0, 2200, 2000, 4200, 4000, 6000 });
            Check("only the selected ones", one.Plan(sel.Lines, new[] { sel.Lines[1] }).Keys.Single() == sel.Lines[1] && one.OverlapsFound == 1);
            SubDoc talk = make(new long[] { 0, 2200, 2000, 4200 });
            talk.Lines[1].Text = "{\\an8}Up here";
            Check("different places may overlap", one.Plan(talk.Lines, null).Count == 0 && one.OverlapsFound == 0);
            SubDoc dream = make(new long[] { 0, 2200, 2000, 4200, 4100, 6000 });
            CrewPreset.Apply(dream, new[] { dream.Lines[0], dream.Lines[2] }, CrewPreset.People[0], null);
            CrewPreset.Apply(dream, new[] { dream.Lines[1] }, CrewPreset.People[5], null);
            Check("people of Color Crew too", one.Plan(dream.Lines, null).Count == 0);
            SubDoc empty = make(new long[] { 0, 2200, 2000, 2100, 2150, 4000 });
            empty.Lines[1].Text = "";
            Check("lines without text don't count", fix(empty, new TimingFix()) == "0-2150 2000-2100 2150-4000", string.Join(" ", empty.Lines.Select(l => l.Start + "-" + l.End)));

            // Any mess: no new overlaps, nothing shorter, no big jumps, and a second time there is nothing left to do.
            Random dice = new Random(11);
            int worse = 0, jumps = 0, again = 0, shorter = 0, lost = 0;
            for (int n = 0; n < 400; n++)
            {
                List<long> t = new List<long>();
                long at = dice.Next(0, 2000);
                for (int i = 0; i < 40; i++)
                {
                    long start = Math.Max(0, at + dice.Next(-60, 90) * 10), end = start + dice.Next(5, 400) * 10;
                    t.Add(start); t.Add(end);
                    at = dice.Next(3) == 0 ? end + dice.Next(0, 60) * 10 : end;
                }
                SubDoc d = make(t.ToArray());
                Func<int> together = () => { List<SubLine> o = d.Lines.OrderBy(l => l.Start).ToList(); return Enumerable.Range(0, o.Count).Sum(i => Enumerable.Range(i + 1, o.Count - i - 1).Count(j => o[j].Start < o[i].End)); };
                int before = together();
                long[] s = d.Lines.Select(l => l.Start).ToArray(), e = d.Lines.Select(l => l.End).ToArray();
                TimingFix f = new TimingFix();
                fix(d, f);
                if (together() > before) worse++;
                for (int i = 0; i < s.Length; i++)
                {
                    if (d.Lines[i].Start > s[i] || s[i] - d.Lines[i].Start > 300) jumps++;
                    if (d.Lines[i].Duration <= 0) lost++;
                    if (d.Lines[i].Duration < 1000 && d.Lines[i].Duration * 2 < e[i] - s[i]) shorter++;
                }
                TimingFix second = new TimingFix();
                string once = string.Join(" ", d.Lines.Select(l => l.Start + "-" + l.End));
                if (fix(d, second) != once) again++;
            }
            Check("random files never get worse", worse == 0 && lost == 0 && shorter == 0, worse + " " + lost + " " + shorter);
            Check("starts move at most a little", jumps == 0, jumps.ToString());
            Check("one time is enough", again == 0, again + " of 400");
            SubDoc big = make(Enumerable.Range(0, 3000).SelectMany(i => new long[] { i * 1500, i * 1500 + 1450 }).ToArray());
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            int changed = new TimingFix().Plan(big.Lines, null).Count;
            Console.WriteLine("  timing of 3000 lines checked in " + clock.ElapsedMilliseconds + " ms");
            Check("quick with many lines, too", changed == 2999 && clock.ElapsedMilliseconds < 500);
        }

        static void Finding()
        {
            SubDoc d = SubDoc.CreateNew();
            Func<string, SubLine> line = t => { d.Lines[0].Text = t; d.Lines[0].Style = "Default"; return d.Lines[0]; };
            Func<string, string, string, string> rep = (t, what, with) => { SubLine l = line(t); new Finder(what, false, false).Replace(l, with); return l.Text; };
            Check("a simple word", rep("Hello Sapnapp", "Sapnapp", "Sapnap") == "Hello Sapnap");
            Check("colors are not text", new Finder("c&H", false, false).All(new[] { line("{\\c&H0000FF&}red{\\c} fad") }).Count == 0 && new Finder("fad", false, false).All(new[] { line("{\\fad(100,100)}fad") }).Count == 1);
            string r = rep("Look at {\\c&H0000FF&}Gorge{\\c} now", "gorge", "George");
            Check("the color stays on the word", r == "Look at {\\c&H0000FF&}George{\\c&HFFFFFF&} now", r);
            r = rep("dream, Dream and DREAM", "dream", "cloud");
            Check("capitals like before", r == "cloud, Cloud and CLOUD", r);
            Check("unless the new word has its own", rep("dream DREAM", "dream", "iPhone") == "iPhone iPhone");
            SubLine exact = line("dream Dream");
            new Finder("Dream", true, false).Replace(exact, "sky");
            Check("same capital letters only", exact.Text == "dream sky", exact.Text);
            SubLine whole = line("cat catch Cat.");
            Check("whole words only", new Finder("cat", false, true).Replace(whole, "dog") == 2 && whole.Text == "dog catch Dog.", whole.Text);
            r = rep("the big\\Nhouse is here", "big house", "small home");
            Check("over two rows", r == "the small\\Nhome is here", r);
            Check("signs are only signs", rep("What?! (yes) a+b", "(yes) a+b", "$1 \\d") == "What?! $1 \\{}d", rep("What?! (yes) a+b", "(yes) a+b", "$1 \\d"));
            Check("braces can't become codes", rep("hi", "hi", "{x}") == "\uFF5Bx\uFF5D");
            Check("taking a word out", rep("oh um my um god", "um", "") == "oh my god", rep("oh um my um god", "um", ""));
            Check("taking everything out", Util.StripTags(rep("um", "um", "")) == "");
            Check("a word in its own replacement", rep("no no", "no", "no no") == "no no no no");

            // Karaoke, a rainbow and real word times.
            SubLine k = line("x");
            RichLine sung = new RichLine { Karaoke = KaraokeMode.CurrentWord, Words = new List<WordTime> { new WordTime(10, 40), new WordTime(60, 90), new WordTime(100, 180) } };
            sung.Runs.Add(new RunFmt { T = "Hello Gorge now" });
            k.Text = sung.ToAss(k.StyleObject, 3000);
            new Finder("gorge", false, false).Replace(k, "George");
            RichLine after = RichLine.Parse(k.Text, k.StyleObject, 3000);
            Check("words keep their times", after.Plain == "Hello George now" && Show(after.Words) == "10-40 60-90 100-180", Show(after.Words));
            new Finder("George", false, false).Replace(k, "my friend");
            after = RichLine.Parse(k.Text, k.StyleObject, 3000);
            Check("two words for one share its time", after.Plain == "Hello My friend now" && after.Words.Count == 4 && after.Words[1].Start == 60 && after.Words[2].End == 90 && after.Words[3].Start == 100, after.Plain + " " + Show(after.Words));
            SubLine rain = line("My colorful friend");
            Presets.Apply(d, d.Lines, Presets.All.First(p => p.Name == "Rainbow"));
            new Finder("colorful", false, false).Replace(rain, "wonderful");
            RichLine bow = RichLine.Parse(rain.Text, rain.StyleObject, 3000);
            Check("a rainbow stays one", bow.Plain == "My wonderful friend" && bow.Runs.Count > 14, rain.Text);

            // Lines with codes of their own.
            SubLine odd = line("{\\t(0,500,\\fs60)}Hello gor{\\i1}ge and gorge\\Nnow");
            Finder g = new Finder("gorge", false, false);
            Check("custom codes: only the text in between", g.All(d.Lines).Count == 2 && g.Replace(odd, "George") == 1 && odd.Text == "{\\t(0,500,\\fs60)}Hello gor{\\i1}ge and George\\Nnow", odd.Text);
            List<Hit> hits = new Finder("e", false, false).All(new[] { line("Hello there") });
            Check("places are right", string.Join(" ", hits.Select(x => x.At)) == "1 8 10");
            Check("one at a time", new Finder("e", false, false).Replace(d.Lines[0], "3", 8) == 1 && d.Lines[0].Text == "Hello th3re");

            SubDoc many = SubDoc.CreateNew();
            many.Lines.Clear();
            for (int i = 0; i < 3000; i++) many.Add(i * 1000, i * 1000 + 900, "Default", i % 3 == 0 ? "{\\c&H0000FF&}Nobody{\\c} said that " + i : "Nobody said that " + i);
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            Finder n = new Finder("nobody", false, false);
            int found = n.All(many.Lines).Count;
            long find = sw.ElapsedMilliseconds;
            foreach (SubLine l in many.Lines) n.Replace(l, "everybody");
            Console.WriteLine("  3000 lines: found in " + find + " ms, replaced in " + (sw.ElapsedMilliseconds - find) + " ms");
            Check("quick with many lines", found == 3000 && find < 400 && many.Lines.All(l => Util.StripTags(l.Text).StartsWith("Everybody said")));
        }

        /// <summary>Everything around the translator, with made up answers.</summary>
        static void Translating()
        {
            Func<string[], Dictionary<string, string>, string, SubDoc> go = (lines, answers, to) =>
            {
                SubDoc d = SubDoc.CreateNew();
                d.Lines.Clear();
                for (int i = 0; i < lines.Length; i++)
                {
                    string[] p = lines[i].Split(new[] { '|' }, 2);
                    d.Add(i * 2000, i * 2000 + 1900, p.Length > 1 ? p[0] : "Default", p[p.Length - 1]);
                }
                Translation t = new Translation(d.Lines);
                string[] unknown = t.Requests.Where(q => !answers.ContainsKey(q)).ToArray();
                Check("translator is asked the right things", unknown.Length == 0 && t.Requests.Count == answers.Count, "asked: " + string.Join(" / ", t.Requests));
                t.Apply(t.Requests.Select(q => answers.ContainsKey(q) ? answers[q] : q).ToList(), to);
                return d;
            };
            Func<SubDoc, string> all = d => string.Join(" / ", d.Lines.Select(l => l.Text));

            string r = all(go(new[] { "Make this {\\c&H00E6FF&}word{\\c} pop" }, new Dictionary<string, string> { { "Make this word pop", "Ger\u00F0u \u00FEetta or\u00F0 pop." }, { "word", "or\u00F0" } }, "is"));
            Check("a colored word keeps its color", r == "Ger\u00F0u \u00FEetta {\\c&H00E6FF&}or\u00F0{\\c&HFFFFFF&} pop", r);
            r = all(go(new[] { "I bought a {\\c&H0000FF&}red car{\\c}, yesterday." }, new Dictionary<string, string> { { "I bought a red car, yesterday.", "Compr\u00E9 un coche rojo ayer." }, { "red car", "carro rojo" } }, "es"));
            Check("also when the words change places", r == "Compr\u00E9 un {\\c&H0000FF&}coche rojo{\\c&HFFFFFF&} ayer." || r == "Compr\u00E9 un coche {\\c&H0000FF&}rojo{\\c&HFFFFFF&} ayer.", r);
            r = all(go(new[] { "Look at the {\\c&H0000FF&}big{\\c} house" }, new Dictionary<string, string> { { "Look at the big house", "Mira esa casa enorme" }, { "big", "grande" } }, "es"));
            Check("without the word, one at the same place is taken", Regex.Matches(r, "c&H0000FF&").Count == 1 && Util.StripTags(r) == "Mira esa casa enorme", r);

            SubDoc joined = go(new[] { "Today we are going to", "build the biggest house", "in Minecraft." }, new Dictionary<string, string> { { "Today we are going to build the biggest house in Minecraft.", "Hoy vamos a construir la casa m\u00E1s grande en Minecraft." } }, "es");
            r = all(joined);
            Check("a sentence over three lines is translated as one", r == "Hoy vamos a construir / la casa m\u00E1s grande / en Minecraft.", r);
            r = all(go(new[] { "We won.", "Come here and", "sit down! Now." }, new Dictionary<string, string> { { "We won.", "Ganamos." }, { "Come here and sit down!", "\u00A1Ven aqu\u00ED y si\u00E9ntate!" }, { "Now.", "Ahora." } }, "es"));
            Check("two sentences are cut where the first one ends", r == "Ganamos. / \u00A1Ven aqu\u00ED y / si\u00E9ntate! Ahora.", r);
            r = all(go(new[] { "Crew green|This is", "Crew blue|What?", "Crew green|mine." }, new Dictionary<string, string> { { "This is mine.", "Esto es m\u00EDo." }, { "What?", "\u00BFQu\u00E9?" } }, "es"));
            Check("somebody who talks in between stays apart", r == "Esto es / \u00BFQu\u00E9? / m\u00EDo.", r);
            r = all(go(new[] { "Crew green|Hello my friend", "Crew blue|Hi sir.", "Crew green|Where is Loona?" }, new Dictionary<string, string> { { "Hello my friend", "Hola amigo" }, { "Hi sir.", "Hola se\u00F1or." }, { "Where is Loona?", "\u00BFD\u00F3nde est\u00E1 Loona?" } }, "es"));
            Check("a capital letter after a pause is a new sentence", r == "Hola amigo / Hola se\u00F1or. / \u00BFD\u00F3nde est\u00E1 Loona?", r);
            r = all(go(new[] { "hello darkness my old friend", "i have come to talk" }, new Dictionary<string, string> { { "hello darkness my old friend", "Hola oscuridad" }, { "i have come to talk", "He venido a hablar." } }, "es"));
            Check("songs without full stops stay line by line", r == "Hola oscuridad / He venido a hablar", r);
            r = all(go(new[] { "I don't", "know", "it." }, new Dictionary<string, string> { { "I don't know it.", "Nein." } }, "de"));
            Check("one word for three lines is shown on all of them", r == "Nein. / Nein. / Nein.", r);
            r = all(go(new[] { "Mr. Smith is here. Really?" }, new Dictionary<string, string> { { "Mr. Smith is here.", "El Sr. Smith est\u00E1 aqu\u00ED" }, { "Really?", "\u00BFEn serio" } }, "es"));
            Check("Mr. is no end, and lost marks come back", r == "El Sr. Smith est\u00E1 aqu\u00ED. \u00BFEn serio?", r);

            r = all(go(new[] { "- Hello, fishes!", "\u266A La la land \u266A", "[door closes]", "LET'S GO!", "...", "{\\t(0,500,\\fs60)}Custom" }, new Dictionary<string, string>
                { { "Hello, fishes!", "- Hall\u0137, fiskar!" }, { "La la land", "\u266A La la land." }, { "door closes", "Hur\u0111 lokast." }, { "LET'S GO!", "Af sta\u0111!" } }, "is"));
            Check("dashes, notes, brackets and capitals stay", r == "- Hall\u00F3, fiskar! / \u266A La la land \u266A / [Hur\u00F0 lokast] / AF STA\u00D0! / ... / {\\t(0,500,\\fs60)}Custom", r);
            Check("wrong old letters are put right", Translation.Tidy("Yes.", "\u016Aa\u0111 var g\u0137\u0111ur ma\u0111ur.", "is") == "\u00DEa\u00F0 var g\u00F3\u00F0ur ma\u00F0ur.");

            // Rainbows, two rows and karaoke.
            SubDoc fancy = SubDoc.CreateNew();
            fancy.Lines[0].Text = "Hello my friend\\Nhow are you today";
            Presets.Apply(fancy, fancy.Lines, Presets.All.First(p => p.Name == "Rainbow"));
            Translation f = new Translation(fancy.Lines);
            Check("a rainbow is one request", f.Requests.Count == 1 && f.Requests[0] == "Hello my friend how are you today", string.Join(" / ", f.Requests));
            f.Apply(new[] { "Hallo mein Freund wie geht es dir heute" }, "de");
            RichLine rich = RichLine.Parse(fancy.Lines[0].Text, fancy.Lines[0].StyleObject, 3000);
            Check("the rainbow goes over the new letters", !rich.Advanced && rich.Plain == "Hallo mein Freund\nwie geht es dir heute" && rich.Runs.Count > 25 && rich.Karaoke == KaraokeMode.Highlight && Regex.Matches(fancy.Lines[0].Text, @"\\k\d+").Count == 8, fancy.Lines[0].Text);
            Check("from the first color to the last", rich.Runs.First().Text == Color.FromRgb(0xFF, 0x5C, 0x5C) && rich.Runs.Last().Text == Color.FromRgb(0xE0, 0x8C, 0xFF));
            Check("every language has a name", Translation.Languages.All(l => l.IndexOf(' ') > 1 && l.Length > l.IndexOf(' ') + 3) && Translation.NameOf("zh_Hant") == "Chinese (traditional)" && Translation.NameOf("is") == "Icelandic");
        }

        static string Show(List<WordTime> w) { return w == null ? "none" : string.Join(" ", w.Select(x => x.Start + "-" + x.End)); }

        /// <summary>Word times must survive saving, editing the text and moving the line.</summary>
        static void WordTimes()
        {
            SubStyle st = SubDoc.CreateNew().FindStyle("Default");
            Func<RichLine> make = () =>
            {
                RichLine r = RichLine.Parse("One two three four", st, 4000);
                r.Words = new List<WordTime> { new WordTime(20, 55), new WordTime(60, 100), new WordTime(100, 130), new WordTime(230, 280) };
                return r;
            };
            const string Times = "20-55 60-100 100-130 230-280";
            foreach (KaraokeMode mode in Enum.GetValues(typeof(KaraokeMode)))
            {
                RichLine r = make();
                r.Karaoke = mode; r.Sung = Color.FromRgb(1, 2, 3); r.Unsung = Color.FromRgb(4, 5, 6); r.FadeIn = 100;
                string s = r.ToAss(st, 4000);
                RichLine b = RichLine.Parse(s, st, 4000);
                Check(mode + ": real word times survive saving", !b.Advanced && b.Karaoke == mode && Show(b.Words) == Times && b.ToAss(st, 4000) == s, s + " -> " + b.Karaoke + " " + Show(b.Words));
                Check(mode + ": the color survives", mode < KaraokeMode.Highlight || (mode == KaraokeMode.Highlight || mode == KaraokeMode.Glitch ? b.Unsung == r.Unsung : b.Sung == r.Sung), s);
            }
            // Typing goes through these steps for every key press.
            Action<string, string, string> edit = (what, text, want) =>
            {
                RichLine r = make();
                string was = r.Plain;
                r.Runs = RichLine.Parse(text, st, 4000).Runs;
                r.Retime(was, 4000);
                Check("editing, " + what, Show(r.Words) == want, Show(r.Words));
            };
            edit("fixing a word keeps every time", "One too three four", Times);
            edit("removing a word keeps the others", "One three four", "20-55 100-130 230-280");
            edit("joining two words covers both", "One twothree four", "20-55 60-130 230-280");
            edit("splitting a word shares its time", "One t wo three four", "20-55 60-80 80-100 100-130 230-280");
            edit("a new word uses the pause", "One two three new four", "20-55 60-100 100-130 130-170 230-280");
            edit("a new word without a pause takes half of the one before", "One two and three four", "20-55 60-80 80-100 100-130 230-280");
            edit("a new last word follows the others", "One two three four five", Times + " 280-320");
            edit("an emptied line forgets the times", "", "none");
            RichLine m = make();
            m.ShiftWords(100);
            Check("a line that starts later keeps its words with the voice", Show(m.Words) == "10-45 50-90 90-120 220-270", Show(m.Words));
            m = make();
            m.ShiftWords(700);
            Check("words that fell off the start stay in order", m.Words.All(x => x.Start >= 0 && x.End > x.Start) && Show(m.Words).EndsWith("160-210"), Show(m.Words));
            Check("Japanese counts characters as words", RichLine.WordMatches("今日は、元気 OK?").Count == 6, string.Join("|", RichLine.WordMatches("今日は、元気 OK?").Select(x => x.Value)));
            Check("other people's karaoke with odd marks stays code", RichLine.Parse(@"{\k20}O{\k30}ne", st, 4000).Advanced);
        }

        /// <summary>Converts every effect on every style and looks at the captions YouTube would show, moment by moment.</summary>
        static void WordEffects()
        {
            Color sung = Color.FromRgb(0x12, 0xAB, 0x34);
            int[][] t = { new[] { 20, 55 }, new[] { 60, 100 }, new[] { 100, 130 }, new[] { 230, 280 }, new[] { 280, 340 } };
            string[] names = { "One", "two", "three", "four", "five" };
            foreach (SubStyle st in SubStyle.Presets())
                foreach (KaraokeMode mode in new[] { KaraokeMode.CurrentWord, KaraokeMode.SmoothFade, KaraokeMode.GlowWord, KaraokeMode.BoxWord, KaraokeMode.PopWord })
                    foreach (bool shift in new[] { false, true })
                    {
                        string id = st.Name + ", " + mode + (shift ? ", color shift" : "") + ": ";
                        SubDoc d = SubDoc.CreateNew();
                        RichLine r = RichLine.Parse("One two\\Nthree four five", st, 4000);
                        r.Karaoke = mode; r.Sung = sung;
                        r.Words = t.Select(x => new WordTime(x[0], x[1])).ToList();
                        if (shift) r.ShiftTo = Color.FromRgb(200, 100, 250);
                        d.Lines[0].Style = st.Name; d.Lines[0].End = 4000; d.Lines[0].Text = r.ToAss(st, 4000);
                        YouTubeConverter.Job job = YouTubeConverter.Prepare(d, d.Lines);
                        YouTubeConverter.Result res = YouTubeConverter.Preview(job);
                        DateTime zero = YTSubConverter.Shared.Formats.SubtitleDocument.TimeBase;
                        Func<int, List<YTSubConverter.Shared.Line>> at = ms => res.Lines.Where(l => l.Start <= zero.AddMilliseconds(ms) && l.End > zero.AddMilliseconds(ms)).ToList();
                        Func<YTSubConverter.Shared.Line, string> read = l => Regex.Replace(string.Concat(l.Sections.Select(s => s.Text)).Replace("\u200B", ""), "\\s+", " ").Trim(); // the converter pads rows with spaces

                        // Never a gap, a double or a changed text.
                        int layers = at(2000).Count, bad = -1;
                        for (int ms = 20; ms < 3980 && bad < 0; ms += 7)
                        {
                            List<YTSubConverter.Shared.Line> now = at(ms);
                            if (now.Count != layers || now.Any(l => read(l) != "One two three four five")) bad = ms;
                        }
                        Check(id + "always exactly one caption with the full text", bad < 0 && layers > 0, "at " + bad + " ms: " + (bad < 0 ? "" : string.Join(" | ", at(bad).Select(read))));

                        Func<int, int, bool> lit = (ms, word) => at(ms).Any(l => l.Sections.Any(s => s.Text.Contains(names[word]) && Lit(s, mode, sung, st)));
                        for (int i = 0; i < names.Length; i++)
                        {
                            int ms = t[i][1] * 10 - 60;
                            string on = string.Join(" ", Enumerable.Range(0, 5).Where(k => lit(ms, k)).Select(k => names[k]));
                            Check(id + "\"" + names[i] + "\" is lit at " + ms + " ms", on == names[i], "lit: " + on);
                        }
                        Check(id + "nothing is lit in the long pause", !Enumerable.Range(0, 5).Any(k => lit(2100, k)));
                        Check(id + "nothing is lit before the first word", !Enumerable.Range(0, 5).Any(k => lit(100, k)));
                        string y = Ytt(job.Ass, job.Options);
                        Check(id + "reaches the YouTube file", mode == KaraokeMode.PopWord ? y.Contains("sz=") : y.IndexOf("#12AB34", StringComparison.OrdinalIgnoreCase) > 0);
                        Check(id + "helper styles stay out of the user's file", !d.ToAss().Contains("~words"));
                    }
        }

        static bool Lit(YTSubConverter.Shared.Section s, KaraokeMode mode, Color c, SubStyle st)
        {
            Func<System.Drawing.Color, bool> same = x => x.R == c.R && x.G == c.G && x.B == c.B && x.A > 200;
            if (mode == KaraokeMode.GlowWord) { System.Drawing.Color g; return s.ShadowColors.TryGetValue(YTSubConverter.Shared.ShadowType.Glow, out g) && same(g); }
            if (mode == KaraokeMode.BoxWord) return same(s.BackColor);
            return same(s.ForeColor) && (mode != KaraokeMode.PopWord || s.Scale > 1.05);
        }

        /// <summary>
        /// Random lines with very short words, fades and RGB split. Long after its turn, a word must look exactly like a word that was never lit.
        /// YTSubConverter loses the end of a change when the next one follows within a frame, so this is where words could stay lit.
        /// </summary>
        static void QuickWords()
        {
            Random rnd = new Random(7);
            DateTime zero = YTSubConverter.Shared.Formats.SubtitleDocument.TimeBase;
            SubStyle[] styles = SubStyle.Presets().ToArray();
            KaraokeMode[] modes = { KaraokeMode.CurrentWord, KaraokeMode.SmoothFade, KaraokeMode.GlowWord, KaraokeMode.BoxWord, KaraokeMode.PopWord };
            int stuck = 0, looked = 0, lit = 0, litLooked = 0;
            string example = "";
            for (int n = 0; n < 500; n++)
            {
                SubStyle st = styles[rnd.Next(styles.Length)];
                KaraokeMode mode = modes[n % modes.Length];
                int count = rnd.Next(1, 8), at = rnd.Next(0, 30);
                List<WordTime> times = new List<WordTime>();
                for (int i = 0; i < count; i++)
                {
                    int len = rnd.Next(1, rnd.Next(3) == 0 ? 60 : 16);
                    times.Add(new WordTime(at, at + len));
                    at += len + (rnd.Next(2) == 0 ? rnd.Next(0, 20) : rnd.Next(5) == 0 ? rnd.Next(40, 120) : 0);
                }
                int length = at * 10 + rnd.Next(0, 1500), start = rnd.Next(0, 500) * 10;
                bool chroma = rnd.Next(4) == 0;
                int fade = rnd.Next(2) == 0 ? 0 : rnd.Next(5, 40) * 10;
                Func<List<WordTime>, int, List<YTSubConverter.Shared.Line>> convert = (w, ms) =>
                {
                    SubDoc d = SubDoc.CreateNew();
                    RichLine r = RichLine.Parse(string.Join(" ", Enumerable.Range(0, count).Select(i => "w" + i)), st, ms);
                    r.Karaoke = mode; r.Sung = Color.FromRgb(0x12, 0xAB, 0x34); r.Words = w; r.FadeIn = fade; r.FadeOut = fade; r.Chroma = chroma;
                    d.Lines[0].Style = st.Name; d.Lines[0].Start = start; d.Lines[0].End = start + ms; d.Lines[0].Text = r.ToAss(st, ms);
                    return YouTubeConverter.Preview(YouTubeConverter.Prepare(d, d.Lines)).Lines;
                };
                // The look of a word at a moment, over all layers.
                Func<List<YTSubConverter.Shared.Line>, int, int, string> look = (lines, ms, word) => string.Join(" + ", lines.Where(l => l.Start <= zero.AddMilliseconds(start + ms) && l.End > zero.AddMilliseconds(start + ms))
                    .SelectMany(l => l.Sections.Where(s => s.Text.Contains("w" + word)).Select(s => s.ForeColor.ToArgb().ToString("X8") + " " + s.BackColor.ToArgb().ToString("X8") + " " + s.Scale.ToString("0.00") + " "
                        + string.Join(",", s.ShadowColors.OrderBy(x => x.Key).Select(x => x.Key + x.Value.ToArgb().ToString("X8"))) + " x" + (l.Position == null ? "640" : l.Position.Value.X.ToString("0")))).OrderBy(x => x));
                List<YTSubConverter.Shared.Line> real = convert(times, length);
                List<YTSubConverter.Shared.Line> never = convert(Enumerable.Range(0, count).Select(i => new WordTime(1900 + i * 2, 1902 + i * 2)).ToList(), 20000);
                for (int i = 0; i < count; i++)
                {
                    string normal = look(never, 9000, i);
                    int wordEnd = Math.Max(times[i].End * 10 + 40, times[i].Start * 10 + (mode == KaraokeMode.SmoothFade ? 160 : 60));
                    int gone = wordEnd + 400 + (mode == KaraokeMode.SmoothFade ? 600 : 100) + 160;
                    for (int ms = Math.Max(gone, Math.Max(fade, chroma ? 270 : 0) + 200); ms < length - Math.Max(fade, chroma ? 270 : 0) - 120; ms += 90)
                    {
                        looked++;
                        if (look(real, ms, i) == normal) continue;
                        if (stuck++ == 0) example = st.Name + " " + mode + " fade " + fade + " chroma " + chroma + " start " + start + " word " + i + " at " + ms + " of " + length + ", times " + Show(times) + "\n   is     " + look(real, ms, i) + "\n   wanted " + normal;
                    }
                    // While a longer word is said it must be lit.
                    int middle = times[i].End * 10 - 50;
                    if (times[i].End - times[i].Start < 30 || middle > length - fade - 100 || chroma || middle < fade + 200) continue;
                    litLooked++;
                    if (look(real, middle, i) != normal) lit++;
                }
            }
            Check("quick words never stay lit (" + looked + " looks)", stuck == 0 && looked > 1000, stuck + " stuck, first: " + example);
            Check("longer words light up between quick ones (" + litLooked + " looks)", lit == litLooked && litLooked > 100, lit + " of " + litLooked);
        }

        /// <summary>The preset must give the same numbers as the caption track of Dream's own video.</summary>
        /// <summary>How different two colors look to an eye: the distance in the Lab colors. Below 10 people mix them up.</summary>
        static double Apart(Color a, Color b)
        {
            Func<Color, double[]> lab = c =>
            {
                double[] l = new[] { c.R, c.G, c.B }.Select(v => { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }).ToArray();
                double[] f = new[] { (0.4124 * l[0] + 0.3576 * l[1] + 0.1805 * l[2]) / 0.95047, 0.2126 * l[0] + 0.7152 * l[1] + 0.0722 * l[2], (0.0193 * l[0] + 0.1192 * l[1] + 0.9505 * l[2]) / 1.08883 }.Select(x => x > 0.008856 ? Math.Pow(x, 1 / 3.0) : 7.787 * x + 16 / 116.0).ToArray();
                return new[] { 116 * f[1] - 16, 500 * (f[0] - f[1]), 200 * (f[1] - f[2]) };
            };
            double[] p = lab(a), q = lab(b);
            return Math.Sqrt(Math.Pow(p[0] - q[0], 2) + Math.Pow(p[1] - q[1], 2) + Math.Pow(p[2] - q[2], 2));
        }

        static void CrewLook()
        {
            // Enough colors for a lot of people, and nobody looks like somebody else.
            Check("fourteen people", CrewPreset.People.Length == 14 && CrewPreset.People.Select(p => p.Name).Distinct().Count() == 14 && Enumerable.Range(0, 14).Select(i => CrewPreset.Auto(i).Name).Distinct().Count() == 14 && CrewPreset.Auto(14).Name == "green" && CrewPreset.Auto(0).Name == "green" && CrewPreset.Auto(6).Name == "gold");
            foreach (CrewPerson p in CrewPreset.People)
            {
                Color dark = CrewPreset.Dark(p.Color);
                double far = CrewPreset.People.Where(o => o != p).Min(o => Apart(o.Color, p.Color));
                Check(p.Name + " is easy to tell apart, and darker before it is said", far > (Array.IndexOf(CrewPreset.People, p) < CrewPreset.InRow ? 20 : 30) && Math.Max(dark.R, Math.Max(dark.G, dark.B)) < Math.Max(p.Color.R, Math.Max(p.Color.G, p.Color.B)), far + " " + dark);
            }
            // A file from before the looks had their new name.
            SubDoc fresh = SubDoc.CreateNew();
            SubLine one = fresh.Lines[0], two = fresh.Add(3000, 5000, "Default", "Second"), three = fresh.Add(6000, 8000, "Default", "Third");
            CrewPreset.Apply(fresh, new[] { one }, CrewPreset.People[0], null); CrewPreset.Apply(fresh, new[] { two }, CrewPreset.People[5], null);
            string now = fresh.ToAss(), was = Regex.Replace(now, @"\bCrew (green|red)\b", "Dream $1");
            SubDoc opened = SubDoc.ParseAss(was);
            Check("an old file gets the new names", was != now && opened.ToAss() == SubDoc.ParseAss(now).ToAss() && opened.Lines[0].Style == "Crew green" && opened.Lines[1].Style == "Crew red" && opened.Lines[2].Style == "Default", string.Join(" ", opened.Lines.Select(l => l.Style)));
            Check("and looks the same on YouTube", Ours(opened) == Ours(SubDoc.ParseAss(now)));
            Check("only the old looks are renamed", CrewPreset.NewName("Dream green + box") == "Crew green + box" && CrewPreset.NewName("Dream team") == "Dream team" && CrewPreset.NewName("My Dream red") == "My Dream red" && CrewPreset.NewName("Fire") == "Fire" && CrewPreset.NewName(null) == null && CrewPreset.NewName("") == "");
            opened = SubDoc.ParseAss(was.Replace("Third", "{\\rDream red}Third"));
            Check("codes in the text too", opened.Lines[2].Text == "{\\rCrew red}Third", opened.Lines[2].Text);
            // Both names in one file, once with the same look and once with another one.
            string both = now.Replace("[Events]", Regex.Match(now, "Style: Crew green[^\r\n]*").Value.Replace("Crew green", "Dream green") + "\r\n\r\n[Events]").Replace(",Default,", ",Dream green,");
            opened = SubDoc.ParseAss(both);
            Check("two names for the same look become one", opened.Styles.Count(x => x.Name == "Crew green") == 1 && opened.Styles.All(x => x.Name != "Dream green") && opened.Lines[2].Style == "Crew green", string.Join(", ", opened.Styles.Select(x => x.Name)));
            opened = SubDoc.ParseAss(Regex.Replace(both, "(Style: Dream green,[^,]*,)[^,]*", "${1}80"));
            Check("two looks stay two", opened.Lines[2].Style == "Dream green" && CrewPreset.PersonOf(opened.Lines[2].StyleObject) == CrewPreset.People[0], opened.Lines[2].Style);
            string names = Names.FileName;
            Names.FileName = Path.Combine(Path.GetTempPath(), "crew-names-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(Names.FileName, "[{\"Name\":\"Blitz\",\"Look\":\"Dream red\"},{\"Name\":\"Loona\",\"Look\":\"Neon pink\"}]"); Names.ReadAgain();
            Check("remembered people keep their color", Names.Find("Blitz").Look == "Crew red" && Names.Find("Loona").Look == "Neon pink", Names.Find("Blitz").Look);
            File.Delete(Names.FileName); Names.FileName = names; Names.ReadAgain();

            // Light and dark color, and height, read from https://www.youtube.com/watch?v=lD4hM0P7hBI
            // Four of his dark colors (1C648C, 8C3500, 700E00 and 6F5406) are hard to read, so ours are brighter there since 2.2.1.
            string[] real = { "99FF33 548C1C 91", "33B5FF 407A9A 91", "FEFEFE 8C8C8C 91", "FF6000 A0643E 82", "FFC0C0 8C6A6A 82", "CC1A00 9A635C 73", "C9980B 846F32 73" };
            for (int i = 0; i < real.Length; i++)
            {
                CrewPerson who = CrewPreset.People[i];
                SubDoc d = SubDoc.CreateNew();
                d.Lines[0].Style = "Pink glow";
                d.Lines[0].Text = "{\\fad(200,200)\\c&H00FF00&}Some words {\\fs60}to\\N say";
                CrewPreset.Apply(d, d.Lines, who, null);
                string y = Ours(d), id = "Crew " + who.Name + ": ";
                string[] want = real[i].Split(' ');
                List<string> pens = Regex.Matches(y, "<pen [^>]*>").Cast<Match>().Select(m => m.Value).Where(p => !p.Contains("fo=\"0\"")).ToList(); // the converter adds invisible helpers
                string[] colors = pens.Select(p => Regex.Match(p, "fc=\"#(\\w+)\"").Groups[1].Value.ToUpperInvariant()).Distinct().OrderBy(x => x).ToArray();
                Check(id + "same two colors", colors.SequenceEqual(new[] { want[0], want[1] }.OrderBy(x => x)), string.Join(" ", colors));
                Check(id + "same size, box and no outline", pens.All(p => p.Contains("sz=\"90\"") && p.Contains("bo=\"191\"") && p.Contains("bc=\"#080808\"") && !Regex.IsMatch(p, "et=\"[1-4]\"")), string.Join("\n", pens));
                string wp = Regex.Match(y, "<wp id=\"1\"[^>]*>").Value;
                Check(id + "same place", wp.Contains("ap=\"4\"") && wp.Contains("ah=\"50\"") && wp.Contains("av=\"" + want[2] + "\""), string.Join(" ", Regex.Matches(y, "<wp [^>]*>").Cast<Match>().Select(m => m.Value)));
                RichLine r = RichLine.Parse(d.Lines[0].Text, d.Lines[0].StyleObject, d.Lines[0].Duration);
                Check(id + "stays editable with buttons", !r.Advanced && r.Karaoke == KaraokeMode.Highlight && r.Plain == "Some words to\n say", d.Lines[0].Text);
                Check(id + "survives saving", Ours(SubDoc.ParseAss(d.ToAss())) == y);
            }

            // Several people at once.
            SubDoc talk = SubDoc.CreateNew();
            talk.Lines.Clear();
            SubLine a = talk.Add(0, 3000, "Default", "I am green"), b = talk.Add(1000, 4000, "Default", "And I am blue"), c = talk.Add(2000, 5000, "Default", "White here"), e = talk.Add(5000, 6000, "Default", "Alone again");
            CrewPreset.Apply(talk, new[] { a }, CrewPreset.People[0], null);
            CrewPreset.Apply(talk, new[] { b }, CrewPreset.People[1], null);
            CrewPreset.Apply(talk, new[] { c, e }, CrewPreset.People[2], null);
            Func<SubLine, double> y0 = l => RichLine.Parse(l.Text, l.StyleObject, l.Duration).PosY.Value;
            Check("people who talk at the same time get their own row", new[] { a, b, c }.Select(y0).Distinct().Count() == 3 && y0(e) == y0(a), string.Join(" ", new[] { a, b, c, e }.Select(y0)));
            CrewPreset.Apply(talk, talk.Lines, CrewPreset.People[5], null);
            Check("the same for one person in many lines", new[] { a, b, c }.Select(y0).Distinct().Count() == 3 && y0(a) < 540, string.Join(" ", new[] { a, b, c, e }.Select(y0)));
            Check("only used styles are added", talk.Styles.Count(s => s.Name.StartsWith("Crew ")) == 4 && SubDoc.CreateNew().Styles.All(s => CrewPreset.PersonOf(s) == null));

            // Somebody drags one line away. It must stay there, and its old row is free again.
            RichLine moved = RichLine.Parse(b.Text, b.StyleObject, b.Duration);
            moved.PosY = 100;
            b.Text = moved.ToAss(b.StyleObject, b.Duration);
            CrewPreset.Apply(talk, new[] { c }, CrewPreset.People[2], null);
            Check("dragged lines stay where they are", y0(b) == 100 && y0(c) == 643.4 && y0(a) == 519, string.Join(" ", new[] { a, b, c, e }.Select(y0)));
            // A long talk with thousands of lines must not make a click slow.
            SubDoc big = SubDoc.CreateNew();
            big.Lines.Clear();
            for (int i = 0; i < 3000; i++) big.Add(i * 700, i * 700 + 1500, "Default", "Some words number " + i);
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 7; i++) CrewPreset.Apply(big, big.Lines.Where((l, n) => n * 31 % 7 == i), CrewPreset.People[i], null);
            Console.WriteLine("3000 lines, 7 people: " + clock.ElapsedMilliseconds + " ms");
            Check("fast enough", clock.ElapsedMilliseconds < 4000, clock.ElapsedMilliseconds + " ms");
            Check("nobody covers anybody", Enumerable.Range(0, 2997).All(i => new[] { i, i + 1, i + 2 }.Select(n => y0(big.Lines[n])).Distinct().Count() == 3));

            RichLine off = RichLine.Parse(a.Text, a.StyleObject, a.Duration);
            off.Karaoke = KaraokeMode.None;
            a.Text = off.ToAss(a.StyleObject, a.Duration);
            CrewPreset.Apply(talk, new[] { a }, CrewPreset.People[3], null);
            Check("karaoke that was switched off stays off", RichLine.Parse(a.Text, a.StyleObject, a.Duration).Karaoke == KaraokeMode.None && a.Style == "Crew orange", a.Text);
            SubLine code = talk.Add(7000, 8000, "Default", "{\\t(0,300,\\frz20)}Codes");
            Check("custom codes are left alone", CrewPreset.Apply(talk, new[] { code }, CrewPreset.People[0], null) == 1 && code.Text == "{\\t(0,300,\\frz20)}Codes" && code.Style == "Default");

            // Shouting.
            foreach (KaraokeMode mode in Enum.GetValues(typeof(KaraokeMode)))
            {
                SubDoc d = SubDoc.CreateNew();
                CrewPreset.Apply(d, d.Lines, CrewPreset.People[2], mode);
                SubLine l = d.Lines[0];
                RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                r.Grow = true;
                l.Text = r.ToAss(l.StyleObject, l.Duration);
                RichLine again = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                Check("grow, " + mode + ": stays editable", again.Grow && !again.Advanced && again.ToAss(l.StyleObject, l.Duration) == l.Text, l.Text);
                YouTubeConverter.Result res = YouTubeConverter.Preview(YouTubeConverter.Prepare(d, d.Lines));
                DateTime zero = YTSubConverter.Shared.Formats.SubtitleDocument.TimeBase;
                Func<int, double> size = ms => res.Lines.Where(x => x.Start <= zero.AddMilliseconds(ms) && x.End > zero.AddMilliseconds(ms)).SelectMany(x => x.Sections).Where(x => x.Text.Trim().Length > 1).Select(x => (double)x.Scale).DefaultIfEmpty(0).Min();
                if (mode == KaraokeMode.PopWord || mode == KaraokeMode.WordByWord) continue;
                Check("grow, " + mode + ": from normal to 131%", Math.Abs(size(5) - 0.975) < 0.05 && size(250) > 1.05 && size(250) < 1.28 && Math.Abs(size(700) - 1.31) < 0.03 && Math.Abs(size(2900) - 1.31) < 0.03, size(5) + " " + size(250) + " " + size(700) + " " + size(2900));
            }

            // Emptying a line while typing must not turn it into codes.
            foreach (KaraokeMode mode in Enum.GetValues(typeof(KaraokeMode)))
            {
                SubStyle st = SubStyle.Presets()[0];
                RichLine r = RichLine.Parse("Hello there", st, 3000);
                r.Karaoke = mode;
                r.Runs.Clear();
                RichLine empty = RichLine.Parse(r.ToAss(st, 3000), st, 3000);
                Check("an emptied line keeps its effect, " + mode, !empty.Advanced && empty.Karaoke == mode, r.ToAss(st, 3000));
            }
        }

        /// <summary>The fonts made of special letters: normal in the file, special on YouTube.</summary>
        static void Fonts()
        {
            Func<string, bool> whole = s => { for (int i = 0; i < s.Length; i++) { if (char.IsHighSurrogate(s[i])) { if (++i >= s.Length || !char.IsLowSurrogate(s[i])) return false; } else if (char.IsLowSurrogate(s[i])) return false; } return true; };
            const string Abc = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
            foreach (FancyFont f in FancyFonts.All)
            {
                string all = FancyFonts.Write(Abc, f);
                int[] codes = Enumerable.Range(0, all.Length).Where(i => !char.IsLowSurrogate(all[i])).Select(i => char.ConvertToUtf32(all, i)).ToArray();
                Check(f.Name + ": one character for each letter", whole(all) && codes.Length == Abc.Length * (1 + f.Mark.Length), codes.Length.ToString());
                if (f.Letters != null) Check(f.Name + ": 26 letters", f.Letters.Split(' ').Length == 26 && (f.Capitals == null || f.Capitals.Split(' ').Length == 26) && (f.Letters + f.Capitals).Split(' ').All(x => x.Length > 0));
                int same = Abc.Count(c => FancyFonts.Write(c.ToString(), f) == c.ToString());
                Check(f.Name + ": the alphabet is changed", same <= (f.Label == "Small capitals" ? 37 : f.Group == FancyFonts.Fun ? 52 : 10), same + " stayed normal");
                // The gaps in the math alphabets are letters that have another place.
                Check(f.Name + ": no holes", !codes.Any(c => new[] { 0x1D455, 0x1D49D, 0x1D4A0, 0x1D4A1, 0x1D4A3, 0x1D4A4, 0x1D4A7, 0x1D4A8, 0x1D4AD, 0x1D4BA, 0x1D4BC, 0x1D4C4, 0x1D506, 0x1D50B, 0x1D50C, 0x1D515, 0x1D51D, 0x1D53A, 0x1D53F, 0x1D545, 0x1D547, 0x1D548, 0x1D549, 0x1D551 }.Contains(c)), string.Join(" ", codes.Select(c => c.ToString("X"))));
                foreach (KaraokeMode mode in new[] { KaraokeMode.None, KaraokeMode.Highlight, KaraokeMode.CurrentWord, KaraokeMode.PopWord })
                {
                    SubDoc d = SubDoc.CreateNew();
                    SubStyle st = d.Lines[0].StyleObject;
                    RichLine r = RichLine.Parse("Sing it\\Nloud now", st, 3000);
                    r.Karaoke = mode;
                    r.Slice(0, 4)[0].Font = f.Name;
                    d.Lines[0].Text = r.ToAss(st, 3000);
                    RichLine back = RichLine.Parse(SubDoc.ParseAss(d.ToAss()).Lines[0].Text, st, 3000);
                    Check(f.Name + ", " + mode + ": the file keeps normal letters", back.Plain == "Sing it\nloud now" && !back.Advanced && back.Runs[0].Font == f.Name && back.Runs[0].T == "Sing");
                    string y = System.Net.WebUtility.HtmlDecode(Ours(d));
                    Check(f.Name + ", " + mode + ": YouTube gets the special word, and only that", y.Contains(FancyFonts.Write("Sing", f)) && y.Contains("loud") && !y.Contains("Fancy") && whole(y), y);
                }
            }
            FancyFont outline = FancyFonts.Find("fancy outline"), script = FancyFonts.Find("Fancy Script"), wide = FancyFonts.Find("Fancy Wide");
            Check("every font has its own name", FancyFonts.All.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == FancyFonts.All.Length && FancyFonts.All.Length >= 40, FancyFonts.All.Length.ToString());
            Check("lines go on letters and numbers, not on spaces", FancyFonts.Write("a 1!", FancyFonts.Find("Fancy Crossed out")) == "a\u0336 1\u0336!");
            Check("letters with their own place", FancyFonts.Write("CHNPQRZ", outline) == "\u2102\u210D\u2115\u2119\u211A\u211D\u2124");
            Check("accents go on the special letter", FancyFonts.Write("\u00E1", script) == char.ConvertFromUtf32(0x1D4EA) + "\u0301" && FancyFonts.Write("\u00E1", wide) == "\u00E1");
            Check("letters without a special form stay", FancyFonts.Write("\u00FE\u00F0 \u266A!", script) == "\u00FE\u00F0 \u266A!");
            Check("line breaks and hard spaces aren't letters", FancyFonts.Convert("a\\Nb\\hc", "Fancy Wide") == "\uFF41\\N\uFF42\\h\uFF43");
            Check("the font changes in the middle and back", FancyFonts.Convert("a{\\fnFancy Wide}a{\\fnRoboto}a{\\b1\\fnFancy Wide\\i1}a{\\r}a", "Arial") == "a{\\fnRoboto}\uFF41{\\fnRoboto}a{\\b1\\fnRoboto\\i1}\uFF41{\\r}a");
            Check("fine letters stay thin, and bold comes back after them", FancyFonts.Convert("a{\\fnFancy Outline}b{\\k20}c{\\fnRoboto}d", "Roboto", true) == "a{\\fnRoboto\\b0}" + FancyFonts.Write("b", outline) + "{\\k20\\b0}" + FancyFonts.Write("c", outline) + "{\\fnRoboto\\b1}d", FancyFonts.Convert("a{\\fnFancy Outline}b{\\k20}c{\\fnRoboto}d", "Roboto", true));
            Check("also when the style has them", FancyFonts.Convert("a{\\b1}b", "Fancy Outline", true) == "{\\b0}" + FancyFonts.Write("a", outline) + "{\\b1\\b0}" + FancyFonts.Write("b", outline));
            Check("and text that isn't bold stays that way", FancyFonts.Convert("a{\\fnFancy Outline}b{\\fnRoboto}c", "Roboto", false) == "a{\\fnRoboto}" + FancyFonts.Write("b", outline) + "{\\fnRoboto}c");
            foreach (KaraokeMode mode in new[] { KaraokeMode.None, KaraokeMode.Highlight, KaraokeMode.CurrentWord })
            {
                SubDoc bold = SubDoc.CreateNew();
                RichLine words = RichLine.Parse("one two three", bold.FindStyle("Pink glow"), 3000);
                words.Karaoke = mode;
                words.Slice(4, 7)[0].Font = "Fancy Dark bubbles";
                bold.Lines[0].Style = "Pink glow";
                bold.Lines[0].Text = words.ToAss(bold.FindStyle("Pink glow"), 3000);
                List<YTSubConverter.Shared.Section> parts = YouTubeConverter.Preview(YouTubeConverter.Prepare(bold, bold.Lines)).Lines.SelectMany(l => l.Sections).Where(x => x.Text.Trim('\u200B', ' ').Length > 1).ToList();
                string dark = FancyFonts.Write("two", FancyFonts.Find("Fancy Dark bubbles"));
                Check("only the fine word loses its bold, " + mode, parts.Any(x => x.Text.Contains(dark)) && parts.All(x => x.Bold != x.Text.Contains(dark)), string.Join(" | ", parts.Select(x => x.Text + ":" + x.Bold)));
            }
            Check("normal text isn't touched", FancyFonts.Convert("{\\fnArial}a\\Nb", "Roboto") == "{\\fnArial}a\\Nb" && FancyFonts.Find("Script") == null);

            SubDoc doc = SubDoc.CreateNew();
            doc.FindStyle("Yellow").Font = "Fancy Gothic";
            doc.Lines[0].Style = "Yellow";
            doc.Lines[0].Text = "Whole style";
            Check("a style can have such a font", System.Net.WebUtility.HtmlDecode(Ours(doc)).Contains(FancyFonts.Write("Whole", FancyFonts.Find("Fancy Gothic"))) && doc.FindStyle("Yellow").Font == "Fancy Gothic");
            Check("plain subtitles get the letters too", doc.ToSrt().Contains(FancyFonts.Write("Whole style", FancyFonts.Find("Fancy Gothic"))));
        }

        /// <summary>A dash in front shows that another person starts talking.</summary>
        /// <summary>A tone that stands for a voice.</summary>
        static short[] Tone(double seconds, double loud, double high) { return Enumerable.Range(0, (int)(seconds * VoiceSound.Rate)).Select(i => (short)(Math.Sin(i * 2 * Math.PI * high / VoiceSound.Rate) * loud * 32767)).ToArray(); }
        static double Loudness(float[] x, double from, double to) { double s = 0; int a = (int)(from * VoiceSound.Rate), b = (int)(to * VoiceSound.Rate); for (int i = a; i < b; i++) s += x[i] * x[i]; return Math.Sqrt(s / (b - a)); }

        static void Voiceover(string dir)
        {
            // A new recording takes the place of what was there.
            VoiceTakes v = new VoiceTakes();
            v.Add(new VoiceTake { Start = 1000, Sound = Tone(4, 0.3, 300) });
            v.Add(new VoiceTake { Start = 2000, Sound = Tone(1, 0.6, 500) });
            Check("voice: a new recording cuts the old one in two", v.All.Count == 3 && v.All[0].Start == 1000 && Math.Abs(v.All[0].End - 2000) < 0.1 && v.All[1].Start == 2000 && Math.Abs(v.All[2].Start - 3000) < 0.1 && Math.Abs(v.All[2].End - 5000) < 0.1, string.Join(" ", v.All.Select(t => t.Start + "-" + t.End)));
            v.Add(new VoiceTake { Start = 900, Sound = Tone(1.05, 0.2, 300) });
            Check("voice: a tiny rest is thrown away", v.All.Count == 3 && v.All[0].Start == 900, string.Join(" ", v.All.Select(t => t.Start + "-" + t.End)));
            v.Add(new VoiceTake { Start = 0, Sound = Tone(10, 0.2, 300) });
            Check("voice: a long one covers all others", v.All.Count == 1 && v.All[0].Start == 0);
            v.Add(new VoiceTake { Start = 20000, Sound = new short[0] });
            Check("voice: nothing is no recording", v.All.Count == 1);

            // Kept in a folder.
            string folder = Path.Combine(dir, "voice-kept");
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            v = new VoiceTakes();
            v.Add(new VoiceTake { Start = 1234.5, Sound = Tone(1, 0.3, 300) }); v.Add(new VoiceTake { Start = 8000, Sound = Tone(0.5, 0.3, 400) });
            v.Save(folder); v.Save(folder);
            VoiceTakes again = VoiceTakes.Load(folder);
            Check("voice: it is all there the next time", again.All.Count == 2 && again.All[0].Start == 1234.5 && again.All[0].Sound.SequenceEqual(v.All[0].Sound) && again.All[1].Sound.SequenceEqual(v.All[1].Sound));
            v.All.RemoveAt(0); v.Save(folder);
            Check("voice: a deleted one is gone from the folder", VoiceTakes.Load(folder).All.Count == 1 && Directory.GetFiles(folder).Length == 2, Directory.GetFiles(folder).Length.ToString());
            v.All.Clear(); v.Save(folder);
            Check("voice: nothing left, no folder", !Directory.Exists(folder) && VoiceTakes.Load(folder).All.Count == 0);

            // In the right place, and without a click.
            v = new VoiceTakes();
            v.Add(new VoiceTake { Start = 1000, Sound = Tone(1, 0.5, 400) });
            float[] all = new float[VoiceSound.Rate * 3], parts = new float[VoiceSound.Rate * 3];
            v.Mix(all, 0, false);
            Check("voice: it is where it was said", Loudness(all, 0, 0.999) == 0 && Loudness(all, 1.05, 1.95) > 0.3 && Loudness(all, 2.001, 3) == 0);
            for (int at = 0; at < parts.Length; at += 960) { float[] p = new float[960]; v.Mix(p, at, false); p.CopyTo(parts, at); }
            Check("voice: piece by piece is the same as in one go", all.SequenceEqual(parts));

            // Quiet and loud microphones sound alike afterwards, and pauses get quieter.
            Random dice = new Random(3);
            Func<double, double, short[]> speech = (loud, hiss) => Enumerable.Range(0, VoiceSound.Rate * 6).Select(i => { double t = i / (double)VoiceSound.Rate; bool talks = t % 1.5 < 0.8; return (short)(32767 * ((talks ? loud * Math.Sin(t * 2 * Math.PI * 210) * (0.7 + 0.3 * Math.Sin(t * 19)) : 0) + hiss * (dice.NextDouble() * 2 - 1) + 0.05 * loud * Math.Sin(t * 2 * Math.PI * 22))); }).ToArray();
            Func<short[], double, double, double> level = (x, a, b) => Loudness(x.Select(q => q / 32768f).ToArray(), a, b);
            short[] quiet = VoiceSound.Clean(speech(0.02, 0.0006)), strong = VoiceSound.Clean(speech(0.6, 0.004));
            double one = level(quiet, 1.6, 2.2), two = level(strong, 1.6, 2.2);
            Check("voice: a quiet and a loud microphone end up alike", one > 0.07 && two > 0.07 && Math.Abs(20 * Math.Log10(one / two)) < 2.5, one.ToString("0.000") + " " + two.ToString("0.000"));
            Check("voice: pauses are much quieter", level(quiet, 2.62, 2.95) < one * 0.05, level(quiet, 2.62, 2.95).ToString("0.0000"));
            Check("voice: nothing is cut off at the top", VoiceSound.Peak(strong) < 0.98 && VoiceSound.Peak(quiet) < 0.98, VoiceSound.Peak(strong).ToString("0.00"));
            Check("voice: silence stays silence", VoiceSound.Peak(VoiceSound.Clean(new short[VoiceSound.Rate * 2])) == 0);

            // The sound of the video goes down while somebody talks, and comes back.
            short[] music = Tone(6, 0.3, 700);
            byte[] both = new byte[music.Length * 4];
            for (int i = 0; i < music.Length; i++) for (int c = 0; c < 2; c++) { both[i * 4 + c * 2] = (byte)music[i]; both[i * 4 + c * 2 + 1] = (byte)(music[i] >> 8); }
            v = new VoiceTakes();
            v.Add(new VoiceTake { Start = 2000, Sound = new short[VoiceSound.Rate * 2] });
            foreach (VideoSound kind in new[] { VideoSound.Off, VideoSound.Quieter, VideoSound.Normal })
            {
                MemoryStream to = new MemoryStream();
                VoiceSound.Join(new MemoryStream(both), to, v, false, kind, music.Length, null);
                byte[] r = to.ToArray();
                float[] left = Enumerable.Range(0, music.Length).Select(i => BitConverter.ToInt16(r, i * 4) / 32768f).ToArray();
                double before = Loudness(left, 0.2, 1.5), during = Loudness(left, 2.5, 3.8), after = Loudness(left, 5.2, 5.9);
                Check("voice: the video is " + kind, r.Length == both.Length && (kind == VideoSound.Off ? before + during + after == 0 : kind == VideoSound.Normal ? Math.Abs(before - during) < 0.002 && Math.Abs(before - 0.212) < 0.01 : during < before * 0.2 && during > before * 0.1 && after > before * 0.95), before.ToString("0.000") + " " + during.ToString("0.000") + " " + after.ToString("0.000"));
            }
            VoiceTake cut = new VoiceTake { Start = 500, Sound = Tone(3, 0.3, 300) };
            string wav = Path.Combine(dir, "voice.wav");
            VoiceSound.Write(wav, cut.Sound);
            Check("voice: a sound file is read back the same", VoiceSound.Read(wav).SequenceEqual(cut.Sound));

            // A whole video, with and without ffmpeg on this PC.
            string ffmpeg = SpeechTools.FindOnPath("ffmpeg.exe");
            if (ffmpeg == null) return;
            string video = Path.Combine(dir, "voice in.mp4");
            using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ffmpeg, "-y -v error -f lavfi -i testsrc=size=320x180:rate=30:duration=6 -f lavfi -i sine=frequency=700:duration=6 -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac \"" + video + "\"") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit();
            v = new VoiceTakes();
            v.Add(new VoiceTake { Start = 2000, Sound = Tone(2, 0.5, 300) });
            string path = Environment.GetEnvironmentVariable("PATH");
            foreach (bool with in new[] { true, false })
            {
                if (!with) { if (!File.Exists(SpeechTools.Python) || typeof(SpeechJob).Assembly.GetManifestResourceStream("speech_helper.py") == null) break; Environment.SetEnvironmentVariable("PATH", string.Join(";", path.Split(';').Where(x => x.Length > 0 && !File.Exists(Path.Combine(x.Trim('"'), "ffmpeg.exe"))))); }
                string name = with ? "voice: with ffmpeg, " : "voice: without ffmpeg, ", to = Path.Combine(dir, with ? "voice out.mp4" : "voice out 2.mp4");
                if (File.Exists(to)) File.Delete(to);
                try { new SpeechJob().SaveVoice(video, v, false, VideoSound.Quieter, 6000, true, to); }
                catch (Exception ex) { Check(name + "the video is saved", false, ex.Message); continue; }
                finally { Environment.SetEnvironmentVariable("PATH", path); }
                string back = Path.Combine(dir, "voice back.wav"), ask = "-y -v error -i \"" + to + "\" -ac 1 -ar 48000 \"" + back + "\"";
                using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ffmpeg, ask) { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit();
                float[] heard = VoiceSound.Read(back).Select(q => q / 32768f).ToArray();
                Func<double, double, double, double> has = (a, b, high) => { double c = 0, d = 0; int k = (int)(a * 48000), e = (int)(b * 48000); for (int i = k; i < e; i++) { c += heard[i] * Math.Cos(i * 2 * Math.PI * high / 48000); d += heard[i] * Math.Sin(i * 2 * Math.PI * high / 48000); } return 2 * Math.Sqrt(c * c + d * d) / (e - k); };
                Check(name + "the video is saved", heard.Length > 5.9 * 48000 && heard.Length < 6.2 * 48000, (heard.Length / 48000.0).ToString("0.00"));
                Check(name + "the voice is in it at the right time", has(2.2, 3.8, 300) > 0.4 && has(0.5, 1.7, 300) < 0.01 && has(4.3, 5.6, 300) < 0.01, has(2.2, 3.8, 300).ToString("0.000") + " " + has(0.5, 1.7, 300).ToString("0.000"));
                Check(name + "the video goes down under the voice", has(2.5, 3.8, 700) < has(0.5, 1.5, 700) * 0.25, has(2.5, 3.8, 700).ToString("0.000") + " " + has(0.5, 1.5, 700).ToString("0.000"));
                int pictures = 0;
                using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ffprobe", "-v error -count_packets -select_streams v -show_entries stream=nb_read_packets -of csv=p=0 \"" + to + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) { int.TryParse(p.StandardOutput.ReadToEnd().Trim().Trim(','), out pictures); p.WaitForExit(); }
                Check(name + "all pictures are still there", pictures == 180, pictures.ToString());
            }
        }

        static void Dashes()
        {
            SubStyle st = SubStyle.Presets()[0];
            RichLine r = RichLine.Parse("{\\c&H0000FF&}Hello, {\\c&HFFFFFF&}fishes", st, 3000);
            r.Karaoke = KaraokeMode.Highlight;
            r.Words = new List<WordTime> { new WordTime(12, 60), new WordTime(70, 120) };
            string before = r.ToAss(st, 3000);
            r.SetDash(true, 3000);
            Check("a dash goes in front", r.Plain == "- Hello, fishes" && r.Runs[0].T == "- Hello, " && r.Runs[0].Text == Color.FromRgb(255, 0, 0), r.Plain);
            Check("the words keep their times", Show(r.Words) == "0-12 12-60 70-120", Show(r.Words));
            RichLine again = RichLine.Parse(r.ToAss(st, 3000), st, 3000);
            Check("it stays editable", !again.Advanced && again.Karaoke == KaraokeMode.Highlight && again.Plain == "- Hello, fishes");
            r.SetDash(true, 3000);
            Check("never two dashes", r.Plain == "- Hello, fishes");
            r.SetDash(false, 3000);
            Check("and away again", r.ToAss(st, 3000) == before, r.ToAss(st, 3000));
            foreach (string s in new[] { "- talking", "-talking", "\u2013 talking", "\u2014talking", " - talking" }) Check("is a dash: " + s, RichLine.HasDash(s));
            foreach (string s in new[] { "talking", "well - maybe", "-", "", "- " }) Check("is no dash: \"" + s + "\"", !RichLine.HasDash(s));
            Check("a dash where another person starts", RichLine.NewPerson(new[] { 0, 0, 1, 1, 0, 2, 2 }).SequenceEqual(new[] { true, false, true, false, true, true, false }));
            Check("unknown people don't count", RichLine.NewPerson(new[] { -1, 0, -1, 0, 1 }).SequenceEqual(new[] { false, true, false, false, true }));

            Func<string, double, int, SpokenSegment> say = (text, start, who) =>
            {
                SpokenSegment s = new SpokenSegment { Start = start, Text = text, Timed = true, Who = who };
                foreach (Match m in RichLine.WordMatches(text)) { s.Words.Add(new SpokenWord { Text = m.Value, Start = start, End = start + 250, Space = true, Who = who }); start += 300; }
                s.End = start;
                return s;
            };
            List<SpokenSegment> talk = new List<SpokenSegment> { say("Hello, fishes", 500, 0), say("talking", 1150, 1), say("Yes, you are", 1500, 0) };
            List<SpokenLine> one = SpeechJob.MakeLines(talk, 42, 250, false), rows = SpeechJob.MakeLines(talk, 42, 1000, true);
            Check("without colors there is one subtitle at a time", one.Count == 3 && one.Zip(one.Skip(1), (a, b) => a.End <= b.Start).All(x => x) && one.Select(l => l.Who).SequenceEqual(new[] { 0, 1, 0 }), string.Join(" ", one.Select(l => l.Start + "-" + l.End)));
            Check("with colors they can be on screen together", rows.Count == 3 && rows[0].End > rows[1].Start);
        }

        static void SpokenLines()
        {
            Func<string, double, SpokenSegment> say = (text, start) =>
            {
                SpokenSegment s = new SpokenSegment { Start = start, Text = text, Timed = true };
                double at = start;
                foreach (Match m in RichLine.WordMatches(text))
                {
                    s.Words.Add(new SpokenWord { Text = m.Value, Start = at, End = at + 280, Space = true });
                    at += m.Value.EndsWith(".") ? 900 : m.Value.EndsWith(",") ? 500 : 300;
                }
                s.End = at;
                return s;
            };
            List<SpokenSegment> speech = new List<SpokenSegment>
            {
                say("And so, my fellow Americans, ask not what your country can do for you. Ask what you can do for your country.", 500),
                say("Hello everyone and welcome back to another video about subtitles.", 9000)
            };
            foreach (int max in new[] { 24, 42, 84 })
            {
                List<SpokenLine> l = SpeechJob.MakeLines(speech, max);
                string all = string.Join(" / ", l.Select(x => x.Text.Replace("\n", " + ")));
                Check("lines of up to " + max + ": every word is there once", string.Join(" ", l.Select(x => x.Text.Replace('\n', ' '))) == speech[0].Text + " " + speech[1].Text, all);
                Check("lines of up to " + max + ": none too long", l.All(x => x.Text.Length <= max), all);
                Check("lines of up to " + max + ": in order, no overlap", l.Zip(l.Skip(1), (a, b) => a.End <= b.Start).All(x => x) && l.All(x => x.End - x.Start >= 300));
                Check("lines of up to " + max + ": a time per word, inside the line", l.All(x => x.Words.Count == RichLine.WordMatches(x.Text).Count && x.Words[0].Start >= 0 && x.Words.Last().End * 10 <= x.End - x.Start + 10));
                Check("lines of up to " + max + ": no lonely words", l.All(x => x.Words.Count > 1), all);
                double[] real = speech.SelectMany(x => x.Words).Select(x => x.Start).ToArray();
                double[] got = l.SelectMany(x => x.Words.Select(w => x.Start + w.Start * 10.0)).ToArray();
                Check("lines of up to " + max + ": words stay where they were said", real.Zip(got, (a, b) => Math.Abs(a - b)).Max() <= 10);
                Console.WriteLine(max + ": " + all);
            }
            foreach (string s in new[] { "[Music]", "(applause)", "\u266A \u266A", "*sighs*", "..." }) Check("not speech: " + s, SpeechJob.IsNoise(s));
            foreach (string s in new[] { "Hello", "(yes) I do", "[laughs] okay", "\u266A la la la \u266A" }) Check("speech: " + s, !SpeechJob.IsNoise(s));
        }
    }
}
