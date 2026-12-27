using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace YTColorSubtitles
{
    /// <summary>Opens the real main window off-screen, uses its real controls and checks the results.</summary>
    public static partial class UiTests
    {
        static int passed, failed;
        static MainWindow w;
        static string outDir;

        static void Check(string name, bool ok, string detail = "")
        {
            if (ok) passed++; else { failed++; Console.WriteLine("FAIL  " + name + "  " + detail); }
        }

        /// <summary>The messages that Windows would have shown.</summary>
        static readonly List<string> told = new List<string>();

        static T C<T>(string name) where T : class { return (T)((FrameworkElement)w.Content).FindName(name); }
        static object Field(string name) { return typeof(MainWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w); }
        static SubDoc Doc { get { return (SubDoc)Field("_doc"); } }
        static SubLine Line { get { return (SubLine)C<ListView>("List").SelectedItem; } }
        static readonly HashSet<string> texts = new HashSet<string>();
        static void Call(string name, params object[] args) { typeof(MainWindow).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).Invoke(w, args); }

        /// <summary>The switch next to the colors, like it is at the first start. The monkey clicks on it too.</summary>
        static void FreshColors()
        {
            AppSettings.Set("colorall", "1"); AppSettings.Set("colorsame", "0");
            typeof(MainWindow).GetField("_colorPerson", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, true);
            typeof(MainWindow).GetField("_colorSame", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, false);
        }

        /// <summary>The subtitles a picked color goes to.</summary>
        static object Goal() { return typeof(MainWindow).GetMethod("WhereColorGoes", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(w, null); }

        static void Wait(int ms)
        {
            DispatcherFrame f = new DispatcherFrame();
            DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += delegate { t.Stop(); f.Continue = false; };
            t.Start();
            Dispatcher.PushFrame(f);
        }

        /// <summary>
        /// This window is outside the screen, but Windows moves its lists back onto it. There they would be in the way of whoever
        /// works on this PC, who could even click in them. So they can't be seen or clicked.
        /// </summary>
        static void Unseen(Popup p)
        {
            p.PopupAnimation = PopupAnimation.None;
            p.StaysOpen = true;
            p.Opened += delegate
            {
                DependencyObject top = p.Child;
                while (VisualTreeHelper.GetParent(top) != null) top = VisualTreeHelper.GetParent(top);
                UIElement root = top as UIElement;
                if (root != null) { root.Opacity = 0; root.IsHitTestVisible = false; }
            };
        }

        static void Click(string name)
        {
            ButtonBase b = C<ButtonBase>(name);
            if (!b.IsEnabled) throw new Exception(name + " is disabled");
            ToggleButton t = b as ToggleButton;
            if (t != null) t.IsChecked = t.IsChecked != true;
            b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        static double ShotScale = 1.25;
        /// <summary>For a trailer in 4K the pictures need more detail.</summary>
        static readonly bool Film4K = Environment.GetEnvironmentVariable("FILM_4K") == "1";
        /// <summary>The big pictures lie outside of what .NET counts, so without this they fill the whole memory.</summary>
        static void Tidy(int i) { if (Film4K && i % 4 == 0) { GC.Collect(); GC.WaitForPendingFinalizers(); } }
        static void Shot(string name, FrameworkElement el = null)
        {
            Wait(250);
            el = el ?? (FrameworkElement)w.Content;
            RenderTargetBitmap b = new RenderTargetBitmap((int)Math.Ceiling(el.ActualWidth * ShotScale), (int)Math.Ceiling(el.ActualHeight * ShotScale), 96 * ShotScale, 96 * ShotScale, PixelFormats.Pbgra32);
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext dc = v.RenderOpen())
            {
                Window around = Window.GetWindow(el);
                dc.DrawRectangle(around != null && Surface.Now.Clear ? around.Background : Ui.Brush(Ui.Bg), null, new Rect(0, 0, el.ActualWidth, el.ActualHeight));
                dc.DrawRectangle(new VisualBrush(el) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(VisualTreeHelper.GetOffset(el).X, VisualTreeHelper.GetOffset(el).Y, el.ActualWidth, el.ActualHeight) }, null, new Rect(0, 0, el.ActualWidth, el.ActualHeight));
            }
            b.Render(v);
            PngBitmapEncoder e = new PngBitmapEncoder();
            e.Frames.Add(BitmapFrame.Create(b));
            using (Stream s = File.Create(Path.Combine(outDir, name + ".png"))) e.Save(s);
        }

        static void Type(string text)
        {
            RichTextBox r = C<RichTextBox>("Rich");
            r.SelectAll();
            r.Selection.Text = text;
        }

        static void SelectText(string word)
        {
            RichTextBox r = C<RichTextBox>("Rich");
            for (TextPointer p = r.Document.ContentStart; p != null; p = p.GetNextContextPosition(LogicalDirection.Forward))
            {
                if (p.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.Text) continue;
                int i = p.GetTextInRun(LogicalDirection.Forward).IndexOf(word);
                if (i >= 0) { r.Selection.Select(p.GetPositionAtOffset(i), p.GetPositionAtOffset(i + word.Length)); return; }
            }
            throw new Exception("not found: " + word);
        }

        /// <summary>The text of every caption the preview would draw right now.</summary>
        static string Shown()
        {
            PreviewView v = C<PreviewView>("Preview");
            var buckets = (Dictionary<long, List<YTSubConverter.Shared.Line>>)typeof(PreviewView).GetField("_buckets", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(v);
            DateTime now = YTSubConverter.Shared.Formats.SubtitleDocument.TimeBase.AddMilliseconds(v.Time);
            return string.Join("|", buckets.Values.SelectMany(x => x).Distinct().Where(l => l.Start <= now && now < l.End).Select(l => l.Text.Replace("\u200B", "")));
        }

        static void Swatch(int i) { ((Panel)C<FrameworkElement>("Palette")).Children[i].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

        [STAThread]
        public static int Main(string[] args)
        {
            Program.EnableEmbeddedConverter();
            return args.Length > 1 && args[1] == "crash" ? Doomed(args[0]) : Run(args);
        }

        static int Run(string[] args)
        {
            outDir = args[0];
            // The tests have settings of their own.
            AppSettings.FileName = Path.Combine(outDir, "settings.txt");
            // The tests read the texts, so they are in English everywhere.
            Lang.Use("en");
            if (Environment.GetEnvironmentVariable("COLLECT_TEXTS") != null) Lang.Seen = (t, found) => { if (!found) lock (texts) texts.Add(t); };
            // A folder of its own, because the real app can be busy at the same time.
            SpeechJob.WorkFolder = Path.Combine(outDir, "work");
            if (Directory.Exists(SpeechJob.WorkFolder)) Directory.Delete(SpeechJob.WorkFolder, true);
            Badges.FileName = Path.Combine(outDir, "badges.txt");
            if (File.Exists(Badges.FileName)) File.Delete(Badges.FileName);
            Corner.Instead = (a, b) => told.Add(a + " " + b);
            Backdrop.OtherFile = Path.Combine(Path.GetDirectoryName(outDir), "media", "desktop.png");
            Voices.FileName = Path.Combine(outDir, "voices.json"); File.Delete(Voices.FileName); Voices.ReadAgain();
            SpeechJob.VoicesFolder = Path.Combine(outDir, "voices");
            TubePlayer.Folder = Path.Combine(outDir, "webview");
            Log.FileName = Path.Combine(outDir, "log.txt"); File.Delete(Log.FileName);
            // The tests never look at the real page on GitHub.
            Home.Owner = "";
            Updates.Folder = Path.Combine(outDir, "updates"); Updates.SourceFile = Path.Combine(outDir, "update-source.txt");
            if (Directory.Exists(Updates.Folder)) Directory.Delete(Updates.Folder, true);
            SpeechWindow.Settings = Path.Combine(outDir, "speech.txt");
            File.Delete(SpeechWindow.Settings);
            Rescue.Folder = Path.Combine(outDir, "rescue");
            BrowserLink.Folder = Path.Combine(outDir, "browser"); BrowserLink.KeyRoot = @"Software\ColorSubs tests\"; MainWindow.Browse = page => opened.Add(page); MainWindow.InFirefox = file => opened.Add("firefox " + file);
            ProjectInfo.Folder = Path.Combine(outDir, "projects"); MainWindow.VoiceRoot = Path.Combine(outDir, "voiceover");
            // No test ever listens to the real microphone of this PC.
            MicIn.Fake = i => 0;
            if (Directory.Exists(Rescue.Folder)) Directory.Delete(Rescue.Folder, true);
            VideoMemory.FileName = Path.Combine(outDir, "videos.txt");
            File.Delete(VideoMemory.FileName);
            MediaCopy.Folder = Path.Combine(outDir, "playable");
            if (Directory.Exists(MediaCopy.Folder)) Directory.Delete(MediaCopy.Folder, true);
            SoundReader.Folder = Path.Combine(outDir, "waves");
            if (Directory.Exists(SoundReader.Folder)) Directory.Delete(SoundReader.Folder, true);
            Presets.FileName = Path.Combine(outDir, "presets.json");
            File.Delete(Presets.FileName);
            Presets.ReadAgain();
            Names.FileName = Path.Combine(outDir, "names.json"); File.Delete(Names.FileName); Names.ReadAgain();
            MyWords.FileName = Path.Combine(outDir, "words.lex"); File.Delete(MyWords.FileName); MyWords.ReadAgain();
            File.Delete(AppSettings.FileName);
            // They were written for the look with the glow. The one of a fresh installation has a test of its own.
            AppSettings.Set("surface", "Normal"); AppSettings.Set("background", "#222224"); AppSettings.Set("accent", "#DB3129");
            AppSettings.Set("language", "en");
            Application app = Program.CreateApplication();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.DispatcherUnhandledException += (o, e) => { Console.WriteLine("UNHANDLED " + e.Exception); failed++; e.Handled = true; };
            w = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
            w.Show();
            foreach (string p in new[] { "NotesPopup", "ExportPopup", "SoundsPopup", "CrewPopup" }) Unseen(C<Popup>(p));
            Wait(500);
            try { if (args.Length > 1 && args[1] == "studio") Studio(); else if (args.Length > 1 && args[1] == "settings") Settings(); else if (args.Length > 1 && args[1] == "sight") SightFor(); else if (args.Length > 1 && args[1] == "readme") typeof(UiTests).GetMethod("Readme", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { args }); else if (args.Length > 1 && args[1] == "page") AroundTheVideo(); else if (args.Length > 1 && args[1] == "github") { OnGitHub(); PictureOfTheApp(); } else if (args.Length > 1 && args[1] == "follow") { if (args.Length > 2) { w.LoadVideo(args[2]); Wait(2000); } FollowSomebody(); TubeLinks(null); } else if (args.Length > 1 && args[1] == "fix") { FixTimes(); OneColorForAll(); } else if (args.Length > 1 && args[1] == "dark") RealFile(args[2]); else if (args.Length > 1 && args[1] == "trailer") TrailerPictures(args[2]); else if (args.Length > 1 && args[1] == "features") FeaturePictures(args[2]); else if (args.Length > 1 && args[1] == "opening") OpeningPictures(args[2]); else if (args.Length > 1 && args[1] == "burst") BurstPictures(args[2]); else if (args.Length > 1 && args[1] == "voice") Voiceover(); else if (args.Length > 1 && args[1] == "browser") StraightToYouTube(); else if (args.Length > 1 && args[1] == "film") typeof(UiTests).GetMethod("Film").Invoke(null, new object[] { args }); else if (args.Length > 1 && args[1] == "switch") { Monkey(2, 500); Switching(args[2]); } else if (args.Length > 1 && args[1] == "lang") Languages(args[2]); else if (args.Length > 1 && args[1] == "begin") Beginning(); else if (args.Length > 1 && args[1] == "pictures") NewsPictures(args[2]); else if (args.Length > 1 && args[1] == "bugs") Bugs(); else if (args.Length > 1 && args[1] == "type") TypeWords(); else if (args.Length > 1 && args[1] == "colors") OneColorForAll(); else if (args.Length > 1 && args[1] == "quick") QuickChanges(args[2]); else if (args.Length > 1 && args[1] == "pick") PickWords(); else if (args.Length > 1 && args[1] == "badges") BadgeShelf(); else if (args.Length > 1 && args[1] == "folder") WholeFolder(args[2]); else if (args.Length > 1 && args[1] == "magic") MagicButton(args.Skip(2).ToArray()); else if (args.Length > 1 && args[1] == "tube") TubeLinks(args.Length > 2 ? args[2] : null); else if (args.Length > 1 && args[1] == "people") People(Path.Combine(Path.GetDirectoryName(outDir), "speechtest", "people.wav"), new List<SpokenSegment> { new SpokenSegment { Start = 0, End = 2000, Text = "Hello" } }); else if (args.Length > 1 && args[1] == "monkey") Monkey(int.Parse(args[2]), int.Parse(args[3])); else if (args.Length > 1 && args[1] == "looks") { Surfaces(); Themes(); GlowSettings(); PresetGallery(); } else if (args.Length > 1 && args[1] == "three") { UnsureWords(); TwoLanguages(); MiniVideo(); Tracks(Path.Combine(Path.GetDirectoryName(outDir), "media", "tracks")); } else if (args.Length > 1 && args[1] == "two") { UpdateMessage(); WhoIsThis(); Staying(); NamesSpellingSides(); ManyTranslations(); } else if (args.Length > 1 && args[1] == "song") { SafetyCopies(); SongButton(); if (args.Length > 2) RealSong(args[2]); } else if (args.Length > 1 && args[1] == "last") { FixTimes(); BigLetters(); NamesSpellingSides(); Tutorial(); PresetGallery(); FindReplace(); } else if (args.Length > 1 && args[1] == "tour") { Tutorial(); PresetGallery(); GlowSettings(); } else if (args.Length > 1 && args[1] == "timeline") { BetterTimeline(); SoundWaves(); ScreenSizes(); } else if (args.Length > 1 && args[1] == "sizes") ScreenSizes(); else if (args.Length > 1 && args[1] == "sounds") SoundList(); else if (args.Length > 1 && args[1] == "find") { PresetGallery(); FindReplace(); MyPresets(); FixTimes(); } else if (args.Length > 1 && args[1] == "kinds") Kinds(Path.Combine(Path.GetDirectoryName(outDir), "media", "in")); else if (args.Length > 1 && args[1] == "glow") { Themes(); GlowSettings(); } else if (args.Length > 1 && args[1] == "fancy") Fancy(); else if (args.Length > 1 && args[1] == "new") { SoundWaves(); PresetGallery(); Translating(); } else Steps(args); }
            catch (Exception ex) { failed++; Console.WriteLine("CRASH " + ex); }
            if (texts.Count > 0) File.WriteAllLines(Environment.GetEnvironmentVariable("COLLECT_TEXTS"), texts.OrderBy(t => t, StringComparer.Ordinal).Select(t => t.Replace("\r", "").Replace("\n", "\\n")), new System.Text.UTF8Encoding(false));
            // The words of the tests must not stay in Windows, where the real app would find them.
            Call("ForgetWords");
            Console.WriteLine("passed " + passed + ", failed " + failed);
            return failed == 0 ? 0 : 1;
        }

        /// <summary>What would have been opened in the browser or in the Explorer.</summary>
        static readonly List<string> opened = new List<string>();

        /// <summary>"Straight to YouTube": the subtitles wait in a folder, and the extension in the browser may take them out of there, and nothing else.</summary>
        static void StraightToYouTube()
        {
            if (Directory.Exists(BrowserLink.Folder)) Directory.Delete(BrowserLink.Folder, true);
            opened.Clear();
            Func<string, string, SubDoc> film = (text, language) => { SubDoc d = SubDoc.CreateNew(); d.Lines.Clear(); d.Add(0, 2000, "Default", @"{\c&H3B3BFF&}" + text); d.Language = language; return d; };
            Call("LoadDoc", film("Straight to the video", "is"), null, "My film", null);
            List<string> asked = new List<string>();
            Action<string, string> press = (title, button) => Answer(title, x => { asked.Add(title); x.UpdateLayout(); Shot("60" + asked.Count + "-browser", (FrameworkElement)x.Content); PressIn(x, button); });

            // The first time: it explains the extension, and says how to get it.
            Check("it isn't switched on by itself", !BrowserLink.IsOn && !BrowserLink.Met);
            press("This needs the ColorSubs extension", "Firefox"); press("Put it into Firefox", "Open Firefox"); press("Your subtitles are waiting in your browser", "Open YouTube Studio");
            Click("ExportBtn"); Click("SendYouTubeBtn"); Wait(300);
            Check("it explains the extension, how to get it, and what comes next", asked.Count == 3, string.Join(" | ", asked));
            string xpi = Path.Combine(BrowserLink.Folder, "ColorSubs for Firefox.xpi");
            Check("it opens the extension in Firefox, and then YouTube Studio", opened.Count == 2 && opened[0] == "firefox " + xpi && File.Exists(xpi) && opened[1] == "https://studio.youtube.com/", string.Join(" | ", opened));
            string inFox = "", chrome = MainWindow.UnpackExtension(), inChrome = File.ReadAllText(Path.Combine(chrome, "manifest.json"));
            using (System.IO.Compression.ZipArchive z = System.IO.Compression.ZipFile.OpenRead(xpi))
            {
                using (StreamReader m = new StreamReader(z.GetEntry("manifest.json").Open())) inFox = m.ReadToEnd();
                // Firefox forgets an extension that Mozilla hasn't signed.
                Check("the one for Firefox is signed by Mozilla", z.GetEntry("META-INF/mozilla.rsa") != null && z.GetEntry("META-INF/cose.sig") != null, string.Join(" ", z.Entries.Select(e => e.FullName)));
                Func<string, string> version = m => Regex.Match(m, "\"version\": *\"([^\"]+)\"").Groups[1].Value;
                Check("and as new as the one for Chrome", version(inFox).Length > 0 && version(inFox) == version(inChrome), version(inFox) + " " + version(inChrome));
                foreach (System.IO.Compression.ZipArchiveEntry e in z.Entries.Where(e => e.FullName.EndsWith(".js")))
                    using (StreamReader m = new StreamReader(e.Open())) Check("the same code in both: " + e.Name, m.ReadToEnd() == File.ReadAllText(Path.Combine(chrome, e.FullName)));
            }
            Check("every browser gets its own extension", inFox.Contains(BrowserLink.FirefoxId) && !inFox.Contains("service_worker") && inChrome.Contains("service_worker") && !inChrome.Contains("gecko") && File.Exists(Path.Combine(chrome, "_locales", "is", "messages.json")));
            byte[] hash = System.Security.Cryptography.SHA256.Create().ComputeHash(Convert.FromBase64String(Regex.Match(inChrome, "\"key\": \"([^\"]+)\"").Groups[1].Value));
            Check("the app lets in exactly this extension", string.Concat(hash.Take(16).SelectMany(b => new[] { (char)('a' + (b >> 4)), (char)('a' + (b & 15)) })) == BrowserLink.ChromeId);
            string foxNote = File.ReadAllText(Path.Combine(BrowserLink.Folder, "firefox.json")), chromeNote = File.ReadAllText(Path.Combine(BrowserLink.Folder, "chrome.json"));
            Check("the browsers know where the app is, and who may ask it", BrowserLink.IsOn && foxNote.Contains("\"allowed_extensions\":[\"" + BrowserLink.FirefoxId + "\"]") && chromeNote.Contains("\"allowed_origins\":[\"chrome-extension://" + BrowserLink.ChromeId + "/\"]") && chromeNote.Contains(Path.GetFileName(Setup.Self)), foxNote + chromeNote);
            List<Parcel> list = BrowserLink.List();
            Check("the subtitles wait with their name and language", list.Count == 1 && list[0].Name == "My film" && list[0].Language == "is" && list[0].Size > 100);
            string id = list[0].Id, file = Path.Combine(BrowserLink.Folder, "waiting", id + ".ytt");
            Check("with their colors", File.ReadAllText(file).Contains("Straight to the video") && File.ReadAllText(file).Contains("#FF3B3B"), File.ReadAllText(file));

            // The browser's side of the talk. Everything it could ask for that isn't its business gets no answer.
            string secret = Path.Combine(BrowserLink.Folder, "secret.ytt"); File.WriteAllText(secret, "private");
            Func<object[], List<IDictionary<string, object>>> talk = ask =>
            {
                System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                MemoryStream i = new MemoryStream(), o = new MemoryStream();
                foreach (object a in ask) { byte[] b = a is string ? System.Text.Encoding.UTF8.GetBytes((string)a) : System.Text.Encoding.UTF8.GetBytes(js.Serialize(a)); i.Write(BitConverter.GetBytes(b.Length), 0, 4); i.Write(b, 0, b.Length); }
                i.Position = 0;
                BrowserLink.Talk(i, o, 50);
                byte[] all = o.ToArray();
                List<IDictionary<string, object>> said = new List<IDictionary<string, object>>();
                for (int at = 0; at < all.Length; ) { int n = BitConverter.ToInt32(all, at); said.Add((IDictionary<string, object>)js.DeserializeObject(System.Text.Encoding.UTF8.GetString(all, at + 4, n))); at += 4 + n; }
                return said;
            };
            List<IDictionary<string, object>> r = talk(new object[] { new { @do = "hello", version = "1.1.0" }, "not json at all", "[1,2]", new { @do = "read", id = "..\\secret" }, new { @do = "read", id = Path.ChangeExtension(secret, null) }, new { @do = "drop", id = "..\\secret" }, new { @do = "format c" }, new { @do = "read", id } });
            Check("it says hello and what waits", r.Count > 2 && (string)r[0]["app"] == "ColorSubs" && ((object[])r[1]["files"]).Length == 1 && (string)((IDictionary<string, object>)((object[])r[1]["files"])[0])["name"] == "My film");
            Check("other files stay private", r.Count(m => m.ContainsKey("gone")) == 2 && File.Exists(secret) && !r.Any(m => m.ContainsKey("data") && (string)m["id"] != id));
            Check("the file arrives as it is", r.Any(m => m.ContainsKey("data")) && Convert.FromBase64String((string)r.First(m => m.ContainsKey("data"))["data"]).SequenceEqual(File.ReadAllBytes(file)));
            Check("now the app knows the extension", BrowserLink.Met);

            // Somebody with a new browser can set it up again, and a PC without Firefox says so.
            asked.Clear(); opened.Clear();
            press("Your subtitles are waiting in your browser", "Set up the extension"); press("This needs the ColorSubs extension", "Chrome or Edge"); Answer("Put it into Chrome or Edge", x => { asked.Add(x.Title); press("Your subtitles are waiting in your browser", "Done"); PressIn(x, "Show the folder"); });
            Click("SendYouTubeBtn"); Wait(300);
            Check("the extension can be set up again", asked.Count == 4 && opened.Count == 1 && opened[0] == chrome, string.Join(" | ", asked.Concat(opened)));
            Action<string> fox = MainWindow.InFirefox; MainWindow.InFirefox = f => { throw new System.ComponentModel.Win32Exception(2); };
            asked.Clear(); opened.Clear();
            press("Your subtitles are waiting in your browser", "Set up the extension"); press("This needs the ColorSubs extension", "Firefox"); press("Put it into Firefox", "Open Firefox"); press("Firefox isn't on this PC", "OK");
            Click("SendYouTubeBtn"); Wait(300);
            Check("no Firefox is no crash", asked.Count == 4 && opened.Count == 0, string.Join(" | ", asked.Concat(opened)));
            MainWindow.InFirefox = fox;

            // The second time it goes right away, and a new version takes the place of the old one.
            asked.Clear(); opened.Clear();
            Call("LoadDoc", film("The second version", "is"), null, "My film", null);
            press("Your subtitles are waiting in your browser", "Done");
            Click("SendYouTubeBtn"); Wait(200);
            list = BrowserLink.List();
            Check("only one question, and nothing opens by itself", asked.Count == 1 && opened.Count == 0, string.Join(" | ", asked.Concat(opened)));
            Check("the new version is the one that waits", list.Count == 1 && list[0].Id != id && File.ReadAllText(Path.Combine(BrowserLink.Folder, "waiting", list[0].Id + ".ytt")).Contains("The second version"));
            string big = Path.Combine(outDir, "big.ytt"); File.WriteAllText(big, "<timedtext>" + new string('\u00f0', 700000) + "</timedtext>");
            string bigId = BrowserLink.Put("My film", "he", big);
            r = talk(new object[] { new { @do = "read", id = bigId }, new { @do = "done", id = bigId } });
            byte[] back = r.Where(m => m.ContainsKey("data")).OrderBy(m => (int)m["part"]).SelectMany(m => Convert.FromBase64String((string)m["data"])).ToArray();
            Check("a big file goes over in parts", r.Count == 3 && (int)r[0]["parts"] == 3 && back.SequenceEqual(File.ReadAllBytes(big)), r.Count + " " + back.Length);
            Check("what is done is gone, and the rest stays", BrowserLink.List().Count == 1 && BrowserLink.List()[0].Language == "is");

            // Many languages with one click.
            if (Translator.HasModel)
            {
                Call("LoadDoc", film("Where is the milk?", "en"), null, "My film", null);
                foreach (Parcel p in BrowserLink.List()) BrowserLink.Drop(p.Id);
                string many = Path.Combine(outDir, "send many"), start = null; bool choice = true;
                if (Directory.Exists(many)) Directory.Delete(many, true);
                Click("ExportBtn"); C<CheckBox>("SendAllCheck").IsChecked = true; C<CheckBox>("SendAllCheck").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Shot("605-export", (FrameworkElement)C<Popup>("ExportPopup").Child);
                Answer("Translate to all languages", x =>
                {
                    choice = Inside<CheckBox>(x).First(c => (c.Content as string ?? "").StartsWith("Files for YouTube")).IsVisible;
                    PressIn(x, "None");
                    foreach (string l in new[] { "Spanish", "German" }) { CheckBox c = Inside<CheckBox>(x).First(b => b.Content as string == l); c.IsChecked = true; c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
                    Inside<TextBox>(x).First(b => b.IsVisible).Text = many;
                    start = Inside<Button>(x).Select(b => b.Content as string).First(c => c.StartsWith("Translate"));
                    Answer("Your subtitles are waiting in your browser", y => PressIn(y, "Done"), 300);
                    PressIn(x, start);
                });
                Click("SendYouTubeBtn"); Wait(300);
                list = BrowserLink.List();
                Check("all languages wait together, with the one it was written in", string.Join(" ", list.Select(p => p.Language).OrderBy(l => l)) == "de en es" && list.All(p => p.Name == "My film") && !choice, string.Join(" ", list.Select(p => p.Language)));
                Check("each one in its own words", File.ReadAllText(Path.Combine(BrowserLink.Folder, "waiting", list.First(p => p.Language == "es").Id + ".ytt")).ToLower().Contains("leche"));
                AppSettings.Set("sendall", "0"); AppSettings.Set("languagesoff", "");
                foreach (Parcel p in BrowserLink.List()) BrowserLink.Drop(p.Id);
                BrowserLink.Put("My film", "is", big);
            }
            // While the browser listens, new subtitles show up by themselves.
            using (System.IO.Pipes.AnonymousPipeServerStream ask = new System.IO.Pipes.AnonymousPipeServerStream(), hear = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.In))
            using (System.IO.Pipes.AnonymousPipeClientStream i = new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.In, ask.ClientSafePipeHandle), o = new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.Out, hear.ClientSafePipeHandle))
            {
                System.Threading.Tasks.Task run = System.Threading.Tasks.Task.Factory.StartNew(() => BrowserLink.Talk(i, o, 50));
                Func<string> next = () => { byte[] h = new byte[4]; hear.Read(h, 0, 4); byte[] b = new byte[BitConverter.ToInt32(h, 0)]; for (int at = 0; at < b.Length; ) at += hear.Read(b, at, b.Length - at); return System.Text.Encoding.UTF8.GetString(b); };
                byte[] hello = System.Text.Encoding.UTF8.GetBytes("{\"do\":\"hello\"}");
                ask.Write(BitConverter.GetBytes(hello.Length), 0, 4); ask.Write(hello, 0, hello.Length);
                next(); next();
                System.Threading.Tasks.Task<string> live = System.Threading.Tasks.Task.Factory.StartNew(next);
                BrowserLink.Put("Another film", "de", big);
                Check("new subtitles show up by themselves", live.Wait(5000) && live.Result.Contains("Another film") && live.Result.Contains("My film"));
                ask.Close();
                Check("it ends when the browser closes", run.Wait(5000));
            }

            // Which page, and who is calling.
            Check("a film with a link opens its own page", MainWindow.StudioPage("dQw4w9WgXcQ") == "https://studio.youtube.com/video/dQw4w9WgXcQ/translations" && MainWindow.StudioPage(null) == "https://studio.youtube.com/");
            Check("it knows when the browser calls", BrowserLink.IsCall(new[] { "chrome-extension://" + BrowserLink.ChromeId + "/", "--parent-window=0" }) && BrowserLink.IsCall(new[] { @"C:\x\firefox.json", BrowserLink.FirefoxId }) && !BrowserLink.IsCall(new[] { @"C:\my film.ass" }) && !BrowserLink.IsCall(new string[0]) && !BrowserLink.IsCall(new[] { "chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/" }));
            BrowserLink.Set(false);
            Check("it can be switched off again", !BrowserLink.IsOn && !File.Exists(Path.Combine(BrowserLink.Folder, "firefox.json")));
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(BrowserLink.KeyRoot.TrimEnd('\\'), false);
            Directory.Delete(BrowserLink.Folder, true);
        }

        static void Steps(string[] args)
        {
            Check("starts with one line and no unsaved mark", Doc.Lines.Count == 1 && !w.Title.StartsWith("\u2022"), w.Title);
            Check("format picker shows Advanced Sub Station Alpha", (string)C<ComboBox>("FormatBox").SelectedItem == "Advanced Sub Station Alpha");
            Check("preview shows the first line", C<PreviewView>("Preview").BlockCount > 0);
            Shot("1-start");

            // Color one word.
            Type("Make this word pop");
            Check("typing updates the line", Line.Text == "Make this word pop", Line.Text);
            SelectText("word");
            Swatch(1);
            Check("one word is yellow", Line.Text == @"Make this {\c&H00E6FF&}word{\c&HFFFFFF&} pop", Line.Text);
            Check("selection is kept after coloring", C<RichTextBox>("Rich").Selection.Text == "word", C<RichTextBox>("Rich").Selection.Text);
            Click("BoldBtn");
            Check("the same word is bold", Line.Text.Contains(@"\b1") && Line.Text.Contains(@"\b0"), Line.Text);
            Call("SetEdgeColor", Color.FromRgb(255, 0, 0), Goal());
            Check("edge color switches the outline on", Line.StyleObject.Edge == EdgeType.Glow && Line.Text.Contains(@"\4c&H0000FF&"), Line.Style + " " + Line.Text);
            string before = Line.Text;

            // Type inside the colored word: color and edge must stick.
            RichTextBox rich = C<RichTextBox>("Rich");
            rich.CaretPosition = rich.Selection.End.GetPositionAtOffset(-2);
            rich.CaretPosition.InsertTextInRun("XX");
            RichLine typed = RichLine.Parse(Line.Text, Line.StyleObject, Line.Duration);
            RunFmt x = typed.Runs.FirstOrDefault(r => r.T.Contains("XX"));
            Check("typing inside a word keeps its color and edge", x != null && x.Text == Ui.Hex("#FFE600") && x.Edge == Color.FromRgb(255, 0, 0) && x.B == true, Line.Text);
            Wait(1300);
            w.Undo();
            Check("undo brings back the text", Line.Text == before, Line.Text);
            w.Redo();
            Check("redo repeats it", Line.Text.Contains("XX"), Line.Text);
            w.Undo();

            // A real Enter key splits the paragraph and must become a line break, with formatting kept on both halves.
            SelectText("word");
            rich.CaretPosition = rich.Selection.Start.GetPositionAtOffset(2);
            // The Enter command itself needs keyboard focus, which an off-screen window can't have. This is the split it performs.
            rich.CaretPosition.InsertParagraphBreak();
            Check("Enter makes a line break", Line.Text.Contains("wo\\Nrd"), Line.Text);
            typed = RichLine.Parse(Line.Text, Line.StyleObject, Line.Duration);
            Check("both halves keep the edge color", typed.Runs.Count(r => r.Edge == Color.FromRgb(255, 0, 0)) >= 1 && typed.Runs.Where(r => r.T.Contains("rd")).All(r => r.Edge != null || r.T.Contains(" ")), Line.Text);
            Wait(1300);
            w.Undo();

            // Rainbow and effects on new lines.
            Call("AddLine", 3000.0);
            Check("a new line follows the first", Doc.Lines.Count == 2 && Line.Start == 3000 && Line.End == 5000, Line.StartText + " " + Line.EndText);
            Type("Rainbow subtitles!");
            rich.Selection.Select(rich.Document.ContentStart, rich.Document.ContentStart);
            Click("RainbowBtn");
            Check("rainbow colors every letter", Regex.Matches(Line.Text, @"\\c&H").Count == 17, Line.Text);

            Call("AddLine", 5000.0);
            Type("Neon glow on YouTube");
            C<ComboBox>("StyleBox").SelectedIndex = 3;
            Check("style box changes the style", Line.Style == "Pink glow", Line.Style);
            Check("switching style drops old edge codes", !Line.Text.Contains("\\"), Line.Text);

            Call("AddLine", 7000.0);
            Type("Sing along with me now");
            C<ComboBox>("StyleBox").SelectedIndex = 4;
            C<ComboBox>("KaraokeBox").SelectedIndex = 2;
            Check("karaoke adds a time per word", Regex.Matches(Line.Text, @"\\k\d+").Count == 5, Line.Text);
            C<TextBox>("DurBox").Text = "4";
            C<TextBox>("DurBox").RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
            int total = Regex.Matches(Line.Text, @"\\k(\d+)").Cast<Match>().Sum(m => int.Parse(m.Groups[1].Value));
            Check("karaoke timing follows the new length", Line.Duration == 4000 && total == 320, Line.Text);
            Shot("2-karaoke");

            Call("AddLine", 11000.0);
            Type("Everything at once");
            C<ComboBox>("KaraokeBox").SelectedIndex = 0;
            Click("FadeCheck"); Click("ShakeCheck"); Click("ChromaCheck"); Click("ShiftCheck");
            Check("effect boxes add their codes", Line.Text.Contains(@"\fad(200,200)") && Line.Text.Contains(@"\ytshake(14)") && Line.Text.Contains(@"\ytchroma") && Line.Text.Contains(@"\t(\c"), Line.Text);
            Click("ShakeCheck"); Click("ChromaCheck"); Click("ShiftCheck"); Click("FadeCheck");
            Check("switching them off removes the codes", !Line.Text.Contains("\\"), Line.Text);

            foreach (int i in new[] { 1, 2, 3, 4 })
            {
                C<ComboBox>("EdgeBox").SelectedIndex = i;
                EdgeType want = new[] { EdgeType.None, EdgeType.Glow, EdgeType.Soft, EdgeType.Hard, EdgeType.Bevel }[i];
                Check("edge picker " + want, Line.StyleObject.Edge == want, Line.Style);
            }
            Check("trying edges leaves no unused styles", Doc.Styles.Count(s => s.Name.Contains(" + ")) == Doc.Lines.Select(l => l.Style).Where(s => s.Contains(" + ")).Distinct().Count(), string.Join("; ", Doc.Styles.Select(s => s.Name)));
            Click("BoxCheck");
            Check("box can be switched on", Line.StyleObject.HasBox && Line.StyleObject.Edge == EdgeType.Bevel, Line.Style);
            Call("SetAlign", 8);
            Check("position grid", Line.Text.Contains(@"\an8"), Line.Text);

            // Dragging on the video.
            Wait(300);
            Check("drag can start", (bool)typeof(MainWindow).GetMethod("StartDrag", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(w, null));
            Call("DragTo", new Vector(0.2, 0.3));
            Check("drag writes a position", Line.Text.Contains(@"\pos(896,230.4)"), Line.Text);
            typeof(MainWindow).GetField("_dragOrigin", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, null);
            Call("Commit", new object[] { null });

            // Several lines at once.
            C<ListView>("List").SelectAll();
            Swatch(10);
            Check("a color applies to all selected lines", Doc.Lines.All(l => RichLine.Parse(l.Text, l.StyleObject, l.Duration).Runs.All(r => (r.Text ?? l.StyleObject.Primary) == Ui.Hex("#5CFF5C"))));
            Wait(100);
            w.Undo();
            C<ListView>("List").SelectedIndex = 1;

            // Fonts made of special letters.
            C<ListView>("List").SelectedIndex = 2;
            string plainFont = Line.Text;
            ComboBox fonts = C<ComboBox>("FontBox");
            Check("seven YouTube fonts, three headings and all the special ones", fonts.Items.Count == 10 + FancyFonts.All.Length, fonts.Items.Count.ToString());
            Console.WriteLine("  " + FancyFonts.All.Length + " special fonts");
            fonts.SelectedItem = fonts.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == "Fancy Script");
            Check("the text stays normal in the file", Util.StripTags(Line.Text) == "Neon glow on YouTube" && Line.Text.Contains("\\fnFancy Script"), Line.Text);
            Check("the box shows the font", (string)((ComboBoxItem)fonts.SelectedItem).Tag == "Fancy Script");
            string special = FancyFonts.Write("Neon glow on YouTube", FancyFonts.Find("Fancy Script"));
            w.Seek(Line.Start + 500);
            for (int i = 0; i < 100 && !Shown().Contains(special); i++) Wait(20);
            Check("the video shows the special letters", Shown().Contains(special), Shown());
            Shot("21-font-script");
            SelectText("glow");
            C<RichTextBox>("Rich").Selection.Text = "shine";
            Check("typing goes on in the same font", Util.StripTags(Line.Text) == "Neon shine on YouTube" && RichLine.Parse(Line.Text, Line.StyleObject, Line.Duration).Runs.All(r => r.Font == "Fancy Script"), Line.Text);
            SelectText("shine");
            fonts.SelectedItem = fonts.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == "Fancy Bubbles");
            Check("one word can have its own font", RichLine.Parse(Line.Text, Line.StyleObject, Line.Duration).Runs.Count == 3, Line.Text);
            Unseen((Popup)fonts.Template.FindName("PART_Popup", fonts));
            fonts.IsDropDownOpen = true;
            Wait(300);
            Shot("22-font-list", (FrameworkElement)((Popup)fonts.Template.FindName("PART_Popup", fonts)).Child);
            fonts.IsDropDownOpen = false;
            for (int i = 0; i < 6 && Line.Text != plainFont; i++) w.Undo();
            Check("undo brings the normal font back", Line.Text == plainFont, Line.Text);
            // One picture with all of them.
            FrameworkElement hint = (FrameworkElement)((Border)C<FrameworkElement>("NoVideo")).Child;
            hint.Visibility = Visibility.Hidden;
            for (int page = 0; page * 11 < FancyFonts.All.Length; page++)
            {
                Line.Style = "Default";
                Line.Text = "{\\an5\\fs58}" + string.Join("\\N", FancyFonts.All.Skip(page * 11).Take(11).Select(f => "{\\fnRoboto}" + f.Label + ":  {\\fn" + f.Name + "}The quick brown Fox 123"));
                Call("Commit", new object[] { null });
                w.Seek(Line.Start + 500);
                Wait(500);
                Shot("25-fonts-" + page, (FrameworkElement)C<FrameworkElement>("Preview").Parent);
            }
            while (Line.Text != plainFont) { w.Undo(); C<ListView>("List").SelectedIndex = 2; }
            hint.Visibility = Visibility.Visible;
            C<ListView>("List").SelectedIndex = 2;

            // Music notes.
            C<ListView>("List").SelectedIndex = 3;
            string sung = Line.Text;
            // The same event a real click sends: from the text, or from a row in the list.
            Action<bool> inText = on =>
            {
                C<ListView>("List").ScrollIntoView(Line); C<ListView>("List").UpdateLayout();
                UIElement from = on ? C<UIElement>("Rich") : (UIElement)C<ListView>("List").ItemContainerGenerator.ContainerFromItem(Line);
                from.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, Environment.TickCount, null, from) { RoutedEvent = System.Windows.Input.Keyboard.GotKeyboardFocusEvent });
                if ((bool)Field("_inText") != on) Check("the app notices where the click was", false, on ? "text" : "list");
            };
            Action<int> note = i => ((Panel)C<FrameworkElement>("NoteGrid")).Children[i].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Func<string> says = () => C<TextBlock>("NotesHint").Text + " / " + C<Button>("AroundBtn").Content;
            RichTextBox box = C<RichTextBox>("Rich");
            Check("four notes to choose from", ((Panel)C<FrameworkElement>("NoteGrid")).Children.Count == 4);

            // Several subtitles selected in the list.
            string[] all = Doc.Lines.Select(l => l.Text).ToArray();
            C<ListView>("List").SelectAll();
            inText(false);
            Click("NotesBtn");
            Wait(300);
            Check("the window says where the notes go", says() == "On 5 selected subtitles / Take the notes away", says());
            Shot("18-notes", (FrameworkElement)C<Popup>("NotesPopup").Child);
            note(1);
            Check("a note goes on every selected subtitle", Doc.Lines.All(l => Util.StripTags(l.Text).StartsWith("\u266B ") && Util.StripTags(l.Text).EndsWith(" \u266B")), string.Join(" | ", Doc.Lines.Select(l => Util.StripTags(l.Text))));
            Check("all of them stay selected", C<ListView>("List").SelectedItems.Count == 5);
            Check("karaoke and colors stay", Regex.Matches(Doc.Lines[3].Text, @"\\k\d+").Count == 7 && Doc.Lines[0].Text.Contains("\\c&H00E6FF&") && Doc.Lines.All(l => !RichLine.Parse(l.Text, l.StyleObject, l.Duration).Advanced));
            int slow = 0;
            while (slow < 4000 && !Shown().Contains("\u266B")) { Wait(20); slow += 20; }
            Console.WriteLine("notes on the video after " + slow + " ms: " + Shown());
            Check("the video shows the notes soon", slow < 1000, slow + " ms");
            Shot("19-notes-line");
            note(0);
            Check("another note replaces it", Doc.Lines.All(l => Util.StripTags(l.Text).StartsWith("\u266A ") && Util.StripTags(l.Text).EndsWith(" \u266A") && !l.Text.Contains("\u266B")));
            string songFile = Path.Combine(outDir, "notes.ytt");
            Check("the notes reach the YouTube file", w.ExportTo(songFile) && File.ReadAllText(songFile).Contains("\u266A"));
            note(0);
            Check("the same note again takes it away", Doc.Lines.Select(l => l.Text).SequenceEqual(all), string.Join(" | ", Doc.Lines.Select(l => l.Text)));
            note(2);
            Click("AroundBtn");
            Check("so does the button", Doc.Lines.Select(l => l.Text).SequenceEqual(all));
            note(3);
            w.Undo();
            Check("one undo for all lines", Doc.Lines.Select(l => l.Text).SequenceEqual(all));

            // One subtitle picked in the list.
            C<ListView>("List").SelectedIndex = 3;
            inText(false);
            note(1);
            Check("one selected subtitle works too", Util.StripTags(Line.Text) == "\u266B Sing along with me now \u266B" && Doc.Lines.Count(l => l.Text.Contains("\u266B")) == 1, Line.Text);
            note(1);
            Check("and back", Line.Text == sung, Line.Text);

            // Words selected in the text.
            inText(true);
            SelectText("along with");
            Call("ShowNotePlace");
            Check("it says that words are selected", says() == "Around the selected words / Take the notes away", says());
            note(1);
            Check("a note goes around the words", Util.StripTags(Line.Text) == "Sing \u266B along with \u266B me now", Line.Text);
            note(2);
            Check("which can be replaced", Util.StripTags(Line.Text) == "Sing \u266C along with \u266C me now", Line.Text);
            SelectText("along with");
            note(2);
            Check("and taken away, without selecting the notes", Line.Text == sung, Line.Text);

            // Only a cursor.
            SelectText("along");
            box.Selection.Select(box.Selection.End, box.Selection.End);
            Call("ShowNotePlace");
            Check("it says that it is the cursor", says() == "At the cursor / \u266A Around the line \u266A", says());
            note(1); note(2);
            Check("notes go where the cursor is", Util.StripTags(Line.Text) == "Sing along\u266B\u266C with me now", Line.Text);
            w.Undo(); w.Undo();
            Check("undo takes the notes away", Line.Text == sung, Line.Text);
            Click("AroundBtn");
            Check("and around the line from there", Util.StripTags(Line.Text) == "\u266A Sing along with me now \u266A", Line.Text);
            Click("AroundBtn");
            Check("and off again", Line.Text == sung, Line.Text);
            C<Popup>("NotesPopup").IsOpen = false;
            inText(false);
            C<ListView>("List").SelectedIndex = 1;

            // Code lines.
            Click("CodeBtn");
            C<TextBox>("Code").Text = @"{\t(0,500,\fs60)}Custom codes";
            Check("codes can be typed", Line.Text == @"{\t(0,500,\fs60)}Custom codes", Line.Text);
            C<ListView>("List").SelectedIndex = 0;
            C<ListView>("List").SelectedIndex = 1;
            Check("custom codes are protected from the buttons", !C<FrameworkElement>("EffectPanel").IsEnabled && C<TextBlock>("CodeNote").IsVisible);
            int waited = 0;
            while (waited < 3000 && !Shown().Contains("Custom codes")) { Wait(20); waited += 20; }
            Check("the preview catches up with new text", waited < 1000, waited + " ms, shows: " + Shown());
            Console.WriteLine("preview refresh took about " + waited + " ms");
            string custom = Line.Text;
            Swatch(3);
            Check("buttons don't rewrite custom codes", Line.Text == custom, Line.Text);
            Shot("3-codes");
            w.Undo();
            Click("CodeBtn");

            // Save, reopen, export.
            string ass = Path.Combine(outDir, "test.ass"), ytt = Path.Combine(outDir, "test.ytt");
            typeof(MainWindow).GetField("_path", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, ass);
            Call("SaveAss");
            Check("saving clears the unsaved mark", File.Exists(ass) && !w.Title.StartsWith("\u2022"), w.Title);
            string text = Doc.ToAss();
            w.OpenAny(ass);
            Check("the saved file opens the same", Doc.ToAss() == text);
            Check("export writes a YouTube file", w.ExportTo(ytt));
            string xml = File.ReadAllText(ytt);
            Check("the YouTube file has the colors", xml.Contains("<timedtext format=\"3\">") && xml.Contains("fc=\"#FFE600\"") && xml.Contains("et=\"3\""), xml.Substring(0, 200));
            w.OpenAny(ytt);
            Check("the YouTube file opens again", Doc.Lines.Count > 3);
            w.OpenAny(ass);

            // The list under the Export button, and SRT files.
            string plainSrt = Path.Combine(outDir, "plain.srt"), colorSrt = Path.Combine(outDir, "colors.srt");
            Click("ExportBtn");
            Wait(400);
            FrameworkElement choices = (FrameworkElement)C<Popup>("ExportPopup").Child;
            Check("Export opens a list", C<Popup>("ExportPopup").IsOpen && C<Button>("ExportSrtBtn").IsVisible);
            // This window is outside the screen, where Windows moves the list. So the rule for its place is checked instead.
            Point place = C<Popup>("ExportPopup").CustomPopupPlacementCallback(new Size(330, 150), new Size(110, 31), new Point())[0].Point;
            Check("right below the button, and inside the window", place == new Point(-220, 31), place.ToString());
            Check("without colors at first", C<CheckBox>("SrtColorsCheck").IsChecked == false);
            Shot("53-export", choices);
            Check("export writes an SRT file", w.ExportSrtTo(plainSrt));
            string srtText = File.ReadAllText(plainSrt);
            Check("with the text and times only", srtText.Contains("Make this word pop") && srtText.Contains("00:00:03,000 --> 00:00:05,000") && !srtText.Contains("<") && !srtText.Contains("{"), srtText);
            Click("SrtColorsCheck");
            Check("the choice is remembered", AppSettings.SrtColors);
            Check("SRT with colors", w.ExportSrtTo(colorSrt) && File.ReadAllText(colorSrt).Contains("Make this <font color=\"#ffe600\">word</font> pop"), File.ReadAllText(colorSrt));
            C<Popup>("ExportPopup").IsOpen = false;
            Click("ExportBtn");
            Check("the list shows the choice", C<CheckBox>("SrtColorsCheck").IsChecked == true);
            Click("SrtColorsCheck");
            C<Popup>("ExportPopup").IsOpen = false;
            Check("and it can be switched off again", !AppSettings.SrtColors);
            w.OpenAny(colorSrt);
            Check("the SRT file opens again", Doc.Lines.Count == 5 && Doc.Lines[0].Text.Contains("{\\c&H00E6FF&}word"), Doc.Lines[0].Text);
            w.OpenAny(ass);
            Check("exporting never changes the subtitles", Doc.ToAss() == text);

            // Style editor.
            StyleWindow sw = new StyleWindow(Doc, "Pink glow") { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
            sw.Show();
            Wait(300);
            Shot("4-styles", (FrameworkElement)sw.Content);
            SubStyle pink = sw.Result.First(s => s.Name == "Pink glow");
            pink.Name = "Speaker 1"; pink.Primary = Ui.Hex("#00FFAA");
            sw.Close();
            w.ApplyStyles(sw.Result, sw.OriginalNames);
            Check("renaming a style updates its lines", Doc.Lines.Any(l => l.Style == "Speaker 1") && Doc.Lines.All(l => l.Style != "Pink glow"));
            w.Undo();

            // Video.
            if (args.Length > 1)
            {
                w.LoadVideo(args[1]);
                for (int i = 0; i < 50 && !(bool)Field("_hasVideo"); i++) Wait(100);
                Check("video opens", (bool)Field("_hasVideo") && (double)Field("_videoLength") > 11000, Field("_videoLength").ToString());
                C<ListView>("List").SelectedIndex = 2;
                w.Seek(5000);
                Wait(600);
                Click("PlayBtn");
                Wait(1500);
                double at = (double)Field("_pos");
                Click("PlayBtn");
                Check("video plays in real time", at > 5900 && at < 7000, at.ToString());
                Click("PlayLineBtn");
                Wait(3000);
                Check("play line stops at its end", !(bool)Field("_playing") && Math.Abs((double)Field("_pos") - (Line.End - 1)) < 60, Field("_pos").ToString());
                foreach (KeyValuePair<double, string> s in new Dictionary<double, string> { { 1500, "5-video-word" }, { 4000, "6-video-rainbow" }, { 6000, "7-video-neon" }, { 9000, "8-video-karaoke" } })
                {
                    C<ListView>("List").SelectedIndex = Doc.Lines.ToList().FindIndex(l => l.Start <= s.Key && s.Key < l.End);
                    w.Seek(s.Key);
                    Wait(500);
                    Shot(s.Value);
                }
            }

            C<ListView>("List").SelectAll();
            Call("DeleteLines");
            Check("all lines can be deleted", Doc.Lines.Count == 0 && C<FrameworkElement>("MagicHint").IsVisible && !C<FrameworkElement>("Editor").IsEnabled);
            Shot("9-empty");
            w.Undo();
            Check("deleting can be undone", Doc.Lines.Count == 5);
            Settings();
            Themes();
            SoundWaves();
            PresetGallery();
            Fancy();
            GlowSettings();
            FindReplace();
            MyPresets();
            FixTimes();
            ScreenSizes();
            SoundList();
            BetterTimeline();
            Tutorial();
            NamesSpellingSides();
            BigLetters();
            SafetyCopies();
            SongButton();
            UpdateMessage();
            ManyTranslations();
            WhoIsThis();
            Staying();
            UnsureWords();
            TwoLanguages();
            Voiceover();
            StraightToYouTube();
            AroundTheVideo();
            FollowSomebody();
            OnGitHub();
            PictureOfTheApp();
            MiniVideo();
            Tracks(Path.Combine(Path.GetDirectoryName(outDir), "media", "tracks"));
            TubeLinks(null);
            MagicButton(null);
            PickWords();
            BadgeShelf();
            OneColorForAll();
            SightFor();
            TypeWords();
            Bugs();
            Beginning();
            Studio();
            Languages(null);
            Surfaces();
            for (int i = 1; i <= 2; i++) Monkey(i, 500);
            // It can end in full screen, where there is no toolbar.
            w.FullScreen(false, false);
            string kinds = Path.Combine(Path.GetDirectoryName(outDir), "media", "in");
            if (Directory.Exists(kinds)) { Switching(kinds); Kinds(kinds); }
            if (args.Length > 2) { Translating(); Speech(args[2]); }
        }

        static Color Res(string key) { return ((SolidColorBrush)Application.Current.Resources[key]).Color; }

        /// <summary>The colors of the app: every theme must be readable, and changing must work in the open window.</summary>
        static TimelineView Line2 { get { return C<TimelineView>("Timeline"); } }

        static double WaitForSound()
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (Field("_reading") != null && sw.ElapsedMilliseconds < 60000) Wait(20);
            return sw.ElapsedMilliseconds;
        }

        /// <summary>The first moment that is clearly louder than silence.</summary>
        static double Onset(SoundWave s)
        {
            double peak, loud;
            for (double t = 0; t < s.Count * 5; t += 5) { s.Read(t, t + 5, out peak, out loud); if (peak > 0.25) return t; }
            return -1;
        }

        static void SoundWaves()
        {
            string dir = Path.Combine(Path.GetDirectoryName(outDir), "speechtest"), speech = Path.Combine(dir, "speech.mp4");
            string kept = Doc.ToAss();
            w.LoadVideo(speech);
            Console.WriteLine("  sound read in " + WaitForSound() + " ms");
            SoundWave s = Line2.Sound;
            Check("the sound is on the timeline", s != null && C<RowDefinition>("TimelineRow").Height.Value == TimelineView.High + OverviewView.Size);
            for (int i = 0; i < 100 && (double)Field("_videoLength") <= 0; i++) Wait(50);
            Check("it is as long as the sound", s.Count * 5 > 20000 && s.Count * 5 < (double)Field("_videoLength") + 100, s.Count * 5 + " / " + Field("_videoLength"));
            double[] words = File.ReadAllLines(Path.Combine(dir, "speech.tsv")).Select(l => double.Parse(l.Split('\t')[0], Util.Inv)).OrderBy(x => x).ToArray();
            double peak, loud, first = Onset(s);
            int heard = 0;
            foreach (double t in words) { s.Read(t, t + 200, out peak, out loud); if (peak > 0.25) heard++; }
            Check("every word can be seen", heard == words.Length, heard + " of " + words.Length);
            Check("at the right moment", Math.Abs(first - words[0]) < 80, first + " / " + words[0]);
            // Every zoom shows the same highest point.
            s.Read(0, s.Count * 5, out peak, out loud);
            double most = 0;
            for (int i = 0; i < s.Count; i++) { double p, l; s.Read(i * 5, i * 5 + 5, out p, out l); most = Math.Max(most, p); }
            Check("zooming out keeps the loudest point", Math.Abs(most - peak) < 0.001 && peak > 0.9, most + " / " + peak);

            // Subtitles under the voice.
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            for (int i = 0; i + 6 <= words.Length; i += 6) d.Add((long)words[i] / 10 * 10, (long)words[Math.Min(words.Length - 1, i + 5)] / 10 * 10 + 400, "Default", "Words number " + i);
            Call("LoadDoc", d, null, null, null);
            CrewPreset.Apply(d, d.Lines.Where((l, i) => i % 3 == 0), CrewPreset.People[0], null);
            CrewPreset.Apply(d, d.Lines.Where((l, i) => i % 3 == 1), CrewPreset.People[3], null);
            C<ListView>("List").SelectedIndex = 1;
            Call("LoadEditor");
            Call("Commit", new object[] { null });
            Shot("60-sound");
            MethodInfo hit = typeof(TimelineView).GetMethod("Hit", BindingFlags.NonPublic | BindingFlags.Instance), xOf = typeof(TimelineView).GetMethod("X", BindingFlags.NonPublic | BindingFlags.Instance);
            Point middle = new Point((double)xOf.Invoke(Line2, new object[] { (double)d.Lines[1].Start + 300 }), 0);
            Check("the subtitles are below the sound", hit.Invoke(Line2, new object[] { new Point(middle.X, 125), 0 }) == d.Lines[1] && hit.Invoke(Line2, new object[] { new Point(middle.X, 40), 0 }) == null);

            // The sound of this one starts 1.5 seconds later.
            w.LoadVideo(Path.Combine(dir, "late.mp4"));
            WaitForSound();
            Check("sound that starts late is drawn late", Math.Abs(Onset(Line2.Sound) - first - 1500) < 30, Onset(Line2.Sound).ToString());
            w.LoadVideo(Path.Combine(dir, "silent.mp4"));
            WaitForSound();
            Check("without sound the timeline stays low", Line2.Sound == null && C<RowDefinition>("TimelineRow").Height.Value == TimelineView.Low + OverviewView.Size);
            w.LoadVideo(speech);
            double again = WaitForSound();
            Check("the second time it is there at once", Line2.Sound != null && Line2.Sound.Count == s.Count && again < 400 && Directory.GetFiles(SoundReader.Folder, "*.wave").Length >= 3, again + " ms, " + Directory.GetFiles(SoundReader.Folder).Length);

            // On a PC without ffmpeg.
            string path = Environment.GetEnvironmentVariable("PATH");
            Environment.SetEnvironmentVariable("PATH", string.Join(";", path.Split(';').Where(p => p.Length > 0 && !File.Exists(Path.Combine(p.Trim('"'), "ffmpeg.exe")))));
            Directory.Delete(SoundReader.Folder, true);
            SoundWave other = new SoundReader().Read(Path.Combine(dir, "late.mp4"), null);
            Check("it works without ffmpeg too", other != null && Math.Abs(Onset(other) - first - 1500) < 40, other == null ? "nothing" : Onset(other).ToString());
            Environment.SetEnvironmentVariable("PATH", path);

            AppSettings.ShowSound = false;
            w.LoadVideo(speech);
            Wait(300);
            Check("it can be switched off", Line2.Sound == null && Field("_reading") == null);
            AppSettings.ShowSound = true;

            // A two hour video with many subtitles must still move smoothly.
            Random dice = new Random(5);
            byte[] a = new byte[2 * 3600 * 200], b = new byte[a.Length];
            for (int i = 0; i < a.Length; i++) { a[i] = (byte)(dice.Next(40, 200)); b[i] = (byte)(a[i] / 2); }
            SubDoc many = SubDoc.CreateNew();
            many.Lines.Clear();
            for (int i = 0; i < 1500; i++) many.Add(i * 4500, i * 4500 + 3500, "Default", "Subtitle number " + i);
            Call("LoadDoc", many, null, null, null);
            Stopwatch make = Stopwatch.StartNew();
            Line2.Sound = new SoundWave(a, b, a.Length);
            Console.WriteLine("  two hours prepared in " + make.ElapsedMilliseconds + " ms");
            foreach (double scale in new[] { 0.0002, 0.005, 0.08, 1 })
            {
                typeof(TimelineView).GetField("_pxPerMs", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(Line2, scale);
                Line2.UpdateLayout();
                Line2.InvalidateVisual(); Line2.UpdateLayout();
                Stopwatch one = Stopwatch.StartNew();
                for (int i = 0; i < 20; i++) { Line2.InvalidateVisual(); Line2.UpdateLayout(); }
                double ms = one.ElapsedMilliseconds / 20.0;
                Console.WriteLine("  one picture at zoom " + scale + ": " + ms + " ms");
                Check("the timeline is quick at zoom " + scale, ms < 45, ms + " ms");
            }
            typeof(TimelineView).GetField("_pxPerMs", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(Line2, 0.08);
            Call("ForgetVideo");
            Check("no video, no sound", Line2.Sound == null && C<RowDefinition>("TimelineRow").Height.Value == TimelineView.Low + OverviewView.Size);
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        static void FindReplace()
        {
            string kept = Doc.ToAss();
            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Text = "Hello Gorge";
            d.Add(3000, 5000, "Default", "Nobody saw {\\c&H0000FF&}Gorge{\\c} today");
            d.Add(5000, 7000, "Default", "A gorgeous day");
            d.Add(7000, 9000, "Default", "GORGE AND GORGE");
            Call("LoadDoc", d, null, null, null);
            TextBox find = C<TextBox>("FindBox"), with = C<TextBox>("ReplaceBox");
            Func<string> count = () => C<TextBlock>("FindCount").Text;
            Func<string> marked = () => C<RichTextBox>("Rich").Selection.Text;
            Check("the bar is closed at first", !C<FrameworkElement>("FindBar").IsVisible);
            Click("FindBtn");
            Wait(150);
            Check("the button opens it", C<FrameworkElement>("FindBar").IsVisible && !C<Button>("FindNextBtn").IsEnabled, "it looks for: " + find.Text + ", selected: " + C<RichTextBox>("Rich").Selection.Text);
            find.Text = "gorge";
            Wait(100);
            Func<List<string>> lit = () => Inside<System.Windows.Controls.TextBlock>(C<ListView>("List")).SelectMany(t => t.Inlines.OfType<Run>()).Where(r => r.Background is SolidColorBrush && ((SolidColorBrush)r.Background).Color == Look.Accent).Select(r => r.Text).ToList();
            Check("the found words light up in the list", string.Join(" ", lit()) == "Gorge Gorge gorge GORGE GORGE", string.Join(" ", lit()));
            Check("typing finds the first one and marks it", count() == "1 of 5" && Line == d.Lines[0] && marked() == "Gorge", count() + " " + marked());
            Shot("90-find");
            Click("FindNextBtn");
            Check("the next one", count() == "2 of 5" && Line == d.Lines[1] && marked() == "Gorge", count() + " " + marked());
            Click("FindPrevBtn"); Click("FindPrevBtn");
            Check("backwards, around the end", count() == "5 of 5" && Line == d.Lines[3] && marked() == "GORGE", count());
            Click("FindWhole");
            Check("whole words only", count().EndsWith("of 4"), count());
            Click("FindCase");
            Check("nothing with those capitals", count() == "Not found" && !C<Button>("ReplaceAllBtn").IsEnabled, count());
            Click("FindCase");
            C<ListView>("List").SelectedIndex = 0;
            find.Text = "gorg"; Click("FindWhole"); find.Text = "gorge"; Click("FindWhole");
            with.Text = "George";
            Check("back at the first one", count() == "1 of 4", count());
            Click("ReplaceBtn");
            Check("one is replaced, and the next is marked", d.Lines[0].Text == "Hello George" && count() == "1 of 3" && Line == d.Lines[1] && marked() == "Gorge", d.Lines[0].Text + " " + count() + " " + marked());
            Click("ReplaceAllBtn");
            Check("the rest at once, with colors and capitals", d.Lines[1].Text == "Nobody saw {\\c&H0000FF&}George{\\c&HFFFFFF&} today" && d.Lines[3].Text == "George AND George" && d.Lines[2].Text == "A gorgeous day", string.Join(" | ", d.Lines.Select(l => l.Text)));
            Check("it says how many", C<TextBlock>("StatusText").Text.StartsWith("Replaced 3 times in 2 subtitles.") && count() == "Not found", C<TextBlock>("StatusText").Text);
            w.Undo();
            Check("one undo, and it is found again", Doc.Lines[3].Text == "GORGE AND GORGE" && count() == "3 found", Doc.Lines[3].Text + " " + count());
            Click("FindNextBtn");
            Check("the search goes on after undo", count().EndsWith("of 3"), count());
            Click("PresetsBtn");
            Wait(100);
            Check("no words are lit without the bar", lit().Count == 0, string.Join(" ", lit()));
            Check("the gallery closes the bar", !C<FrameworkElement>("FindBar").IsVisible && C<FrameworkElement>("PresetHost").IsVisible);
            Click("PresetsBtn");
            C<ListView>("List").SelectedIndex = 2;
            SelectText("day");
            Call("ShowFind", true, true);
            Check("selected words are filled in", find.Text == "day" && count() == "1 of 1", find.Text + " " + count());
            Call("ShowFind", false, false);
            // The row with the buttons must fit next to each other in a normal window.
            Point a = C<Button>("AddBtn").TranslatePoint(new Point(), (UIElement)w.Content), b = C<Panel>("CrewBar").TranslatePoint(new Point(), (UIElement)w.Content);
            Check("the buttons under the list are in one row", Math.Abs(a.Y - b.Y) < 8, a + " / " + b);
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        /// <summary>The app in another process, which the test kills while there is work that isn't saved.</summary>
        static int Doomed(string folder)
        {
            AppSettings.FileName = Path.Combine(folder, "settings.txt");
            Badges.FileName = Path.Combine(folder, "badges.txt");
            VideoMemory.FileName = Path.Combine(folder, "videos.txt");
            Rescue.Folder = folder;
            Application app = Program.CreateApplication();
            w = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
            w.Show();
            Doc.Lines[0].Text = "This must not get lost \u266A";
            Call("Commit", new object[] { null });
            Wait(60000);
            return 0;
        }

        static void SafetyCopies()
        {
            string kept = Doc.ToAss();
            Func<int> files = () => Directory.Exists(Rescue.Folder) ? Directory.GetFiles(Rescue.Folder).Length : 0;
            Call("LoadDoc", SubDoc.CreateNew(), null, null, null);
            w.KeepCopy(true);
            Check("nothing to keep yet", files() == 0);
            Doc.Lines[0].Text = "My work";
            Call("Commit", new object[] { null });
            Wait(3600);
            Check("a copy comes by itself", Directory.GetFiles(Rescue.Folder, "*.json").Length == 1 && File.ReadAllText(Directory.GetFiles(Rescue.Folder, "*.json")[0]).Contains("My work"), files() + " files");
            Check("nobody asks about a window that is open", Rescue.Find().Count == 0);
            string file = Path.Combine(outDir, "rescued.ass");
            typeof(MainWindow).GetField("_path", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, file);
            Call("SaveAss");
            w.KeepCopy(false);
            Check("saving takes it away", files() == 0, files() + " files");

            // The app in another process, killed in the middle of the work.
            string folder = Path.Combine(outDir, "rescue");
            Directory.CreateDirectory(folder);
            System.Diagnostics.Process p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(typeof(UiTests).Assembly.Location, "\"" + folder + "\" crash") { UseShellExecute = false, CreateNoWindow = true });
            for (int i = 0; i < 100 && Directory.GetFiles(folder, "*.json").Length == 0; i++) Wait(200);
            Check("the other window keeps its own copy", Directory.GetFiles(folder, "*.json").Length == 1 && Rescue.Find().Count == 0);
            p.Kill();
            p.WaitForExit();
            List<SafetyCopy> found = Rescue.Find();
            Check("after a crash it is found", found.Count == 1 && found[0].Text.Contains("This must not get lost \u266A") && found[0].Path == null && found[0].Lines == 1, found.Count.ToString());

            string says = null;
            Answer("Want your work back?", x => { says = string.Join(" ", Inside<TextBlock>(x).Select(t => t.Text)); Shot("160-rescue", (FrameworkElement)x.Content); PressIn(x, "Not now"); });
            w.AskRescue();
            Check("it asks", says != null && says.Contains("today at") && says.Contains("1 subtitle."), says);
            Check("not now means later", Rescue.Find().Count == 1);
            Answer("Want your work back?", x => PressIn(x, "Get it back"));
            w.AskRescue();
            Check("the work is back", Doc.Lines[0].Text == "This must not get lost \u266A" && w.Title.StartsWith("\u2022") && C<TextBlock>("StatusText").Text.StartsWith("Your work is back"), Doc.Lines[0].Text + " " + w.Title);
            Check("and safe again in this window", Rescue.Find().Count == 0 && Directory.GetFiles(folder, "*.json").Length == 1);

            // A file with a video, and a lock that a power cut left behind.
            string video = Path.Combine(Path.GetDirectoryName(outDir), "speechtest", "speech.mp4");
            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Text = "From the power cut";
            Action<string, DateTime> leave = (path, time) =>
            {
                Rescue r = new Rescue();
                r.KeepNow(new SafetyCopy { Path = path, Name = "rescued", Key = path, Media = video, At = 1500, Lines = 1, Time = time, Text = d.ToAss() });
                r.Leave();
                File.WriteAllText(Path.ChangeExtension(Directory.GetFiles(folder, "*.json").OrderBy(File.GetLastWriteTimeUtc).Last(), ".lock"), "");
            };
            leave(file, DateTime.UtcNow.AddMinutes(1));
            Call("LoadDoc", SubDoc.CreateNew(), null, null, null);
            w.KeepCopy(false);
            Answer("Want your work back?", x => PressIn(x, "Get it back"));
            w.AskRescue();
            Check("it belongs to its file again", (string)Field("_path") == file && Doc.Lines[0].Text == "From the power cut" && File.ReadAllText(file).Contains("My work") && w.Title.StartsWith("\u2022 rescued.ass"), w.Title);
            Check("with the video", (string)Field("_mediaPath") == video, (string)Field("_mediaPath"));
            Call("SaveAss");
            Check("save writes the file", File.ReadAllText(file).Contains("From the power cut"));

            // The file was saved again later, so the copy must not replace it.
            leave(file, DateTime.UtcNow.AddMinutes(-5));
            Answer("Want your work back?", x => PressIn(x, "Get it back"));
            w.AskRescue();
            Check("a newer file stays", Field("_path") == null && w.Title.Contains("rescued (safety copy)"), w.Title);
            leave(null, DateTime.UtcNow);
            File.WriteAllText(Path.Combine(folder, "bad.json"), "{ nonsense");
            Answer("Want your work back?", x => PressIn(x, "Throw it away"));
            w.AskRescue();
            Check("thrown away, and a damaged one is no problem", Rescue.Find().Count == 0);

            // Windows shuts down: no question, and the work stays.
            MainWindow other = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
            other.Show();
            ((SubDoc)typeof(MainWindow).GetField("_doc", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(other)).Lines[0].Text = "Good night";
            typeof(MainWindow).GetMethod("Commit", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(other, new object[] { null });
            other.ShuttingDown();
            other.Close();
            found = Rescue.Find();
            Check("kept when Windows shuts down", !other.IsVisible && found.Count == 1 && found[0].Text.Contains("Good night"), found.Count.ToString());
            foreach (SafetyCopy c in found) Rescue.Delete(c);
            Call("ForgetVideo");
            // A video that is closed before it is open.
            for (int i = 0; i < 6; i++) { w.LoadVideo(video); Wait(i * 40); Call("ForgetVideo"); }
            Wait(1200);
            Check("a video that is closed too early is gone", !(bool)Field("_hasVideo") && Field("_mediaPath") == null);
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        static void UpdateMessage()
        {
            Call("LoadDoc", SubDoc.CreateNew(), null, null, null);
            Func<UpdateCard> card = () => Field("_updateCard") as UpdateCard;
            Call("LookForUpdate"); Wait(500);
            Check("no message without an update", card() == null);
            Directory.CreateDirectory(Updates.Folder);
            Action<string> put = v => File.WriteAllText(Path.Combine(Updates.Folder, "update.json"), "{\"version\": \"" + v + "\", \"file\": \"x.exe\", \"sha256\": \"00\", \"notes\": [\"A very nice new thing\", \"And another one\"]}");
            put("99.1.0");
            Call("LookForUpdate");
            for (int i = 0; i < 40 && card() == null; i++) Wait(50);
            Wait(400);
            string text = card() == null ? "" : string.Join(" ", Inside<TextBlock>(card()).Select(t => t.Text));
            Check("a message comes by itself", text.Contains("Version 99.1.0 is ready!") && text.Contains("A very nice new thing") && card().IsVisible, text);
            Check("Windows tells it too", told.Any(m => m.StartsWith("Version 99.1.0 is ready!")), string.Join(" | ", told));
            Shot("180-update-card");
            Type("I can go on writing");
            Check("and it is not in the way", Line.Text == "I can go on writing" && card() != null);
            Inside<Button>(card()).First(b => b.Content as string == "Later").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("later takes it away", card() == null);
            Call("LookForUpdate"); Wait(400);
            Check("and it does not come again", card() == null);
            put("99.2.0");
            Call("LookForUpdate");
            for (int i = 0; i < 40 && card() == null; i++) Wait(50);
            Check("the next version has its own message", card() != null);
            string says = null;
            typeof(MainWindow).GetField("_saved", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, Field("_last"));
            Answer("The update didn't work", x => { says = string.Join(" ", Inside<TextBlock>(x).Select(t => t.Text)); PressIn(x, "OK"); });
            Inside<Button>(card()).First(b => b.Content as string == "Update now").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("a broken update changes nothing", says != null && says.Contains("Your version still works") && w.IsVisible && File.ReadAllText(Log.FileName).Contains("Updating"), says);
            Directory.Delete(Updates.Folder, true);
            C<TextBlock>("UpdateText").Text = "Update";
        }

        static void ManyTranslations()
        {
            string kept = Doc.ToAss();
            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Text = "Hello {\\c&H0000FF&}my{\\c} friend!";
            d.Add(3000, 5000, "Red", "Where are you?");
            Call("LoadDoc", d, null, null, null);
            typeof(MainWindow).GetField("_suggestedName", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, "Test: video?");
            string folder = Path.Combine(outDir, "many");
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            // One language stays one click, and the button for all is next to it.
            bool every = false;
            Answer("Translate", x => { every = Inside<Button>(x).Any(b => b.Content as string == "All languages, in a folder"); Shot("181-translate", (FrameworkElement)x.Content); PressIn(x, "Close"); });
            Click("TranslateBtn");
            Check("all languages is an option", every);
            if (!Translator.HasModel) { Console.WriteLine("  no translator here, so all languages at once is not tested"); return; }
            string count = null, start = null, ready = null;
            Answer("Translate to all languages", x =>
            {
                count = Inside<TextBlock>(x).Select(t => t.Text).First(t => t.EndsWith(" languages"));
                Shot("182-translate-all", (FrameworkElement)x.Content);
                PressIn(x, "None");
                foreach (string l in new[] { "Spanish", "Icelandic", "Japanese" }) { CheckBox c = Inside<CheckBox>(x).First(b => b.Content as string == l); c.IsChecked = true; c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
                Inside<TextBox>(x).First(t => t.IsVisible).Text = folder;
                start = Inside<Button>(x).Select(b => b.Content as string).First(c => c.StartsWith("Translate"));
                Answer("3 translations are ready", y => { ready = string.Join(" ", Inside<TextBlock>(y).Select(t => t.Text)); PressIn(y, "Done"); }, 300);
                PressIn(x, start);
            });
            string before = Doc.ToAss();
            Call("TranslateToAll");
            Check("it offers all languages", count == Translation.Languages.Length + " of " + Translation.Languages.Length + " languages" && start == "Translate to 3 languages", count + " / " + start);
            string[] files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(f => f.Substring(folder.Length + 1)).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            Check("every language has its files", string.Join("|", files) == "For YouTube\\Test video (Icelandic).ytt|For YouTube\\Test video (Japanese).ytt|For YouTube\\Test video (Spanish).ytt|To edit\\Test video (Icelandic).ass|To edit\\Test video (Japanese).ass|To edit\\Test video (Spanish).ass", string.Join("|", files));
            SubDoc es = SubDoc.ParseAss(File.ReadAllText(Path.Combine(folder, "To edit", "Test video (Spanish).ass")));
            Check("with colors, times and the old text", es.Language == "es" && es.Lines.Count == 2 && es.Lines[1].Start == 3000 && es.Lines[1].Style == "Red" && es.Lines[0].Text.Contains("&H0000FF&") && es.Lines[0].Original == "Hello my friend!" && Util.StripTags(es.Lines[0].Text).ToLower().Contains("amigo"), es.Lines[0].Text + " | " + es.Lines[1].Text);
            Check("the YouTube files are good", File.ReadAllText(Path.Combine(folder, "For YouTube", "Test video (Spanish).ytt")).Contains("amigo"));
            Check("my own file stays", Doc.ToAss() == before && ready != null);
            AppSettings.Set("languagesoff", "");
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        /// <summary>Everything that is cut off or lies over something else, because another language has longer words.</summary>
        static List<string> TooLong(FrameworkElement root)
        {
            List<string> bad = new List<string>();
            foreach (TextBlock t in Inside<TextBlock>(root).Where(t => t.IsVisible && t.Text.Length > 0 && !t.Own && t.ActualWidth > 0))
            {
                FrameworkElement box = t;
                while (box != null && !(box is ButtonBase) && box != root) box = VisualTreeHelper.GetParent(box) as FrameworkElement;
                if (!(box is ButtonBase) || box is GridViewColumnHeader || box.ActualWidth < 20) continue;
                Rect r = t.TransformToAncestor(box).TransformBounds(new Rect(0, 0, t.ActualWidth, t.ActualHeight));
                t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (r.Right > box.ActualWidth + 1.5 || r.Left < -1.5 || (t.TextWrapping == TextWrapping.NoWrap && t.DesiredSize.Width - t.Margin.Left - t.Margin.Right > t.ActualWidth + 1.5 && t.TextTrimming != TextTrimming.None)) bad.Add(t.Text);
            }
            return bad.Distinct().ToList();
        }

        /// <summary>The app in its other languages.</summary>
        static void Languages(string only)
        {
            Lang.Read("Hello\n= Hola\nFixed {#0} words.\n= {#0} palabras arregladas.\nSaved {0}\n= Guardado: {0}\nAll of {0}\n= Todo de {0}\nPress {0} and {1}.\n= Pulsa {1} y {0}.\nPress it.\n= P\u00FAlsalo.\n# a note\nLost line\n");
            typeof(Lang).GetProperty("Code").GetSetMethod(true).Invoke(null, new object[] { "es" });
            Func<string, string> tr = t => { ((System.Collections.IDictionary)typeof(Lang).GetField("Known", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null)).Clear(); return Lang.T(t); };
            string[][] cases = { new[] { "Hello", "Hola" }, new[] { "\u2728  Hello", "\u2728  Hola" }, new[] { "Fixed 12 words.", "12 palabras arregladas." }, new[] { "Fixed twelve words.", "Fixed twelve words." }, new[] { "Saved C:\\x y.ass", "Guardado: C:\\x y.ass" }, new[] { "Press A and B.", "Pulsa B y A." },
                new[] { "Press it. Fixed 3 words. Not known. Hello", "P\u00FAlsalo. 3 palabras arregladas. Not known. Hola" }, new[] { "Press it.\nHello", "P\u00FAlsalo.\nHola" }, new[] { "All of Blitz", "Todo de Blitz" }, new[] { "Lost line", "Lost line" }, new[] { "12:30", "12:30" }, new[] { "", "" }, new[] { "hello", "hello" } };
            foreach (string[] c in cases) Check("translated: " + c[0].Replace("\n", "/"), tr(c[0]) == c[1], tr(c[0]));
            Check("the words of the user stay", new TextBlock { Own = true, Text = "Hello" }.Text == "Hello" && new TextBlock { Text = "Hello" }.Text == "Hola" && new Button { Content = "Hello" }.Content as string == "Hello");
            string kept = Doc.ToAss();
            foreach (string[] l in Lang.All.Where(x => x[0] != "en" && (only == null || only == x[0])))
            {
                Lang.Use(l[0]);
                List<string> gone = new List<string>();
                Lang.Seen = (t, found) => { if (!found && !gone.Contains(t)) gone.Add(t); };
                MainWindow other = new MainWindow { Left = -5000, Top = 0, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Width = 1250, Height = 700 };
                MainWindow real = w;
                other.Show();
                w = other;
                try
                {
                    SubDoc d = SubDoc.CreateNew();
                    d.Lines.Clear();
                    d.Add(0, 3000, "Default", "Save").Actor = "Moxxie";
                    d.Add(3000, 6000, "Default", "Hello there").Unsure = WordMark.Write(new[] { Mark(1, "bear=large-v3") });
                    Call("LoadDoc", d, null, null, null); Wait(300);
                    w.UpdateLayout();
                    List<string> bad = TooLong((FrameworkElement)w.Content);
                    Shot("310-" + l[0] + "-small");
                    C<ListView>("List").SelectedIndex = 1; Click("CheckStartBtn"); Wait(150);
                    bad.AddRange(TooLong((FrameworkElement)w.Content));
                    FrameworkElement format = C<FrameworkElement>("FormatBox"), update = C<FrameworkElement>("UpdateBtn");
                    double leftEnd = format.TranslatePoint(new Point(format.ActualWidth, 0), w).X, rightStart = update.TranslatePoint(new Point(), w).X;
                    Check(l[1] + ": the toolbar fits in the smallest window", leftEnd <= rightStart, leftEnd + " / " + rightStart);
                    Check(l[1] + ": nothing is cut off", bad.Count == 0, string.Join(" | ", bad.Distinct()));
                    w.Height = 830; w.UpdateLayout(); C<ListView>("List").ScrollIntoView(Doc.Lines[0]); Wait(150);
                    Check(l[1] + ": subtitles are never translated", Util.StripTags(Doc.Lines[0].Text) == "Save" && string.Join(" ", Inside<System.Windows.Controls.TextBlock>(C<ListView>("List")).Select(t => t.Text + string.Concat(t.Inlines.OfType<Run>().Select(r => r.Text)))).Contains("Save"));
                    w.Width = 1320; w.Height = 830; w.ShowStart(true); w.UpdateLayout(); Wait(250);
                    Check(l[1] + ": the start page speaks it", !Inside<TextBlock>(Start).Any(t => t.Text == "What do you want to make?" || t.Text == "Open my subtitles"));
                    Shot("311-" + l[0] + "-start");
                    Call("HideStart");
                    string magic = Lang.T("Make my subtitles");
                    List<string> long2 = null;
                    Answer(magic, x => { x.UpdateLayout(); long2 = TooLong((FrameworkElement)x.Content); Shot("312-" + l[0] + "-magic", (FrameworkElement)x.Content); x.Close(); });
                    Click("MagicBtn");
                    Check(l[1] + ": Magic fits too", long2 != null && long2.Count == 0, long2 == null ? "no window" : string.Join(" | ", long2));
                    Console.WriteLine("  still English in " + l[1] + ": " + gone.Count + ": " + string.Join(" | ", gone.Take(60)));
                }
                finally { w = real; other.Close(); Lang.Seen = null; }
            }
            Lang.Use("en");
            foreach (string[] l in Lang.All.Where(x => x[0] != "en"))
                using (Stream file = typeof(Lang).Assembly.GetManifestResourceStream("lang-" + l[0] + ".txt"))
                    Check(l[1] + " is in the app", file != null && Lang.Pairs(new StreamReader(file, System.Text.Encoding.UTF8).ReadToEnd()).Count > 600);
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        /// <summary>The calm look of a fresh installation.</summary>
        static void Studio()
        {
            string kept = Doc.ToAss();
            Surface before = Surface.Now;
            double wide = w.Width, high = w.Height;
            Surface.Now = Surface.All.First(x => x.Name == Surface.Start);
            Look.Apply(Look.Start.Background, Look.Start.Accent);
            Check("nothing glows in it", !FancyLook.On && Surface.Now.Quiet && Look.Second(Look.Accent) == Look.Accent && Application.Current.Resources["IconInk"] is SolidColorBrush);
            Color ink = ((SolidColorBrush)Application.Current.Resources["IconInk"]).Color, on = ((SolidColorBrush)Application.Current.Resources["OnAccent"]).Color;
            Check("everything is easy to read", Look.Contrast(Ui.Text, Ui.Panel) > 7 && Look.Contrast(Ui.Dim, Ui.Panel) > 4 && Look.Contrast(ink, Ui.Panel) > 6 && Look.Contrast(on, Look.Accent) > 3.8, Look.Contrast(Ui.Text, Ui.Panel).ToString("0.0") + " " + Look.Contrast(Ui.Dim, Ui.Panel).ToString("0.0") + " " + Look.Contrast(ink, Ui.Panel).ToString("0.0") + " " + Look.Contrast(on, Look.Accent).ToString("0.0"));
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            string[] text = { "Did you see the sky last night?", "No, I was asleep. Why?", "It was full of green lights!", "GET UP HERE, QUICK!", "\u266A We dance until the morning \u266A", "Please be quiet, they are sleeping", "Okay, okay. I'm coming." };
            int[] who = { 0, 1, 0, 3, 0, 1, 1 };
            for (int i = 0; i < text.Length; i++) { SubLine l = d.Add(500 + i * 2100, 2400 + i * 2100, "Default", text[i]); l.Actor = who[i] == 0 ? "Luna" : who[i] == 1 ? "Max" : "Dad"; CrewPreset.Apply(d, new[] { l }, CrewPreset.People[who[i]], KaraokeMode.None); }
            Call("LoadDoc", d, null, null, null);
            w.Width = 1320; w.Height = 830; w.UpdateLayout(); w.Seek(700); Wait(400);
            Shot("320-studio");
            // The same picture in the look from before, to compare.
            Surface.Now = before; Look.Apply(Look.Themes[0].Background, Look.Themes[0].Accent); w.UpdateLayout(); Wait(300);
            Shot("319-normal");
            Surface.Now = Surface.All.First(x => x.Name == Surface.Start); Look.Apply(Look.Start.Background, Look.Start.Accent);
            w.ShowStart(true); w.UpdateLayout(); Wait(200); Shot("321-studio-start"); Call("HideStart");
            Answer("Make my subtitles", x => { Shot("322-studio-magic", (FrameworkElement)x.Content); x.Close(); });
            Click("MagicBtn");
            FancyLook.On = true;
            Check("switching the glow on brings the other look back", Surface.Now.Name == "Normal" && FancyLook.On);
            AppSettings.Set("studio", ""); AppSettings.Set("surface", "Normal");
            string asked = null;
            Answer("A new look", x => { asked = string.Join(" ", Inside<Button>(x).Select(b => b.Content as string)); PressIn(x, "Try the new look"); });
            w.OfferLook();
            Check("somebody with own colors is asked once", asked == "Try the new look Keep mine" && Surface.Now.Name == "Studio" && Look.Name == "Studio" && !Look.AskAboutStart(), asked + " " + Surface.Now.Name + " " + Look.Name);
            AppSettings.Set("studio", ""); AppSettings.Set("surface", ""); AppSettings.Set("background", "");
            Check("and nobody else", !Look.AskAboutStart());
            Surface.Now = before;
            Look.Apply(Look.Themes[0].Background, Look.Themes[0].Accent);
            w.Width = wide; w.Height = high;
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        [System.Runtime.InteropServices.DllImport("ntdll.dll")]
        static extern int NtQueryInformationProcess(IntPtr process, int what, IntPtr[] into, int size, out int used);

        /// <summary>How many programs with this name were started by these tests. Others on this PC can be busy with something else.</summary>
        static int MyHelpers(string name)
        {
            int many = 0;
            foreach (Process p in Process.GetProcessesByName(name))
            {
                IntPtr[] about = new IntPtr[6];
                int used;
                try { if (NtQueryInformationProcess(p.Handle, 0, about, about.Length * IntPtr.Size, out used) == 0 && about[5].ToInt64() == Process.GetCurrentProcess().Id) many++; }
                catch (Exception) { }
            }
            return many;
        }

        static Button Named(DependencyObject x, string name) { return Inside<Button>(x).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == name); }
        static StartPage Start { get { return (StartPage)Field("_start"); } }

        /// <summary>The cards of the last projects: a picture, a name, how much is done, and one click to go on.</summary>
        static void Projects(string dir)
        {
            string ffmpeg = SpeechTools.FindOnPath("ffmpeg.exe");
            DateTime now = new DateTime(2026, 12, 27, 9, 0, 0);
            Check("days in words", ProjectInfo.Day(now.AddHours(-3), now) == "today" && ProjectInfo.Day(now.AddHours(-12), now) == "yesterday" && ProjectInfo.Day(now.AddDays(-4), now) == "4 days ago" && ProjectInfo.Day(new DateTime(2026, 3, 5), now) == "5 Mar" && ProjectInfo.Day(new DateTime(2025, 3, 5), now) == "5 Mar 2025");
            string kept = AppSettings.Get("lastfiles", "");
            AppSettings.Set("lastfiles", "");
            string[] names = { "My song.ass", "Holiday.ass", "Fight scene.ass", "MALK.ass", "Too old.ass" };
            string[] says = { @"{\c&HFF8A6B&}La la la, this is my song", "Look at this beach!", @"{\c&H3B3BFF&}You shall not pass!", @"{\c&H1C9FFF&}Hey Josh, grab me a glass of malk.", "Nobody sees me" };
            for (int i = 4; i >= 0; i--)
            {
                SubDoc d = SubDoc.CreateNew();
                d.Lines.Clear();
                for (int n = 0; n < i * 7 + 1; n++) d.Add(n * 1000, n * 1000 + 900, "Default", says[i]);
                string f = Path.Combine(dir, names[i]);
                File.WriteAllText(f, d.ToAss());
                Directory.CreateDirectory(ProjectInfo.Folder);
                File.Delete(ProjectInfo.PictureFile(f));
                LastFiles.Add(f);
            }
            if (ffmpeg != null)
            {
                // One was made before there were pictures, so its picture comes out of the video.
                string video = Path.Combine(dir, "Holiday.mp4");
                using (Process p = Process.Start(new ProcessStartInfo(ffmpeg, "-y -v error -f lavfi -i mandelbrot=size=640x360:rate=5 -t 6 -c:v libx264 -preset ultrafast -pix_fmt yuv420p \"" + video + "\"") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit();
                VideoMemory.Set(Path.Combine(dir, "Holiday.ass"), video, 3000);
                // And one was open in the app.
                string film = Path.Combine(dir, "Fight.mp4");
                using (Process p = Process.Start(new ProcessStartInfo(ffmpeg, "-y -v error -f lavfi -i gradients=size=640x360:rate=30:c0=0x2B1A6E:c1=0xFF3D8B:c2=0x2FC8FF:c3=0xFFC72E:n=4:seed=5 -t 4 -c:v libx264 -preset ultrafast -pix_fmt yuv420p \"" + film + "\"") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit();
                Call("OpenAny", Path.Combine(dir, "Fight scene.ass")); Wait(200);
                w.LoadVideo(film);
                for (int i = 0; i < 60 && C<MediaElement>("Media").NaturalVideoWidth == 0; i++) Wait(100);
                Wait(600);
                w.Seek(1500); Wait(300);
                Call("RememberVideo");
                Check("a picture of the video is kept", File.Exists(ProjectInfo.PictureFile(Path.Combine(dir, "Fight scene.ass"))));
                Call("ForgetVideo");
            }
            LastFiles.Add(Path.Combine(dir, "Fight scene.ass"));
            w.ShowStart(false); w.UpdateLayout(); Wait(2500);
            ProjectCard[] cards = Inside<ProjectCard>(Start).ToArray();
            string text = string.Join(" | ", cards.SelectMany(c => Inside<TextBlock>(c)).Select(t => t.Text));
            Check("four projects with what is in them", cards.Length == 4 && text.Contains("Fight scene") && text.Contains("15 subtitles, today") && text.Contains("1 subtitle, today") && !text.Contains("Too old"), text);
            Check("the ones with a video have a picture, the others their first subtitle", ffmpeg == null || cards.Count(c => Inside<Border>(c).Any(b => b.Background is ImageBrush)) == 2 && text.Contains("La la la, this is my song"), cards.Count(c => Inside<Border>(c).Any(b => b.Background is ImageBrush)).ToString());
            Shot("302-projects");
            // The arrows show older ones.
            Button right = Inside<Button>(Start).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Older projects"), left = Inside<Button>(Start).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Newer projects");
            Check("an arrow leads to more projects", right.IsVisible && right.IsEnabled && !left.IsEnabled);
            right.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Wait(700);
            text = string.Join(" | ", Inside<ProjectCard>(Start).SelectMany(c => Inside<TextBlock>(c)).Select(t => t.Text));
            left = Inside<Button>(Start).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Newer projects");
            Check("the older one is there now", text.Contains("Too old") && !text.Contains("MALK") && left.IsEnabled, text);
            Shot("303-projects-2");
            left.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Wait(700);
            Press(Named(Start, "Take My song.ass off this page")); Wait(400);
            text = string.Join(" | ", Inside<ProjectCard>(Start).SelectMany(c => Inside<TextBlock>(c)).Select(t => t.Text));
            Check("a project can go off the page, and its file stays", !text.Contains("My song") && text.Contains("Too old") && File.Exists(Path.Combine(dir, "My song.ass")), text);
            Press(Named(Start, "Open MALK.ass")); Wait(200);
            Check("one click goes on with a project", !w.HasStartPage && w.Title.StartsWith("MALK.ass"), w.Title);
            AppSettings.Set("lastfiles", kept);
        }

        /// <summary>The start page, the ideas and the pictures of what is new.</summary>
        static void Beginning()
        {
            string kept = Doc.ToAss(), dir = Path.Combine(outDir, "last files");
            Directory.CreateDirectory(dir);
            string[] files = { "Episode 1.ass", "A song.ass", "Gone.ass" };
            foreach (string f in files) { File.WriteAllText(Path.Combine(dir, f), Doc.ToAss()); AppSettings.LastFile = Path.Combine(dir, f); }
            File.Delete(Path.Combine(dir, "Gone.ass"));
            AppSettings.LastFile = Path.Combine(dir, "A song.ass");
            Check("the last files, newest first, without the ones that are gone", string.Join("|", LastFiles.All.Take(2).Select(Path.GetFileName)) == "A song.ass|Episode 1.ass", string.Join("|", LastFiles.All.Select(Path.GetFileName)));
            w.ShowStart(true); w.UpdateLayout(); Wait(300);
            string text = string.Join(" | ", Inside<TextBlock>(Start).Select(t => t.Text));
            Check("the start page asks and welcomes", text.Contains("What do you want to make?") && text.Contains("Welcome to ColorSubs!") && text.Contains("Subtitles for a video") && text.Contains("Lyrics for a song") && text.Contains("Open my subtitles") && text.Contains("Episode 1"), text);
            Check("it lies over everything", Start.ActualWidth > w.ActualWidth * 0.9 && Start.ActualHeight > w.ActualHeight * 0.85, Start.ActualWidth + "x" + Start.ActualHeight);
            Shot("300-start-new");
            double wide = w.Width, high = w.Height;
            w.Width = w.MinWidth; w.Height = w.MinHeight; w.UpdateLayout(); Wait(100);
            FrameworkElement inner = (FrameworkElement)((Viewbox)Start.Child).Child;
            Rect r = inner.TransformToAncestor(Start).TransformBounds(new Rect(0, 0, inner.ActualWidth, inner.ActualHeight));
            Check("all of it fits in the smallest window", r.Top >= -1 && r.Left >= -1 && r.Bottom <= Start.ActualHeight + 1 && r.Right <= Start.ActualWidth + 1, r.ToString());
            Shot("301-start-small");
            w.Width = wide; w.Height = high; w.UpdateLayout(); Wait(80);
            Press(Named(Start, "Write them myself")); Wait(60);
            Check("writing by hand goes to the editor", !w.HasStartPage && C<ListView>("List").IsVisible);
            w.ShowStart(false); w.UpdateLayout(); Wait(80);
            Check("later it only says hello", string.Join(" ", Inside<TextBlock>(Start).Select(t => t.Text)).Contains("Nice to see you again!"));
            string opened = null;
            Answer("Make my subtitles", x => { opened = x.Title + w.HasStartPage; PressIn(x, "Close"); });
            Press(Named(Start, "Subtitles for a video")); Wait(60);
            Check("the first button is the magic one", opened == "Make my subtitlesFalse", opened);
            w.ShowStart(false); w.UpdateLayout(); Wait(80);
            Press(Named(Start, "Open Episode 1.ass")); Wait(200);
            Check("a last file opens with one click", !w.HasStartPage && w.Title.StartsWith("Episode 1.ass") && w.Title.EndsWith(" - ColorSubs"), w.Title);
            w.ShowStart(false); w.UpdateLayout(); Wait(50);
            Call("LoadDoc", SubDoc.CreateNew(), null, null, null);
            Check("it goes away when something is opened in another way", !w.HasStartPage);
            w.ShowStart(false); w.UpdateLayout(); Wait(80);
            Press(Named(Start, "Show me around")); Wait(200);
            Check("the tutorial starts from there", !w.HasStartPage && Field("_tour") != null);
            ((TourView)Field("_tour")).End(); Wait(50);
            Check("and closes again", Field("_tour") == null);
            w.ShowStart(false); w.UpdateLayout(); Wait(50);
            CheckBox show = Inside<CheckBox>(Start).First();
            show.IsChecked = false; show.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("it can stay away", !AppSettings.ShowStart);
            AppSettings.ShowStart = true;
            Call("HideStart");
            Projects(dir);
            // Ideas.
            string idea = null, bugText = null;
            Answer("I have an idea", x => { Inside<TextBox>(x).First().Text = "Make it dance"; Wait(40); idea = ((BugWindow)x).Report; bugText = string.Join(" ", Inside<Button>(x).Select(b => b.Content as string)); Shot("302-idea", (FrameworkElement)x.Content); x.Close(); });
            Click("IdeaBtn");
            Check("an idea has nothing about the PC in it", idea == "Idea for ColorSubs " + Setup.Version + ":\r\nMake it dance\r\n" && bugText.Contains("Copy my idea"), idea);
            // What is new.
            Check("every page has its picture", NewsWindow.Pages.All(p => NewsWindow.PictureOf(p.Picture) != null && p.Title.Length > 0 && p.Text.Length > 0), string.Join(" ", NewsWindow.Pages.Where(p => NewsWindow.PictureOf(p.Picture) == null).Select(p => p.Picture)));
            List<string> seen = new List<string>();
            Answer("What's new", x =>
            {
                NewsWindow n = (NewsWindow)x;
                for (int i = 0; i < 20 && n.IsVisible; i++)
                {
                    n.UpdateLayout(); Wait(60);
                    seen.Add(Inside<TextBlock>(n).First(t => t.FontSize == 20).Text);
                    if (i == 1) Shot("303-news", (FrameworkElement)n.Content);
                    Inside<Button>(n).First(b => (b.Content as string) == "Next" || (b.Content as string) == "Let's go!").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }
            });
            w.ShowNews();
            Check("through all pages to the end", seen.SequenceEqual(NewsWindow.Pages.Select(p => p.Title)), string.Join(" | ", seen));
            AppSettings.Set("news", "");
            Check("only once, and not for somebody new", NewsWindow.IsNew(false) && !NewsWindow.IsNew(false) && !NewsWindow.IsNew(true));
            AppSettings.Set("news", "");
            Check("somebody new never gets it", !NewsWindow.IsNew(true) && !NewsWindow.IsNew(false));
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        /// <summary>A part of a picture that was taken, in a size that fits into the news.</summary>
        static void Cut(string shot, string to, Rect part, int most)
        {
            BitmapSource b = BitmapFrame.Create(new Uri(Path.Combine(outDir, shot + ".png")), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            int x = (int)(part.X * b.PixelWidth), y = (int)(part.Y * b.PixelHeight), wide = (int)(part.Width * b.PixelWidth), high = (int)(part.Height * b.PixelHeight);
            BitmapSource c = new CroppedBitmap(b, new Int32Rect(x, y, Math.Min(wide, b.PixelWidth - x), Math.Min(high, b.PixelHeight - y)));
            double f = Math.Min(1, most / (double)c.PixelWidth);
            if (f < 1) c = new TransformedBitmap(c, new ScaleTransform(f, f));
            PngBitmapEncoder e = new PngBitmapEncoder();
            e.Frames.Add(BitmapFrame.Create(c));
            using (FileStream s = File.Create(to)) e.Save(s);
            Console.WriteLine("  " + Path.GetFileName(to) + " " + c.PixelWidth + "x" + c.PixelHeight + " " + new FileInfo(to).Length / 1024 + " KB");
        }

        /// <summary>Takes sharp pictures for the trailer, with lines from a real video.</summary>
        static void TrailerPictures(string to)
        {
            Directory.CreateDirectory(to);
            ShotScale = 2.5;
            Surface.Now = Surface.All.First(x => x.Name == Surface.Start);
            Look.Apply(Look.Start.Background, Look.Start.Accent);
            AppSettings.Set("lastfiles", ""); AppSettings.Set("last", "");
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            string red = @"{\c&H3B3BFF&}", orange = @"{\c&H1C9FFF&}";
            Action<double, double, string, string> line = (from, end, who, text) => d.Add((long)(from * 1000), (long)(end * 1000), "Default", text).Actor = who;
            line(0.985, 3.253, "Josh", red + "Hey Donovan, you got anything to drink?");
            line(2.686, 4.855, "Donovan", "Yeah, in the fridge.");
            line(3.988, 6.156, "", orange + "Hey Josh, grab me a glass of malk.");
            line(6.156, 9.426, "Josh", red + "They don't have any malk, but I can get you some milk.");
            line(8.659, 10.928, "Donovan", "That's what he just said.");
            line(9.927, 11.128, "", orange + "Yeah, I just want some malk.");
            line(11.128, 13.764, "Josh", red + "No, you're saying it wrong. You're saying MALK.");
            line(13.764, 15.733, "Josh", red + "Like it's a disease.");
            Call("LoadDoc", d, null, null, null);
            // A picture of the real video, in the place of the video.
            Border empty = C<Border>("NoVideo");
            Brush was = empty.Background;
            string frame = Path.Combine(to, "frame.png");
            empty.Background = new ImageBrush(BitmapFrame.Create(new Uri(frame), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)) { Stretch = Stretch.UniformToFill };
            empty.Child.Visibility = Visibility.Collapsed;
            w.Width = 1320; w.Height = 830; w.UpdateLayout(); C<ListView>("List").SelectedIndex = 3; w.Seek(8350); Wait(400);
            C<Button>("LinkBtn2").Visibility = Visibility.Collapsed;
            Shot("400-editor");
            // Somebody gives the people their colors: everything white, Josh in red, the next person chosen, and that one in orange.
            Action<bool, bool, int> state = (josh, friend, chosen) =>
            {
                SubDoc x = SubDoc.ParseAss(d.ToAss());
                foreach (SubLine l in x.Lines)
                {
                    if (l.Actor.Length == 0) l.Actor = "Person 3";
                    if (l.Actor == "Josh" && !josh || l.Actor == "Person 3" && !friend) l.Text = Util.StripTags(l.Text);
                }
                Call("LoadDoc", x, null, null, null);
                empty.Background = new ImageBrush(BitmapFrame.Create(new Uri(frame), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)) { Stretch = Stretch.UniformToFill };
                empty.Child.Visibility = Visibility.Collapsed;
                w.Seek(8350); Wait(250); C<ListView>("List").SelectedIndex = chosen; Wait(250);
                C<Button>("LinkBtn2").Visibility = Visibility.Collapsed;
            };
            state(false, false, 3); Shot("402-a"); state(true, false, 3); Shot("402-b"); state(true, false, 2); Shot("402-c"); state(true, true, 2); Shot("402-d");
            foreach (string p in new[] { "a", "b", "c", "d" }) File.Copy(Path.Combine(outDir, "402-" + p + ".png"), Path.Combine(to, "hi-editor-" + p + ".png"), true);
            // And the first subtitle is moved on the timeline.
            string drag = Path.Combine(to, "drag");
            Directory.CreateDirectory(drag);
            ShotScale = 2;
            C<ListView>("List").SelectedIndex = 0; Wait(200);
            SubLine first = Doc.Lines[0];
            long wasStart = first.Start, wasEnd = first.End;
            for (int i = 0; i <= 40; i++)
            {
                long by = (long)(-800 * i / 40.0);
                first.Start = wasStart + by; first.End = wasEnd + by;
                Line2.InvalidateVisual(); w.UpdateLayout();
                Shot("403-drag");
                File.Copy(Path.Combine(outDir, "403-drag.png"), Path.Combine(drag, i.ToString("00") + ".png"), true);
            }
            first.Start = wasStart; first.End = wasEnd;
            ShotScale = 2.5;
            empty.Background = was;
            empty.Child.Visibility = Visibility.Visible;
            w.ShowStart(true); w.UpdateLayout(); Wait(250); Shot("401-start"); Call("HideStart");
            Languages(null);
            foreach (string[] p in new[] { new[] { "400-editor", "editor" }, new[] { "401-start", "start" }, new[] { "311-es-start", "es" }, new[] { "311-de-start", "de" }, new[] { "311-is-start", "is" } })
                File.Copy(Path.Combine(outDir, p[0] + ".png"), Path.Combine(to, "hi-" + p[1] + ".png"), true);
            ShotScale = 1.25;
        }

        /// <summary>Pictures of all other features for the trailer: the text effects as the preview draws them, and the windows.</summary>
        static void FeaturePictures(string to)
        {
            Surface.Now = Surface.All.First(x => x.Name == Surface.Start);
            Look.Apply(Look.Start.Background, Look.Start.Accent);
            AppSettings.Set("lastfiles", ""); AppSettings.Set("last", "");
            Console.WriteLine("  " + Presets.All.Length + " presets, " + SoundWords.All.Length + " sound words, " + C<ComboBox>("FontBox").Items.Count + " fonts, " + Look.Themes.Length + " themes, " + Surface.All.Length + " styles");
            string fx = Path.Combine(to, "fx");
            if (Directory.Exists(fx)) Directory.Delete(fx, true);
            Directory.CreateDirectory(fx);
            string[][] effects =
            {
                new[] { "Rainbow", "Okay, now say milk." }, new[] { "Sunset", "Like it's a disease." }, new[] { "Neon aqua", "Right, whole malk." }, new[] { "Shouting", "Mulk!" },
                new[] { "Glitch", "No, you're saying malk!" }, new[] { "Getting angry", "Why are you yelling at me?" }, new[] { "Ghost", "Sorry, Dad." }, new[] { "Hacker", "Milk. M-I-L-K." },
                new[] { "Party words", "Hey Josh, grab me a glass of malk." }, new[] { "Robot", "That's what he just said." }, new[] { "Whisper", "inside voices please." }, new[] { "Gold", "Yeah, in the fridge." }
            };
            PreviewView view = new PreviewView { Width = 1280, Height = 720 };
            view.Measure(new Size(1280, 720)); view.Arrange(new Rect(0, 0, 1280, 720));
            // The part of the picture with the subtitle in it, six times as big.
            Rect part = new Rect(320, 600, 640, 120);
            double Big = Film4K ? 10 : 5;
            for (int n = 0; n < effects.Length; n++)
            {
                SubDoc d = SubDoc.CreateNew();
                d.Lines.Clear();
                SubLine l = d.Add(0, 1080, "Default", effects[n][1]);
                Presets.Apply(d, new[] { l }, Presets.All.First(p => p.Name == effects[n][0]));
                view.SetLines(YouTubeConverter.Preview(YouTubeConverter.Prepare(d, d.Lines)));
                for (int i = 0; i < 65; i++)
                {
                    view.Time = i * 1000.0 / 60;
                    view.Redraw(true);
                    view.UpdateLayout();
                    DrawingVisual v = new DrawingVisual();
                    using (DrawingContext dc = v.RenderOpen()) dc.DrawRectangle(new VisualBrush(view) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = part, Stretch = Stretch.Fill }, null, new Rect(0, 0, part.Width, part.Height));
                    RenderTargetBitmap b = new RenderTargetBitmap((int)(part.Width * Big), (int)(part.Height * Big), 96 * Big, 96 * Big, PixelFormats.Pbgra32);
                    b.Render(v);
                    PngBitmapEncoder e = new PngBitmapEncoder();
                    e.Frames.Add(BitmapFrame.Create(b));
                    using (FileStream f = File.Create(Path.Combine(fx, n + "-" + i.ToString("00") + ".png"))) e.Save(f);
                    Tidy(i);
                }
            }
            Func<SubDoc> malk = () =>
            {
                SubDoc d = SubDoc.CreateNew();
                d.Lines.Clear();
                string red = @"{\c&H3B3BFF&}", orange = @"{\c&H1C9FFF&}";
                d.Add(985, 3253, "Default", red + "Hey Donovan, you got anything to drink?").Actor = "Josh";
                d.Add(2686, 4855, "Default", "Yeah, in the fridge.").Actor = "Donovan";
                d.Add(3988, 6156, "Default", orange + "Hey Josh, grab me a glass of malk.").Actor = "Person 3";
                d.Add(6156, 9426, "Default", red + "They don't have any malk, but I can get you some milk.").Actor = "Josh";
                d.Add(8659, 10928, "Default", "That's what he just said.").Actor = "Donovan";
                d.Add(9927, 11128, "Default", orange + "Yeah, I just want some malk.").Actor = "Person 3";
                d.Add(11128, 13764, "Default", red + "No, you're saying it wrong. You're saying MALK.").Actor = "Josh";
                d.Add(13764, 15733, "Default", red + "Like it's a disease.").Actor = "Josh";
                return d;
            };
            Border empty = C<Border>("NoVideo");
            Brush was = empty.Background;
            Action<string, Action> take = (name, how) =>
            {
                try { how(); } catch (Exception ex) { failed++; Console.WriteLine("FAIL  " + name + ": " + (ex.InnerException ?? ex).Message); }
                Wait(80);
            };
            Action<string, FrameworkElement> shot = (name, el) => { Shot("feature-" + name, el); File.Copy(Path.Combine(outDir, "feature-" + name + ".png"), Path.Combine(to, "f-" + name + ".png"), true); };
            Action<string> ready = name =>
            {
                Call("LoadDoc", malk(), null, null, null);
                empty.Background = new ImageBrush(BitmapFrame.Create(new Uri(Path.Combine(to, "frame.png")), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)) { Stretch = Stretch.UniformToFill };
                empty.Child.Visibility = Visibility.Collapsed;
                w.Width = 1320; w.Height = 830; w.UpdateLayout();
                C<ListView>("List").SelectedIndex = 3; w.Seek(8350); Wait(300);
                C<Button>("LinkBtn2").Visibility = Visibility.Collapsed;
            };
            ShotScale = 2.5;
            ready("");
            take("song", () => { Answer("Song", x => { shot("song", (FrameworkElement)x.Content); PressIn(x, "Close"); }); Click("SongBtn"); });
            take("speech", () => { Answer("Speech to text", x => { shot("speech", (FrameworkElement)x.Content); x.Close(); }); Click("SpeechBtn"); });
            take("sounds", () => { Click("SoundsBtn"); Wait(250); shot("sounds", (FrameworkElement)C<Popup>("SoundsPopup").Child); C<Popup>("SoundsPopup").IsOpen = false; });
            take("names", () => { Answer("Names", x => { shot("names", (FrameworkElement)x.Content); x.Close(); }); Click("NamesBtn"); });
            take("spelling", () => { Answer("Spelling", x => { shot("spelling", (FrameworkElement)x.Content); PressIn(x, "Close"); }); Click("SpellBtn"); });
            take("fix", () => { Answer("Fix", x => { shot("fix", (FrameworkElement)x.Content); PressIn(x, "Close"); }); Click("FixBtn"); });
            take("translate", () => { Answer("Translate", x => { shot("translate", (FrameworkElement)x.Content); PressIn(x, "Close"); }); Click("TranslateBtn"); });
            take("export", () => { Click("ExportBtn"); Wait(300); shot("export", (FrameworkElement)C<Popup>("ExportPopup").Child); C<Popup>("ExportPopup").IsOpen = false; });
            take("fonts", () =>
            {
                ComboBox fonts = C<ComboBox>("FontBox");
                Popup p = (Popup)fonts.Template.FindName("PART_Popup", fonts);
                Unseen(p);
                fonts.IsDropDownOpen = true; Wait(300); shot("fonts", (FrameworkElement)p.Child); fonts.IsDropDownOpen = false;
            });
            take("link", () =>
            {
                LinkWindow q = new LinkWindow("https://youtu.be/") { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
                if (Film4K) ShotScale = 6;
                q.Show(); Wait(200); shot("link", (FrameworkElement)q.Content); q.Close();
                ShotScale = 2.5;
            });
            take("find", () => { Click("FindBtn"); Wait(150); C<TextBox>("FindBox").Text = "malk"; Wait(250); shot("find", null); Click("FindCloseBtn"); });
            take("presets", () =>
            {
                Click("PresetsBtn");
                PresetPanel panel = (PresetPanel)Field("_presets");
                for (int i = 0; i < 300 && !panel.AllDrawn; i++) Wait(50);
                shot("presets", null); Click("PresetsBtn");
            });
            take("pick", () =>
            {
                SubDoc d = malk();
                d.Lines[2].Unsure = WordMark.Write(new[] { Mark(7, "milk=whisper.cpp+large-v3", "mulk=second try") });
                Call("LoadDoc", d, null, null, null); Wait(150); Click("CheckStartBtn"); Wait(250); shot("pick", null); Click("CheckCloseBtn");
            });
            take("badges", () =>
            {
                BadgeShelf();
                Surface.Now = Surface.All.First(x => x.Name == Surface.Start); Look.Apply(Look.Start.Background, Look.Start.Accent);
                File.Copy(Path.Combine(outDir, "261-badges.png"), Path.Combine(to, "f-badges.png"), true);
            });
            ShotScale = 1.5;
            string[][] looks = { new[] { "Liquid glass", "Midnight" }, new[] { "Neon", "Cyber" }, new[] { "Normal", "Light" }, new[] { "Bubbles", "Candy" } };
            for (int i = 0; i < looks.Length; i++)
            {
                string[] one = looks[i];
                int at = i;
                take("look", () =>
                {
                    Surface.Now = Surface.All.First(x => x.Name == one[0]);
                    Look.Theme t = Look.Themes.First(x => x.Name == one[1]);
                    Look.Apply(t.Background, t.Accent);
                    ready(""); shot("look-" + at, null);
                });
            }
            ShotScale = 1.25;
            empty.Background = was;
            empty.Child.Visibility = Visibility.Visible;
            Check("there is a picture of everything", new[] { "song", "speech", "sounds", "names", "spelling", "fix", "translate", "export", "fonts", "link", "find", "presets", "pick", "badges", "look-3" }.All(n => File.Exists(Path.Combine(to, "f-" + n + ".png"))));
        }

        /// <summary>More pictures for the trailer: the first words of it, the app while it writes, and all its looks.</summary>
        static void OpeningPictures(string to)
        {
            Action<string, string, string, int> draw = Letters(to, new Rect(320, 600, 640, 120));
            draw("plain", null, "Most subtitles look like this.", 1);
            draw("a", "Rainbow", "Yours don't.", 65); draw("b", "Fire", "Yours don't.", 34); draw("c", "Neon pink", "Yours don't.", 34); draw("d", "Shouting", "Yours don't.", 34);
            AppSettings.Set("lastfiles", ""); AppSettings.Set("last", "");
            string[] says = { "Hey Donovan, you got anything to drink?", "Yeah, in the fridge.", "Hey Josh, grab me a glass of malk.", "They don't have any malk, but I can get you some milk.", "That's what he just said.", "Yeah, I just want some malk.", "No, you're saying it wrong. You're saying MALK.", "Like it's a disease." }, who = { "Josh", "Donovan", "Person 3", "Josh", "Donovan", "Person 3", "Josh", "Josh" };
            long[] from = { 985, 2686, 3988, 6156, 8659, 9927, 11128, 13764 }, until = { 3253, 4855, 6156, 9426, 10928, 11128, 13764, 15733 };
            string[] tags = { @"{\c&H3B3BFF&}", "", @"{\c&H1C9FFF&}" };
            Border empty = C<Border>("NoVideo");
            Brush was = empty.Background;
            Action<int, bool, int> load = (many, colors, chosen) =>
            {
                SubDoc x = SubDoc.CreateNew();
                x.Lines.Clear();
                for (int i = 0; i < many; i++) x.Add(from[i], until[i], "Default", (colors ? tags[who[i] == "Josh" ? 0 : who[i] == "Donovan" ? 1 : 2] : "") + says[i]).Actor = who[i];
                Call("LoadDoc", x, null, null, null);
                empty.Background = new ImageBrush(BitmapFrame.Create(new Uri(Path.Combine(to, "frame.png")), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)) { Stretch = Stretch.UniformToFill };
                empty.Child.Visibility = Visibility.Collapsed;
                w.Width = 1320; w.Height = 830; w.UpdateLayout();
                if (many > 0) { C<ListView>("List").SelectedIndex = chosen; w.Seek(from[chosen] + 400); }
                Wait(250);
                C<Button>("LinkBtn2").Visibility = Visibility.Collapsed;
            };
            Surface.Now = Surface.All.First(x => x.Name == Surface.Start);
            Look.Apply(Look.Start.Background, Look.Start.Accent);
            ShotScale = 2.5;
            for (int i = 0; i <= 8; i++) { load(i, false, Math.Max(0, i - 1)); Shot("410-write"); File.Copy(Path.Combine(outDir, "410-write.png"), Path.Combine(to, "hi-write-" + i + ".png"), true); }
            ShotScale = Film4K ? 3 : 2;
            string[][] looks = { new[] { "Studio", "Studio" }, new[] { "Liquid glass", "Midnight" }, new[] { "Neon", "Cyber" }, new[] { "Normal", "Light" }, new[] { "Bubbles", "Candy" }, new[] { "Frosted glass", "Aurora" }, new[] { "Metal", "Black" }, new[] { "Normal", "Sunset" } };
            for (int i = 0; i < looks.Length; i++)
            {
                Surface.Now = Surface.All.First(x => x.Name == looks[i][0]);
                Look.Theme t = Look.Themes.First(x => x.Name == looks[i][1]);
                Look.Apply(t.Background, t.Accent);
                load(8, true, 3); Shot("411-look"); File.Copy(Path.Combine(outDir, "411-look.png"), Path.Combine(to, "hi-look-" + i + ".png"), true);
            }
            ShotScale = 1.25;
            empty.Background = was;
            empty.Child.Visibility = Visibility.Visible;
            Check("the pictures are there", File.Exists(Path.Combine(to, "hi-look-7.png")) && File.Exists(Path.Combine(to, "hi-write-8.png")));
        }

        /// <summary>One word of the video in several looks, for the start of the trailer.</summary>
        static void BurstPictures(string to)
        {
            Action<string, string, string, int> draw = Letters(to, new Rect(480, 645, 320, 60));
            draw("m0", "Rainbow", "Malk.", 34); draw("m1", "Neon pink", "Malk.", 34); draw("m2", "Fire", "Malk.", 40);
            Check("the pictures are there", File.Exists(Path.Combine(to, "fx", "m2-39.png")));
        }

        /// <summary>Draws letters the way the preview shows them, very big and with nothing behind them.</summary>
        static Action<string, string, string, int> Letters(string to, Rect part)
        {
            string fx = Path.Combine(to, "fx");
            Directory.CreateDirectory(fx);
            PreviewView view = new PreviewView { Width = 1280, Height = 720 };
            view.Measure(new Size(1280, 720)); view.Arrange(new Rect(0, 0, 1280, 720));
            return (name, preset, text, many) =>
            {
                SubDoc x = SubDoc.CreateNew();
                x.Lines.Clear();
                SubLine l = x.Add(0, 1080, "Default", text);
                if (preset != null) Presets.Apply(x, new[] { l }, Presets.All.First(p => p.Name == preset));
                view.SetLines(YouTubeConverter.Preview(YouTubeConverter.Prepare(x, x.Lines)));
                for (int i = 0; i < many; i++)
                {
                    view.Time = i * 1000.0 / 60; view.Redraw(true); view.UpdateLayout();
                    DrawingVisual v = new DrawingVisual();
                    using (DrawingContext dc = v.RenderOpen()) dc.DrawRectangle(new VisualBrush(view) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = part, Stretch = Stretch.Fill }, null, new Rect(0, 0, 640, 120));
                    int big = Film4K ? 2 : 1;
                    RenderTargetBitmap b = new RenderTargetBitmap(3840 * big, 720 * big, 576 * big, 576 * big, PixelFormats.Pbgra32);
                    b.Render(v);
                    PngBitmapEncoder e = new PngBitmapEncoder();
                    e.Frames.Add(BitmapFrame.Create(b));
                    using (FileStream f = File.Create(Path.Combine(fx, name + "-" + i.ToString("00") + ".png"))) e.Save(f);
                    Tidy(i);
                }
            };
        }

        /// <summary>Takes the pictures for "What's new" from the app itself.</summary>
        static void NewsPictures(string to)
        {
            Directory.CreateDirectory(to);
            AppSettings.Set("lastfiles", "");
            AppSettings.Set("last", "");
            Surface.Now = Surface.All.First(x => x.Name == Surface.Start);
            Look.Apply(Look.Start.Background, Look.Start.Accent);
            w.Width = 1320; w.Height = 830; w.UpdateLayout();
            w.ShowStart(false); w.UpdateLayout(); Wait(400);
            Shot("p-start"); Cut("p-start", Path.Combine(to, "start.png"), new Rect(0.1, 0.13, 0.8, 0.74), 900);
            Call("HideStart");
            // The left half of "browser.png". The right half is the window of the extension, from tools\extension\test.py.
            Click("ExportBtn"); Wait(300); Shot("p-export", (FrameworkElement)C<Popup>("ExportPopup").Child); C<Popup>("ExportPopup").IsOpen = false;
            Voiceover();
            Cut("503-voice-done", Path.Combine(to, "voice.png"), new Rect(0, 0.42, 1, 0.42), 900);
            string last = Path.Combine(outDir, "last files");
            Directory.CreateDirectory(last);
            Projects(last);
            Cut("302-projects", Path.Combine(to, "projects.png"), new Rect(0.13, 0.08, 0.74, 0.77), 900);
            // One line for each of the fourteen, the way YouTube shows them.
            string[] talk = { "Who wants pizza?", "Me!", "I do too.", "With pineapple!", "No way!", "Get out of my house.", "Fight, fight, fight!", "Guys, please.", "Can I have his piece?", "I ordered sushi.", "Best day ever.", "Who are you people?", "Just passing by.", "The pizza is cold." };
            UniformGrid crowd = new UniformGrid { Columns = 2, Width = 900, Height = 480, Background = Ui.Brush(Ui.Hex("#1B1B21")) };
            for (int i = 0; i < CrewPreset.People.Length; i++)
            {
                SubDoc one = SubDoc.CreateNew();
                one.Lines.Clear();
                one.Add(0, 1000, "Default", talk[i]);
                CrewPreset.Apply(one, one.Lines, CrewPreset.People[i], KaraokeMode.None);
                PreviewView v = new PreviewView { Width = 1280, Height = 720 };
                v.SetLines(YouTubeConverter.Preview(YouTubeConverter.Prepare(one, one.Lines)));
                v.Measure(new Size(1280, 720)); v.Arrange(new Rect(0, 0, 1280, 720)); v.Time = 500; v.Redraw(true); v.UpdateLayout();
                Rect all = VisualTreeHelper.GetDescendantBounds(v);
                double middle = all.IsEmpty ? 688 : all.Y + all.Height / 2;
                RenderTargetBitmap still = new RenderTargetBitmap(2560, 1440, 192, 192, PixelFormats.Pbgra32); still.Render(v);
                crowd.Children.Add(new System.Windows.Controls.Image { Source = new CroppedBitmap(still, new Int32Rect(830, Math.Max(0, Math.Min(1440 - 136, (int)(middle * 2) - 68)), 900, 136)), Stretch = Stretch.Uniform });
            }
            crowd.Measure(new Size(900, 480)); crowd.Arrange(new Rect(0, 0, 900, 480)); crowd.UpdateLayout();
            Shot("p-crew", crowd); Cut("p-crew", Path.Combine(to, "crew.png"), new Rect(0, 0, 1, 1), 900);
            OneColorForAll();
            Cut("270-color-all", Path.Combine(to, "color.png"), new Rect(0, 0.05, 0.705, 0.72), 900);
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            d.Add(0, 3000, "Default", "Welcome to the fight of your life!").Unsure = WordMark.Write(new[] { Mark(3, "flight=whisper.cpp+large-v3", "light=second try") });
            CrewPreset.Apply(d, d.Lines, CrewPreset.People[1], KaraokeMode.None);
            Call("LoadDoc", d, null, null, null); Wait(100);
            Click("CheckStartBtn"); Wait(200);
            Shot("p-pick"); Cut("p-pick", Path.Combine(to, "pick.png"), new Rect(0.15, 0.5, 0.56, 0.28), 900);
            BadgeShelf();
            Cut("261-badges", Path.Combine(to, "badges.png"), new Rect(0, 0, 1, 0.93), 900);
            Call("LoadDoc", SubDoc.CreateNew(), null, null, null);
            Answer("I have an idea", x => { Inside<TextBox>(x).First().Text = "A button that makes everything sparkle!"; Wait(60); Shot("p-idea", (FrameworkElement)x.Content); x.Close(); });
            Click("IdeaBtn");
            Cut("p-idea", Path.Combine(to, "ideas.png"), new Rect(0, 0, 1, 1), 900);
            Studio();
            Cut("320-studio", Path.Combine(to, "look.png"), new Rect(0, 0, 1, 1), 900);
            // In the new look too, and without the names of the files from the tests.
            Surface.Now = Surface.All.First(x => x.Name == Surface.Start);
            Look.Apply(Look.Start.Background, Look.Start.Accent);
            AppSettings.Set("lastfiles", ""); AppSettings.Set("last", "");
            Languages(null);
            Cut("311-es-start", Path.Combine(to, "speak.png"), new Rect(0.1, 0.13, 0.8, 0.74), 900);
        }

        /// <summary>The report about a mistake, without anything private in it.</summary>
        static void Bugs()
        {
            MethodInfo clean = typeof(BugReport).GetMethod("Clean", BindingFlags.NonPublic | BindingFlags.Static);
            Func<string, string> c = t => (string)clean.Invoke(null, new object[] { t, "Annika", "GAMING-PC" });
            string[][] cases =
            {
                new[] { @"Could not find 'C:\Users\Annika\Videos\My secret video.mp4'.", "Could not find '(a file).mp4'." }, new[] { @"D:\Stuff\folder is gone", "(a folder)" }, new[] { @"\\server\share\Holiday 2025\x.MKV here", "(a file).mkv" },
                new[] { @"The file 'C:\Users\Annika\Bob's party.mp4' is used by another program.", "The file '(a file).mp4' is used by another program." },
                new[] { SpeechTools.Root + @"\models\ggml-small.bin was bad", @"%APP%\models\ggml-small.bin was bad" }, new[] { "Hello annika on gaming-pc, or Annikasson", "Hello (name) on (name), or Annikasson" },
                new[] { "See https://example.com/users/annika?key=123 and me.you+x@mail.example.org", "See https://example.com/... and (mail)" }, new[] { "at 12:30 it said 3/4 and a/b", "at 12:30 it said 3/4 and a/b" }, new[] { "C:/Users/Annika/Desktop/a b.srt", "(a file).srt" }
            };
            foreach (string[] x in cases) Check("private: " + x[1], c(x[0]) == x[1], c(x[0]));
            string log = Log.FileName, report = null, state = null;
            Log.FileName = Path.Combine(outDir, "bug log.txt");
            File.WriteAllLines(Log.FileName, Enumerable.Range(0, 300).Select(i => "2026-12-26 10:00:00 v2.0 line " + i).Concat(new[] { @"Opening: System.IO.IOException: The file 'C:\Users\" + Environment.UserName + @"\Desktop\Private thing.mp4' is busy", new string('x', 3000) }));
            bool one = false;
            Answer("Report a bug", x =>
            {
                TextBox[] boxes = Inside<TextBox>(x).ToArray();
                boxes[0].Text = "I clicked Magic and it stopped.";
                Wait(50);
                report = ((BugWindow)x).Report;
                one = boxes[1].IsReadOnly && boxes[1].Text == report;
                Shot("290-bug", (FrameworkElement)x.Content);
                x.Close();
            });
            Click("BugBtn");
            Check("the report says what happened and on which PC", report != null && one && report.StartsWith("What went wrong:\r\nI clicked Magic and it stopped.") && report.Contains("App: " + Setup.Version) && Regex.IsMatch(report, @"PC: Windows 1\d") && Regex.IsMatch(report, @"Graphics: \w+") && report.Contains("models: "), report);
            Check("only the newest part of the log", report.Contains("line 299") && !report.Contains("line 100\r") && report.Contains("(a file).mp4") && report.Contains("xxx...") && report.Length < 30000, report.Length.ToString());
            Check("nothing private is in it", !report.Contains("Private thing") && !Regex.IsMatch(report, @"(?<!\w)" + Regex.Escape(Environment.UserName) + @"(?!\w)", RegexOptions.IgnoreCase) && !Regex.IsMatch(report, Regex.Escape(Environment.MachineName), RegexOptions.IgnoreCase) && !report.Contains(@"C:\"));
            File.Delete(Log.FileName);
            Answer("Report a bug", x => { state = ((BugWindow)x).Report; x.Close(); });
            Click("BugBtn");
            Check("also without a log", state.Contains("Nothing went wrong before.") && state.Contains("(nothing written)"), state);
            Log.FileName = log;
        }

        /// <summary>Typing the right word in the Spelling window.</summary>
        static void TypeWords()
        {
            if (Speller.Best("en") == null) { Console.WriteLine("  no English spell checker here"); return; }
            Check("Windows doesn't know the names of this test", Speller.For(Speller.Best("en")).Check("Yahi and Tabongo and Jibibi").Count == 3);
            string kept = Doc.ToAss();
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            string[] text = { "Yahi, come here!", "Where is Jibibi?", "JBIBI, NO!", "Jbibi and {\\c&H0000FF&}Jabebe{\\c} are gone", "This is Jabebe's hat", "My frend Tabongo", "Yahi and Yahi" };
            for (int i = 0; i < text.Length; i++) d.Add(i * 2000, i * 2000 + 1800, "Default", text[i]);
            Call("LoadDoc", d, null, null, null);
            Wait(80);
            string before = Doc.ToAss(), note = null, button = null, ideas = null, first = null, hint = null;
            bool moved = false, last = true;
            Action<string> press = answer => Answer("Spelling", y =>
            {
                Dictionary<string, WordBox> all = Inside<DockPanel>(y).Where(r => r.Tag is string).ToDictionary(r => (string)r.Tag, r => r.Children.OfType<WordBox>().First());
                if (answer == "look")
                {
                    first = string.Join(" ", all.Select(b => b.Key + "=" + b.Value.Value));
                    hint = string.Join("|", Inside<TextBlock>(all["Yahi"]).Where(t => t.IsVisible).Select(t => t.Text));
                    note = string.Join(" ", Inside<TextBlock>(y).Select(t => t.Text));
                    // Really typing: into the text box.
                    Inside<TextBox>(all["Jibibi"]).First().Text = "Jababa";
                    Inside<TextBox>(all["Jabebe"]).First().Text = " Jababa ";
                    ideas = string.Join(", ", all["Jbibi"].Ideas());
                    all["Jbibi"].Value = "Jababa";
                    all["Yahi"].Value = "It is right, remember it";
                    Inside<TextBox>(all["Tabongo"]).First().Text = "Mister Tabongo";
                    foreach (string k in all.Keys.Where(k => k.StartsWith("Jabebe'") || k == "JBIBI").ToList()) all[k].Value = "Leave it";
                    y.UpdateLayout();
                    button = Inside<Button>(y).Select(b => b.Content as string).First(c => c != null && c.StartsWith("Fix"));
                    moved = all.Values.First().Next(); last = all.Values.Last().Next();
                    Shot("280-type-words", (FrameworkElement)y.Content);
                    PressIn(y, button);
                }
                else { note = string.Join(" ", all.Keys); PressIn(y, "Close"); }
            });
            press("look");
            Click("SpellBtn");
            Check("names are left alone at first, and a small mistake has an idea", first.Contains("Yahi=Leave it") && first.Contains("Jibibi=Leave it") && first.Contains("frend=friend"), first);
            Check("the box says that you can type", hint != null && hint.Contains("Leave it, or type a word") && note.Contains("You can type the right word yourself."), hint);
            Check("a typed word is an idea for the others", ideas.StartsWith("Jababa") && ideas.EndsWith("Leave it, It is right, remember it") && ideas.Split(new[] { "Jababa" }, StringSplitOptions.None).Length == 2, ideas);
            Check("the button counts them", button == "Fix 6 words", button);
            Check("Enter goes to the next one, and at the end to the button", moved && !last);
            string all2 = string.Join(" | ", Doc.Lines.Select(l => Util.StripTags(l.Text)));
            Check("all of them are written like that", all2 == "Yahi, come here! | Where is Jababa? | JBIBI, NO! | Jababa and Jababa are gone | This is Jababa's hat | My friend Mister Tabongo | Yahi and Yahi", all2);
            Check("the color stays on the name", RichLine.Parse(Doc.Lines[3].Text, Doc.Lines[3].StyleObject, 1800).Runs.Any(r => r.T == "Jababa" && r.Text != null), Doc.Lines[3].Text);
            Check("typed names are remembered", MyWords.Has("Jababa") && MyWords.Has("Yahi") && MyWords.Has("Tabongo") && !MyWords.Has("Mister"));
            press("again");
            Click("SpellBtn");
            Check("so they are no mistakes the next time", !note.Contains("Jababa") && !note.Contains("Yahi") && !note.Contains("Tabongo"), note);
            w.Undo();
            Check("one undo", Doc.ToAss() == SubDoc.ParseAss(before).ToAss(), string.Join(" | ", Doc.Lines.Select(l => l.Text)));
            // A becomes B, and B becomes C.
            d = SubDoc.CreateNew();
            d.Lines.Clear();
            d.Add(0, 1000, "Default", "Jibibi and Jabebe and Keem");
            Call("LoadDoc", d, null, null, null);
            w.FixSpelling(new Dictionary<string, string> { { "Jibibi", "Jabebe" }, { "Jabebe", "Keem" }, { "Keem", "Yahi" } });
            Check("one after the other in the right order", Doc.Lines[0].Text == "Jabebe and Keem and Yahi", Doc.Lines[0].Text);
            // Somebody deletes the file with the own words while the app is open. The text box is switched off and on without any subtitles.
            MyWords.Add("Jababa"); Call("LoadWords");
            File.Delete(MyWords.FileName); MyWords.ReadAgain();
            bool fine = true;
            try
            {
                foreach (int n in new[] { 0, 1 })
                {
                    C<ListView>("List").SelectAll(); Call("DeleteLines"); Wait(60);
                    fine &= !C<FrameworkElement>("Editor").IsEnabled;
                    Call("AddLine", 1000.0); Wait(60);
                    fine &= C<FrameworkElement>("Editor").IsEnabled;
                }
            }
            catch (TargetInvocationException ex) { fine = false; Console.WriteLine("  " + ex.InnerException.Message); }
            Check("without the file with the own words everything goes on", fine);
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        static Color ColorOf(int line, int letter = 0)
        {
            SubLine l = Doc.Lines[line];
            RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
            foreach (RunFmt x in r.Runs) { if (letter < x.T.Length) return x.Text ?? l.StyleObject.Primary; letter -= x.T.Length; }
            return Colors.Transparent;
        }
        static string Hex(int line, int letter = 0) { Color c = ColorOf(line, letter); return c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }
        static string AllHex() { return string.Join(" ", Enumerable.Range(0, Doc.Lines.Count).Select(i => Hex(i))); }

        /// <summary>One picked color for everything a person says, or for all subtitles in the same color.</summary>
        /// <summary>A picture for a bug report: only the app is in it, parts can be covered, and the clipboard gets it.</summary>
        static void PictureOfTheApp()
        {
            Action<object> put = AppPicture.ToClipboard;
            List<IDataObject> got = new List<IDataObject>();
            AppPicture.ToClipboard = o => got.Add((IDataObject)o);
            try
            {
                foreach (bool idea in new[] { false, true })
                {
                    BugWindow b = new BugWindow(idea) { WindowStartupLocation = WindowStartupLocation.Manual, Left = w.Left + 60, Top = w.Top + 40, ShowActivated = false };
                    b.Show(); Wait(150);
                    Func<string, Button> find = t => Inside<Button>(b).First(q => q.Content as string == t);
                    Action<string> press = t => find(t).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Func<string> says = () => string.Join(" ", Inside<TextBlock>(b).Where(t => t.IsVisible).Select(t => t.Text));
                    Check("no picture without a click", b.Picture == null && find("Add a picture of the app").IsVisible && !find("Copy the picture").IsVisible);
                    if (!idea) Check("without a picture the subtitles aren't in it", says().Contains("Your subtitles aren't in it"));
                    press("Add a picture of the app"); Wait(200);
                    System.Windows.Media.Imaging.BitmapSource pic = b.Picture;
                    FrameworkElement inside = (FrameworkElement)w.Content;
                    Point size = (Point)(inside.PointToScreen(new Point(inside.ActualWidth, inside.ActualHeight)) - inside.PointToScreen(new Point()));
                    double k = Math.Min(1, 2560 / size.X);
                    Check("the picture has the size of the app", pic != null && Math.Abs(pic.PixelWidth - size.X * k) < 3 && Math.Abs(pic.PixelHeight - size.Y * k) < 3 && pic.Format == PixelFormats.Bgr32, pic == null ? "none" : pic.PixelWidth + "x" + pic.PixelHeight + " " + size);
                    int colors = ColorsIn(pic, new Int32Rect(0, 0, pic.PixelWidth, pic.PixelHeight));
                    Check("the app is really in it", colors > 40, colors.ToString());
                    Check("it says what can be seen", says().Contains("can see your subtitles") && !says().Contains("Your subtitles aren't in it") && !find("Add a picture of the app").IsVisible);
                    Check("it fits on a small screen", b.ActualHeight < 740, b.ActualHeight.ToString());
                    if (idea) { press("Remove"); Check("and it can go away again", b.Picture == null && find("Add a picture of the app").IsVisible); b.Close(); continue; }
                    Shot("731-picture", (FrameworkElement)b.Content);
                    File.WriteAllBytes(Path.Combine(outDir, "732-picture-of-the-app.png"), AppPicture.Png(pic));
                    press("Copy the picture");
                    Check("the clipboard gets the picture", got.Count == 1 && got[0].GetDataPresent(DataFormats.Bitmap) && got[0].GetDataPresent("PNG") && !got[0].GetDataPresent(DataFormats.UnicodeText) && says().Contains("The picture is copied!"));
                    press("Copy the report");
                    Check("and the text by itself", got.Count == 2 && (string)got[1].GetData(DataFormats.UnicodeText) == b.Report && !got[1].GetDataPresent(DataFormats.Bitmap) && says().Contains("Copy the picture\""));
                    // Covering a part. A click alone and what was undone don't count.
                    Int32Rect corner = new Int32Rect(20, 20, pic.PixelWidth / 4, pic.PixelHeight / 4);
                    int before = ColorsIn(pic, corner);
                    Action<Action<CoverWindow>> cover = how => { Answer("Hide something", y => how((CoverWindow)y)); press("Hide something"); Wait(80); };
                    BindingFlags f = BindingFlags.NonPublic | BindingFlags.Instance;
                    Action<CoverWindow, Point, Point> drag = (y, from, to) => { typeof(CoverWindow).GetMethod("Begin", f).Invoke(y, new object[] { from }); typeof(CoverWindow).GetMethod("To", f).Invoke(y, new object[] { to }); typeof(CoverWindow).GetMethod("End", f).Invoke(y, null); };
                    Action<CoverWindow, string> hit = (y, t) => Inside<Button>(y).First(q => q.Content as string == t).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    cover(y => { drag(y, new Point(5, 5), new Point(6, 6)); hit(y, "Done"); });
                    Check("a click alone covers nothing", b.Picture == pic);
                    cover(y => { drag(y, new Point(0, 0), new Point(9999, 9999)); hit(y, "Undo"); hit(y, "Done"); });
                    Check("undo takes it away", b.Picture == pic);
                    cover(y => { drag(y, new Point(0, 0), new Point(9999, 9999)); hit(y, "Cancel"); });
                    Check("cancel changes nothing", b.Picture == pic);
                    cover(y =>
                    {
                        double s = (double)typeof(CoverWindow).GetField("_k", f).GetValue(y);
                        // From the bottom right to the top left, because people do that too.
                        drag(y, new Point((corner.X + corner.Width) * s + 2, (corner.Y + corner.Height) * s + 2), new Point(corner.X * s - 2, corner.Y * s - 2));
                        Wait(60); Shot("733-hide", (FrameworkElement)y.Content); hit(y, "Done");
                    });
                    Check("what is covered is gone, the rest stays", before > 3 && b.Picture != pic && ColorsIn(b.Picture, corner) == 1 && ColorsIn(b.Picture, new Int32Rect(pic.PixelWidth / 2, 0, pic.PixelWidth / 2, pic.PixelHeight)) > 20 && b.Picture.PixelWidth == pic.PixelWidth, before + " " + ColorsIn(b.Picture, corner));
                    b.Close();
                }
                // Every language, with all the buttons.
                string owner = Home.Owner;
                Home.Owner = "octocat";
                foreach (string[] l in Lang.All)
                {
                    Lang.Use(l[0]);
                    List<string> gone = new List<string>();
                    Lang.Seen = (t, found) => { if (!found && !gone.Contains(t)) gone.Add(t); };
                    foreach (bool idea in new[] { false, true })
                    {
                        BugWindow b = new BugWindow(idea) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
                        b.Show(); b.Picture = AppPicture.Take(b); Wait(200);
                        FrameworkElement all = (FrameworkElement)b.Content;
                        List<string> outside = Inside<Button>(b).Where(q => q.IsVisible && (q.TranslatePoint(new Point(), all).X < -1 || q.TranslatePoint(new Point(q.ActualWidth, 0), all).X > all.ActualWidth + 1)).Select(q => q.Content as string).ToList();
                        Check(l[1] + ": all buttons fit", outside.Count == 0 && TooLong(all).Count == 0, string.Join(" | ", outside.Concat(TooLong(all))));
                        if (!idea) Shot("734-" + l[0], all);
                        b.Close();
                    }
                    CoverWindow c = new CoverWindow(AppPicture.Take()) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
                    c.Show(); Wait(80); c.Close();
                    Lang.Seen = null;
                    if (l[0] != "en") Check(l[1] + ": the picture speaks it", !gone.Any(t => Regex.IsMatch(t, "picture|Drag|Undo|Hide|taken out")), string.Join(" | ", gone.Take(20)));
                }
                Lang.Use("en");
                Home.Owner = owner;
                // Windows sometimes says that a picture from the clipboard is see-through everywhere.
                byte[] clear = { 10, 20, 200, 0, 10, 20, 200, 0 }, back = new byte[8];
                AppPicture.Solid(System.Windows.Media.Imaging.BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, clear, 8)).CopyPixels(back, 8, 0);
                Check("a pasted picture isn't black", back[0] == 10 && back[1] == 20 && back[2] == 200);
            }
            finally { AppPicture.ToClipboard = put; }
        }

        /// <summary>How many colors there are in a part of a picture.</summary>
        static int ColorsIn(System.Windows.Media.Imaging.BitmapSource b, Int32Rect part)
        {
            int[] all = new int[part.Width * part.Height];
            b.CopyPixels(part, all, part.Width * 4, 0);
            return all.Select(c => c & 0xFFFFFF).Distinct().Count();
        }

        /// <summary>When the app has a home on GitHub: updates come from there, and somebody can write down a bug or an idea there.</summary>
        static void OnGitHub()
        {
            string owner = Home.Owner, folder = Updates.Folder, source = Updates.SourceFile;
            Home.Owner = ""; Updates.Folder = Path.Combine(outDir, "no updates"); Updates.SourceFile = Path.Combine(outDir, "no source.txt");
            if (Directory.Exists(Updates.Folder)) Directory.Delete(Updates.Folder, true);
            Func<bool, BugWindow> open = idea => { BugWindow b = new BugWindow(idea) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false }; b.Show(); Wait(150); return b; };
            Func<Window, Button> send = b => Inside<Button>(b).First(q => q.Content as string == "Copy it and open GitHub");
            BugWindow w1 = open(false);
            Check("without a home nothing goes to the internet", Updates.Source == Updates.Folder && !Updates.IsOnline && !send(w1).IsVisible);
            w1.Close();
            Home.Owner = "octocat";
            Check("updates come from the last release", Updates.Source == "https://github.com/octocat/ColorSubs/releases/latest/download" && Updates.IsOnline);
            Directory.CreateDirectory(Updates.Folder); File.WriteAllText(Path.Combine(Updates.Folder, "update.json"), "{}");
            Check("but versions from this PC go first", Updates.Source == Updates.Folder && !Updates.IsOnline);
            opened.Clear();
            Action<object> put = AppPicture.ToClipboard;
            AppPicture.ToClipboard = delegate { };
            BugWindow w2 = open(true);
            Inside<TextBox>(w2).First(t => !t.IsReadOnly).Text = "My secret idea";
            Shot("730-github", (FrameworkElement)w2.Content);
            Check("it says that everybody can read it there", Inside<TextBlock>(w2).Any(t => t.Text.Contains("On GitHub everybody can read it")));
            send(w2).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Wait(100);
            Check("the page opens, and what they wrote isn't in its address", opened.Count == 1 && opened[0] == "https://github.com/octocat/ColorSubs/issues/new?template=idea.yml", string.Join(" ", opened));
            w2.Close();
            AppPicture.ToClipboard = put;
            Directory.Delete(Updates.Folder, true);
            Home.Owner = owner; Updates.Folder = folder; Updates.SourceFile = source;
        }

        /// <summary>The title and the description: written once, translated together with the subtitles or alone, and sent to the browser.</summary>
        static void AroundTheVideo()
        {
            if (Directory.Exists(BrowserLink.Folder)) Directory.Delete(BrowserLink.Folder, true);
            opened.Clear();
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            for (int i = 0; i < 4; i++) d.Add(i * 2000, i * 2000 + 1500, "Default", (i % 2 == 1 ? @"{\c&HFFB533&}" : @"{\c&H3B3BFF&}") + "Where is the milk?").Actor = i % 2 == 1 ? "Bob" : "MALK";
            d.Language = "en";
            Call("LoadDoc", d, null, "Milk film", null);
            Func<Window, string, TextBox> field = (x, n) => Inside<TextBox>(x).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == n);
            Answer("Title and description", x =>
            {
                Check("without a title there is nothing to translate", !Inside<Button>(x).First(b => b.Content as string == "In many languages").IsEnabled);
                field(x, "Title").Text = "Where is the milk? | MALK";
                field(x, "Description").Text = "This is my new video.\r\nhttps://example.com/milk";
                PressIn(x, "+ Turn on the subtitles"); PressIn(x, "+ Who has which color");
                x.UpdateLayout(); Shot("710-page", (FrameworkElement)x.Content);
                PressIn(x, "Done");
            });
            Click("ExportBtn"); Wait(200); Shot("711-export", (FrameworkElement)C<Popup>("ExportPopup").Child); Click("VideoPageBtn"); Wait(200);
            VideoPage page = VideoPage.Of(Doc);
            Check("the file keeps title and description, with both lines", page.Title == "Where is the milk? | MALK" && page.About == "\U0001F3A8 Turn on subtitles to see the colors!\n\nThis is my new video.\nhttps://example.com/milk\n\nWho has which color:\n\U0001F534 MALK\n\U0001F535 Bob", page.About);
            w.Undo();
            Check("undo takes them back", VideoPage.Of(Doc).IsEmpty);
            w.Redo();
            Check("and redo brings them again", VideoPage.Of(Doc).About == page.About);
            if (!Translator.HasModel) return;

            string many = Path.Combine(outDir, "page many");
            if (Directory.Exists(many)) Directory.Delete(many, true);
            string off = AppSettings.Get("languagesoff", "");
            Action<Action<Window>> all = more => Answer("Translate to all languages", x =>
            {
                PressIn(x, "None");
                foreach (string l in new[] { "Spanish", "German" }) { CheckBox c = Inside<CheckBox>(x).First(b => b.Content as string == l); c.IsChecked = true; c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
                Inside<TextBox>(x).First(b => b.IsVisible).Text = many;
                more(x);
                x.UpdateLayout(); Shot("712-many", (FrameworkElement)x.Content);
                PressIn(x, Inside<Button>(x).Select(b => b.Content as string).First(c => c.StartsWith("Translate")));
            });
            Func<Window, string, CheckBox> tick = (x, n) => Inside<CheckBox>(x).First(b => b.Content as string == n);
            // Only the titles, for somebody whose subtitles are on YouTube already. The extension is still the old one.
            Directory.CreateDirectory(BrowserLink.Folder); File.WriteAllText(Path.Combine(BrowserLink.Folder, "extension.txt"), "1.1.0");
            bool old = false, wait = false;
            Answer("Title and description", x => PressIn(x, "In many languages"));
            all(x => Check("only the titles are ticked", tick(x, "The subtitles").IsChecked == false && tick(x, "The title and the description of the video").IsChecked == true));
            Answer("Your extension needs its update", x => { old = true; PressIn(x, "Not now"); }, 300);
            Answer("Your titles are waiting in your browser", x => { wait = true; PressIn(x, "Done"); }, 300);
            Click("VideoPageBtn"); Wait(300);
            List<Parcel> list = BrowserLink.List();
            Check("the titles wait for the browser, all languages in one", old && wait && list.Count == 1 && list[0].Kind == "titles" && list[0].Name == "Milk film", list.Count + " " + old + wait);
            string json = File.ReadAllText(Path.Combine(BrowserLink.Folder, "waiting", list[0].Id + ".ytt"));
            Dictionary<string, object>[] got = ((object[])((Dictionary<string, object>)new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(json))["titles"]).Cast<Dictionary<string, object>>().ToArray();
            Func<string, string, string> of = (l, k) => (string)got.First(g => (string)g["language"] == l)[k];
            Check("in good words", got.Length == 2 && of("es", "title").ToLower().Contains("leche") && of("de", "title").ToLower().Contains("milch") && of("es", "title").EndsWith("| MALK"), of("es", "title") + " / " + of("de", "title"));
            Check("links and the list of colors stay", of("de", "about").StartsWith("\U0001F3A8 Schalte die Untertitel ein") && of("de", "about").Contains("\nhttps://example.com/milk\n") && of("de", "about").EndsWith("Wer hat welche Farbe:\n\U0001F534 MALK\n\U0001F535 Bob"), of("de", "about"));
            Check("and there is a file to read, but no subtitles", File.ReadAllText(Path.Combine(many, "Titles and descriptions.txt")).Contains("=== German ===") && Directory.GetFiles(many, "*", SearchOption.AllDirectories).Length == 1);
            // The old extension doesn't hear about them, and the new one does.
            Func<string, string> hello = v =>
            {
                byte[] b = System.Text.Encoding.UTF8.GetBytes("{\"do\":\"hello\",\"version\":\"" + v + "\"}");
                MemoryStream i = new MemoryStream(BitConverter.GetBytes(b.Length).Concat(b).ToArray()), o = new MemoryStream();
                BrowserLink.Talk(i, o, 50);
                return System.Text.Encoding.UTF8.GetString(o.ToArray());
            };
            Check("only an extension that knows titles hears about them", !hello("1.1.0").Contains("Milk film") && hello("1.2.0").Contains("\"kind\":\"titles\""));

            // Subtitles and titles together.
            foreach (Parcel p in list) BrowserLink.Drop(p.Id);
            AppSettings.Set("sendall", "1");
            all(x => Check("both are ticked", tick(x, "The subtitles").IsChecked == true && tick(x, "The title and the description of the video").IsChecked == true));
            Answer("Your subtitles are waiting in your browser", x => PressIn(x, "Done"), 300);
            Click("SendYouTubeBtn"); Wait(300);
            list = BrowserLink.List();
            Check("subtitles in three languages and the titles", string.Join(" ", list.Select(p => p.Kind + p.Language).OrderBy(l => l)) == "de en es titles", string.Join(" ", list.Select(p => p.Kind + p.Language)));
            AppSettings.Set("sendall", "0"); AppSettings.Set("languagesoff", off);
            BrowserLink.Set(false);
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(BrowserLink.KeyRoot.TrimEnd('\\'), false);
            Directory.Delete(BrowserLink.Folder, true);
        }

        /// <summary>A subtitle that moves along with something in the video: from the click to the file for YouTube.</summary>
        static void FollowSomebody()
        {
            string film = Path.Combine(outDir, "follow.mp4");
            // A colorful box goes to the right and down over a gray pattern, and is gone after 3.2 seconds.
            RunTool("ffmpeg", "-hide_banner -loglevel error -y -f lavfi -i \"cellauto=s=640x360:rule=110:r=30,trim=end_frame=1,loop=-1:1,eq=contrast=0.35,trim=duration=5\" -f lavfi -i \"testsrc2=size=90x90:rate=30,trim=end_frame=1,loop=-1:1,trim=duration=5\" -filter_complex \"[0][1]overlay=x='80+90*t':y='60+40*t':enable='lt(t,3.2)'\" -t 5 -pix_fmt yuv420p -c:v libx264 -crf 18 \"" + film + "\"");
            Check("there is a film to follow", File.Exists(film));
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            d.Add(500, 2500, "Default", "I am here"); d.Add(2600, 4500, "Default", "And now?"); d.Add(4600, 4900, "Default", "The end");
            Call("LoadDoc", d, null, "Follow me", null);
            Button b = C<Button>("FollowBtn");
            Call("Select", (object)new[] { Doc.Lines[0] }); Wait(100);
            // Without a video there is nothing to look at.
            string said = null, open = (string)Field("_mediaPath");
            Call("ForgetVideo"); Wait(200);
            Answer("This needs the video", x => { said = x.Title; PressIn(x, "OK"); });
            Click("FollowBtn"); Wait(300);
            Check("without a video it says what it needs", said != null && b.Content as string == "Follow");
            w.LoadVideo(film);
            FieldInfo has = typeof(MainWindow).GetField("_hasVideo", BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < 100 && !(bool)has.GetValue(w); i++) Wait(100);
            PreviewView view = C<PreviewView>("Preview");
            Func<bool> busy = () => (bool)typeof(MainWindow).GetProperty("IsFollowing", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w, null);
            Action<double, double> pick = (px, py) => { Call("StartFollow", new Point(px, py)); for (int i = 0; i < 200 && busy(); i++) Wait(50); Wait(150); };
            Call("Seek", 1000.0); Wait(300);
            Click("FollowBtn");
            Check("it asks for a click on the video", view.Picks && C<Border>("FollowPill").IsVisible && b.Content as string == "Cancel");
            Shot("720-follow-ask");
            Click("FollowBtn");
            Check("and it can be called off", !view.Picks && !C<Border>("FollowPill").IsVisible && b.Content as string == "Follow" && !busy());

            // The box is at 80+90+45 of 640 and 60+40+45 of 360 after one second.
            string before = Doc.ToAss();
            Click("FollowBtn"); pick(215 / 640.0, 145 / 360.0);
            Track t = Track.Of(Doc.Lines[0]);
            Check("it has found a way", t != null && t.Home == 1000 && b.Content as string == "Stop following", Doc.Lines[0].Effect);
            if (t == null) return;
            double[] a = t.Away(2400), c = t.Away(600);
            Check("and it is the way of the box", Math.Abs(a[0] - 90 * 1.4 / 6.4) < 0.5 && Math.Abs(a[1] - 40 * 1.4 / 3.6) < 0.6 && Math.Abs(c[0] + 90 * 0.4 / 6.4) < 0.5 && Math.Abs(c[1] + 40 * 0.4 / 3.6) < 0.6, string.Join(" ", a.Concat(c).Select(v => v.ToString("0.00"))));
            FieldInfo blocks = typeof(PreviewView).GetField("_blocks", BindingFlags.NonPublic | BindingFlags.Instance);
            Func<double, Point> shown = ms => { Call("Seek", ms); Wait(250); Rect r = ((List<Rect>)blocks.GetValue(view)).FirstOrDefault(); return new Point((r.X + r.Width / 2) / view.ActualWidth * 100, (r.Y + r.Height / 2) / view.ActualHeight * 100); };
            Point p1 = shown(1000), p2 = shown(2400);
            Check("it comes right above the box", Math.Abs(p1.X - 215 / 6.4) < 1 && Math.Abs(p1.Y - (145 / 3.6 - 13)) < 1.5, p1.ToString());
            Check("the preview shows it moving", Math.Abs(p2.X - p1.X - a[0]) < 0.6 && Math.Abs(p2.Y - p1.Y - a[1]) < 0.8, p1 + " -> " + p2);
            Shot("721-follow");
            // Closer or farther away: the distance changes, and the way stays.
            Check("it can be dragged", (bool)typeof(MainWindow).GetMethod("StartDrag", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(w, null));
            Call("DragTo", new Vector(-0.1, 0.2));
            typeof(MainWindow).GetField("_dragOrigin", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, null); Call("LoadEditor"); Call("Commit", new object[] { null }); Call("RunPreview"); Wait(300);
            Point p3 = shown(2400), p4 = shown(1000);
            Check("dragging moves the whole way", Math.Abs(p3.X - p2.X + 10) < 1.2 && Math.Abs(p3.Y - p2.Y - 20) < 1.5 && Math.Abs(p4.X - p1.X + 10) < 1.2, p2 + " -> " + p3);
            Call("ApplyCrew", CrewPreset.People[0]); Wait(100);
            Check("a color doesn't take it away from its place", Track.Has(Doc.Lines[0]) && Math.Abs(shown(2400).X - p3.X) < 1.5);
            // Far to the left and out of the picture: it stays where everybody can read it.
            string kept = Doc.Lines[0].Effect;
            Doc.Lines[0].Effect = "follow 1000 500:40:40 1000:33:40 1500:0:40 2500:-60:140"; Call("RunPreview"); Wait(300);
            Call("Seek", 2400.0); Wait(250); Rect all4 = ((List<Rect>)blocks.GetValue(view)).First();
            Check("it never leaves the picture", all4.X >= 0 && all4.Bottom <= view.ActualHeight + 1 && all4.X < view.ActualWidth * 0.06 && all4.Bottom > view.ActualHeight * 0.9, all4 + " in " + view.ActualWidth + "x" + view.ActualHeight);
            Doc.Lines[0].Effect = kept; Call("RunPreview"); Wait(300);
            // The file: many short pieces, and together they are as long as the subtitle.
            string ytt = Path.Combine(outDir, "follow.ytt");
            YouTubeConverter.Export(YouTubeConverter.Prepare(Doc, Doc.Lines), ytt);
            List<Match> all = Regex.Matches(File.ReadAllText(ytt), "<p t=\"(\\d+)\" d=\"(\\d+)\"[^>]*>(.*?)</p>").Cast<Match>().Where(m => m.Groups[3].Value.Contains("here")).ToList();
            Check("YouTube gets it in many little steps without a hole", all.Count > 40 && all.Zip(all.Skip(1), (m, n) => int.Parse(m.Groups[1].Value) + int.Parse(m.Groups[2].Value) == int.Parse(n.Groups[1].Value)).All(ok => ok) && all.Sum(m => int.Parse(m.Groups[2].Value)) > 1960, all.Count + " " + all.Sum(m => int.Parse(m.Groups[2].Value)));
            Check("the others stay as they are", Regex.Matches(File.ReadAllText(ytt), "And now").Count == 1);
            SubDoc again = SubDoc.ParseAss(Doc.ToAss());
            Check("the file remembers it, also in other languages", Track.Of(again.Lines[0]) != null && again.Lines[0].Effect == Doc.Lines[0].Effect);
            Click("FollowBtn"); Wait(100);
            Check("it can stop following", !Track.Has(Doc.Lines[0]) && b.Content as string == "Follow");
            w.Undo(); Check("undo", Track.Has(Doc.Lines[0])); while (Doc.ToAss() != before && Track.Has(Doc.Lines[0])) w.Undo();

            // The next subtitle: the box disappears in the middle of it.
            Call("Select", (object)new[] { Doc.Lines[1] }); Call("Seek", 2800.0); Wait(300);
            said = null;
            Answer("I can't see it anymore", x => { said = x.Title; Shot("722-follow-gone", (FrameworkElement)x.Content); PressIn(x, "OK"); }, 20);
            Click("FollowBtn"); pick((80 + 90 * 2.8 + 45) / 640, (60 + 40 * 2.8 + 45) / 360);
            for (int i = 0; i < 40 && said == null; i++) Wait(50);
            t = Track.Of(Doc.Lines[1]);
            Check("it says when something is gone", said != null && t != null && Math.Abs(t.Away(4400)[0] - t.Away(3300)[0]) < 0.3, said);
            w.Undo();
            // A place where everything looks the same.
            Call("Select", (object)new[] { Doc.Lines[2] }); Call("Seek", 4700.0); Wait(300);
            said = null;
            RunTool("ffmpeg", "-hide_banner -loglevel error -y -f lavfi -i color=c=navy:s=640x360:r=30:d=5 -pix_fmt yuv420p \"" + Path.Combine(outDir, "blue.mp4") + "\"");
            w.LoadVideo(Path.Combine(outDir, "blue.mp4")); for (int i = 0; i < 60 && !(bool)has.GetValue(w); i++) Wait(100); Wait(300); Call("Seek", 4700.0); Wait(200);
            Answer("That didn't work", x => { said = string.Join(" ", Inside<TextBlock>(x).Select(q => q.Text)); PressIn(x, "OK"); }, 20);
            Click("FollowBtn"); pick(0.5, 0.5); for (int i = 0; i < 40 && said == null; i++) Wait(50);
            Check("a plain wall is no use, and it says so", said != null && said.Contains("nothing to hold on to") && !Track.Has(Doc.Lines[2]), said);
            // The tests after this one go on with the video from before.
            Call("ForgetVideo");
            if (open != null) { w.LoadVideo(open); for (int i = 0; i < 100 && !(bool)has.GetValue(w); i++) Wait(100); Wait(200); }
        }

        static void RunTool(string name, string args)
        {
            using (Process p = Process.Start(new ProcessStartInfo(name, args) { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(60000);
        }

        /// <summary>People who look the same to colorblind people: Fix shows them and gives them better colors.</summary>
        static void SightFor()
        {
            string off = AppSettings.Get("fixoff", "");
            AppSettings.Set("fixoff", "overlaps|short|gaps|extra|long|spaces|dark|words|fast");
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            for (int i = 0; i < 6; i++) d.Add(i * 2000, i * 2000 + 1500, "Default", (i % 3 == 2 ? @"{\c&H53C800&}" : @"{\c&H3B3BFF&}") + "Hello " + (i == 5 ? @"{\c&H00FFFF&}yellow{\c&H53C800&} " : "") + "there").Actor = i % 3 == 2 ? "Bob" : "MALK";
            Call("LoadDoc", d, null, "Two people", null);
            string before = Doc.ToAss();
            Action<string> fix = button =>
            {
                Answer("Fix", x => { x.UpdateLayout(); Shot("701-fix", (FrameworkElement)x.Content); PressIn(x, "Show me"); });
                Answer("Colors for everyone", x => { x.UpdateLayout(); Shot("702-sight", (FrameworkElement)x.Content); PressIn(x, button); }, 12);
                Click("FixBtn");
                Wait(300);
            };
            fix("Keep mine");
            Check("nothing changes when they keep theirs", Doc.ToAss() == before);
            fix("Use the better colors");
            List<Speaker> now = ColorSight.People(Doc);
            Check("everybody can tell them apart now", now.Count == 2 && ColorSight.Check(Doc).All(p => p.SameAs.Count == 0), string.Join(" ", now.Select(p => p.Title + p.Color)));
            Check("the one who talks more keeps the color", now[0].Name == "MALK" && now[0].Color == Color.FromRgb(255, 59, 59) && now[1].Name == "Bob" && now[1].Color != Color.FromRgb(0, 200, 83));
            Check("a word with its own color keeps it", Doc.Lines[5].Text.Contains("&H00FFFF&}yellow"), Doc.Lines[5].Text);
            w.Undo();
            Check("one Ctrl+Z brings the old colors back", Doc.ToAss() == before);
            AppSettings.Set("fixoff", off);
        }

        static void OneColorForAll()
        {
            string kept = Doc.ToAss();
            FreshColors();
            Func<SubDoc> fresh = () =>
            {
                SubDoc d = SubDoc.CreateNew();
                d.Lines.Clear();
                string[] who = { "Person 1", "Moxxie", "Person 1", "Person 1", "Person 1", "Moxxie", "Person 1", "", "", "" };
                string[] text = { "Hello there", "Hi you", "{\\1c&H0000FF&}Red by hand", "A {\\1c&H00FFFF&}yellow{\\1c} word", "This is quiet", "Bye now", "La la la song", "White one", "White two", "White three" };
                for (int i = 0; i < who.Length; i++) { SubLine l = d.Add(i * 2000, i * 2000 + 1800, "Default", text[i].StartsWith("{") || text[i].Contains("{") ? Regex.Replace(text[i], @"\{.*?\}", "") : text[i]); l.Actor = who[i]; }
                CrewPreset.Apply(d, d.Lines.Where(l => l.Actor == "Person 1").ToList(), CrewPreset.People[0], KaraokeMode.None);
                CrewPreset.Apply(d, d.Lines.Where(l => l.Actor == "Moxxie").ToList(), CrewPreset.People[1], KaraokeMode.None);
                Action<int, Action<RichLine>> change = (i, act) => { SubLine l = d.Lines[i]; RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration); act(r); l.Text = r.ToAss(l.StyleObject, l.Duration); };
                change(2, r => { foreach (RunFmt x in r.Runs) x.Text = Colors.Red; });
                change(3, r => { foreach (RunFmt x in r.Slice(2, 8)) x.Text = Colors.Yellow; });
                Maker.Soften(d.Lines[4]);
                change(6, r => typeof(MainWindow).GetMethod("SetEffect", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { r, d.Lines[6].StyleObject, KaraokeMode.CurrentWord }));
                SoundWords.AddAll(d, new[] { new HeardSound { Word = SoundWords.All.First(x => x.Text == "door slams"), Start = 30000, End = 31000, Score = 0.9 } }, true);
                return d;
            };
            Action<int> select = i => { C<ListView>("List").SelectedItems.Clear(); C<ListView>("List").SelectedIndex = i; Wait(60); };
            Func<string> label = () => C<TextBlock>("ColorAllText").Text;
            Button pink = ((Panel)C<FrameworkElement>("Palette")).Children.OfType<Button>().First(b => ((SolidColorBrush)b.Background).Color == Ui.Hex("#FF2D95"));
            ToggleButton toggle = C<ToggleButton>("ColorAllBtn");
            Action flip = () => { toggle.IsChecked = !(toggle.IsChecked == true); toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Wait(30); };
            Call("LoadDoc", fresh(), null, null, null);
            Wait(100);
            string green = Hex(0), blue = Hex(1), white = Hex(7), sound = Hex(10), before = AllHex();
            select(0);
            Check("the switch says who", label() == "All of Person 1" && toggle.IsChecked == true && toggle.IsVisible, label());
            byte soft = ColorOf(4).A;
            Press(pink); Wait(60);
            Check("a color goes to everything of a person", AllHex() == string.Join(" ", new[] { "FF2D95", blue, "FF0000", "FF2D95", "FF2D95", blue, "FF2D95", white, white, white, sound }), AllHex());
            Check("a yellow word stays yellow", Hex(3, 3) == "FFFF00" && Hex(3, 10) == "FF2D95", Hex(3, 3) + " " + Hex(3, 10));
            Check("a whisper stays soft, and a song keeps its karaoke", ColorOf(4).A == soft && soft < 200 && RichLine.Parse(Doc.Lines[6].Text, Doc.Lines[6].StyleObject, Doc.Lines[6].Duration).Karaoke == KaraokeMode.CurrentWord);
            Check("it says how many", C<TextBlock>("StatusText").Text.StartsWith("4 subtitles of Person 1 have it now."), C<TextBlock>("StatusText").Text);
            Shot("270-color-all");
            double wide = w.Width, high = w.Height;
            w.Width = w.MinWidth; w.Height = w.MinHeight; w.UpdateLayout(); Wait(80);
            FrameworkElement editor = C<FrameworkElement>("Editor");
            Check("it fits in the smallest window", toggle.TranslatePoint(new Point(toggle.ActualWidth, 0), editor).X <= editor.ActualWidth && ((Panel)C<FrameworkElement>("Palette")).Children.OfType<Button>().All(b => b.ActualWidth >= 16), pink.ActualWidth.ToString());
            Shot("271-color-all-small");
            w.Width = wide; w.Height = high; w.UpdateLayout(); Wait(80);
            w.Undo(); Wait(60);
            Check("one undo for all of them", AllHex() == before, AllHex());
            // The color window sends many colors while somebody drags. One of them is the red of another line.
            select(0);
            object goal = typeof(MainWindow).GetMethod("WhereColorGoes", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(w, null);
            foreach (Color c in new[] { Colors.Orange, Colors.Red, Colors.Yellow, Colors.Purple }) Call("SetTextColor", c, "textcolor", goal);
            Check("dragging over the color of another line leaves that one alone", Hex(0) == "800080" && Hex(2) == "FF0000" && Hex(3, 3) == "FFFF00" && Hex(3) == "800080" && Hex(4) == "800080", AllHex());
            w.Undo(); Wait(60);
            Check("and that is one undo too", AllHex() == before, AllHex());
            Call("SetTextColor", Colors.Lime, "textcolor", goal);
            Check("an old choice after an undo only changes the selected one", Doc.Lines.Count(l => ColorOf(Doc.Lines.IndexOf(l)) == Colors.Lime) == 1, AllHex());
            w.Undo(); Wait(60);
            // Only some.
            select(0);
            flip();
            Check("the switch turns off", label() == "Only this one" && AppSettings.Get("colorall", "") == "0", label());
            Press(pink); Wait(60);
            Check("then only this one changes", Hex(0) == "FF2D95" && Hex(3) == green && Hex(6) == green, AllHex());
            w.Undo(); Wait(60);
            select(0); flip();
            C<ListView>("List").SelectedItems.Add(Doc.Lines[3]); Wait(60);
            Check("two selected lines are a choice", label() == "These 2" && !toggle.IsEnabled, label());
            Press(pink); Wait(60);
            Check("and only those change", Hex(0) == "FF2D95" && Hex(3) == "FF2D95" && Hex(4) == green && Hex(6) == green, AllHex());
            w.Undo(); Wait(60);
            select(0);
            RichTextBox rich = C<RichTextBox>("Rich");
            rich.Selection.Select((TextPointer)typeof(MainWindow).GetMethod("PointerAt", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(w, new object[] { 0 }), (TextPointer)typeof(MainWindow).GetMethod("PointerAt", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(w, new object[] { 5 })); Wait(60);
            Check("selected letters are a choice too", label() == "Selected text", label());
            Press(pink); Wait(60);
            Check("and only they change", Hex(0) == "FF2D95" && Hex(0, 7) == green && Hex(3) == green, AllHex());
            w.Undo(); Wait(60);
            // Without a person.
            select(7);
            Check("white subtitles are changed one by one at first", label() == "Only this one" && toggle.IsChecked == false, label());
            Press(pink); Wait(60);
            Check("so the others stay white", Hex(7) == "FF2D95" && Hex(8) == white, AllHex());
            w.Undo(); Wait(60);
            select(7); flip();
            Check("or all of the same color", label() == "All in this color" && AppSettings.Get("colorsame", "") == "1", label());
            Press(pink); Wait(60);
            Check("but nobody with a name, and no door", AllHex() == before.Replace(white, "FF2D95").Replace("FF2D95 FF2D95 FF2D95 " + (sound == white ? "FF2D95" : sound), "FF2D95 FF2D95 FF2D95 " + sound), AllHex());
            w.Undo(); Wait(60);
            select(7);
            Call("ApplyCrew", CrewPreset.People[2]); Wait(60);
            Check("a dot gives white subtitles the whole look, with karaoke", new[] { 7, 8, 9 }.All(i => Doc.Lines[i].Style == Doc.Lines[7].Style && Doc.Lines[i].Style.StartsWith("Crew") && RichLine.Parse(Doc.Lines[i].Text, Doc.Lines[i].StyleObject, Doc.Lines[i].Duration).Karaoke == KaraokeMode.Highlight) && Hex(0) == green, Doc.Lines[8].Text);
            w.Undo(); Wait(60);
            select(7); flip();
            // Words that are not sung yet are darker than the color.
            Func<int, RichLine> parsed = i => RichLine.Parse(Doc.Lines[i].Text, Doc.Lines[i].StyleObject, Doc.Lines[i].Duration);
            foreach (int i in new[] { 0, 6 }) { RichLine song = parsed(i); song.Karaoke = KaraokeMode.Highlight; song.Unsung = CrewPreset.Dark(ColorOf(i)); Doc.Lines[i].Text = song.ToAss(Doc.Lines[i].StyleObject, Doc.Lines[i].Duration); }
            Call("LoadEditor"); Call("Commit", new object[] { null });
            select(0);
            Press(pink); Wait(60);
            Check("the words that come later get the darker color", parsed(6).Unsung == CrewPreset.Dark(Ui.Hex("#FF2D95")) && parsed(0).Unsung == parsed(6).Unsung, parsed(6).Unsung.ToString());
            w.Undo(); w.Undo(); Wait(60);
            Check("undone", AllHex() == before, AllHex());
            // More colors than there is room for: they are behind the plus.
            string crewBefore = Doc.ToAss();
            C<ListView>("List").SelectedIndex = 1; Wait(60);
            Popup crew = C<Popup>("CrewPopup");
            Click("CrewMoreBtn"); Wait(120);
            Check("the plus shows seven more colors", crew.IsOpen && ((Panel)C<FrameworkElement>("CrewMore")).Children.Count == 7 && ((Panel)C<FrameworkElement>("CrewDots")).Children.Count == 7);
            Shot("272-crew-more", (FrameworkElement)crew.Child);
            CrewDot(7).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Wait(80);
            Check("one of them colors the person and closes the list", Line.Style == "Crew purple" && !crew.IsOpen, Line.Style);
            w.Undo();
            Check("undo takes it back", Doc.ToAss() == crewBefore);
            Shot("273-crew");
            // The dots of the Color Crew look.
            select(0);
            Call("ApplyCrew", CrewPreset.People[3]); Wait(60);
            string orange = Hex(0);
            Check("a crew color for everything of a person", Hex(3) == orange && Hex(4) == orange && Hex(6) == orange && Hex(2) == "FF0000" && Hex(1) == blue && orange != green, AllHex());
            Check("whispers stay soft and songs keep their karaoke there too", Maker.IsSoft(Doc.Lines[4]) && RichLine.Parse(Doc.Lines[6].Text, Doc.Lines[6].StyleObject, Doc.Lines[6].Duration).Karaoke == KaraokeMode.CurrentWord && RichLine.Parse(Doc.Lines[3].Text, Doc.Lines[3].StyleObject, Doc.Lines[3].Duration).Karaoke == KaraokeMode.None, Doc.Lines[4].Text);
            Call("ApplyCrew", CrewPreset.People[1]); Wait(60);
            Check("the color of somebody else means that they say this one", Hex(0) == blue && Doc.Lines[0].Actor == "Moxxie" && Hex(3) == orange && Doc.Lines[3].Actor == "Person 1" && C<TextBlock>("StatusText").Text.Contains("This one belongs to Moxxie now."), AllHex() + " " + C<TextBlock>("StatusText").Text);
            select(0);
            Check("and it is one of theirs from now on", label() == "All of Moxxie", label());
            w.Undo(); w.Undo(); Wait(60);
            Check("back again", AllHex() == before, AllHex());
            select(0);
            goal = typeof(MainWindow).GetMethod("WhereColorGoes", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(w, null);
            Call("SetEdgeColor", Colors.Red, goal); Call("SetEdgeColor", Colors.Blue, goal); Wait(60);
            Func<int, string> edge = i => { RunFmt r = RichLine.Parse(Doc.Lines[i].Text, Doc.Lines[i].StyleObject, Doc.Lines[i].Duration).Runs[0]; return (r.Edge ?? Doc.Lines[i].StyleObject.EdgeColor) + " " + Doc.Lines[i].StyleObject.Edge; };
            Check("a glow for everything of a person", edge(0) == edge(3) && edge(0) == edge(6) && edge(0).StartsWith("#FF0000FF") && !edge(1).StartsWith("#FF0000FF"), edge(0) + " / " + edge(3) + " / " + edge(1));
            // A long file, and somebody who drags in the color window.
            SubDoc big = SubDoc.CreateNew();
            big.Lines.Clear();
            for (int i = 0; i < 1500; i++) { big.Add(i * 2000, i * 2000 + 1500, "Default", "This is number " + i).Actor = i % 3 == 0 ? "Moxxie" : "Person 1"; }
            CrewPreset.Apply(big, big.Lines.Where(l => l.Actor == "Person 1").ToList(), CrewPreset.People[0], KaraokeMode.None);
            Call("LoadDoc", big, null, null, null); Wait(200);
            select(1);
            Stopwatch clock = Stopwatch.StartNew();
            goal = typeof(MainWindow).GetMethod("WhereColorGoes", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(w, null);
            double found = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            for (int i = 0; i < 5; i++) Call("SetTextColor", Color.FromRgb((byte)(i * 40), 200, 90), "textcolor", goal);
            Console.WriteLine("  1000 of 1500 subtitles: found in " + found.ToString("0") + " ms, colored in " + (clock.Elapsed.TotalMilliseconds / 5).ToString("0") + " ms");
            Check("a long file is no problem", clock.Elapsed.TotalMilliseconds / 5 < 400 && Doc.Lines.Count(l => ColorOf(Doc.Lines.IndexOf(l)) == Color.FromRgb(160, 200, 90)) == 1000);
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        /// <summary>Earning badges, and looking at them.</summary>
        static void BadgeShelf()
        {
            string kept = Doc.ToAss(), real = Badges.FileName, dir = Path.Combine(outDir, "badge files");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            Badges.FileName = Path.Combine(dir, "badges.txt");
            List<string> got = new List<string>();
            Action<List<Badge>> note = b => got.AddRange(b.Select(x => x.Id));
            Badges.Got += note;
            try
            {
                Check("every badge has its own name", Badges.List.Select(b => b.Id).Distinct().Count() == Badges.List.Length && Badges.List.Select(b => b.Name).Distinct().Count() == Badges.List.Length && Badges.IsNew);
                // What was there before badges counts too.
                SubDoc d = SubDoc.CreateNew();
                d.Lines.Clear();
                for (int i = 0; i < 60; i++) d.Add(i * 1000, i * 1000 + 900, "Default", "Line " + i);
                File.WriteAllText(Path.Combine(dir, "one.ass"), d.ToAss());
                File.WriteAllText(Path.Combine(dir, "two.ass"), d.ToAss());
                File.WriteAllText(Path.Combine(dir, "other.txt"), "Dialogue: no");
                Badges.Saved(Badges.In(dir));
                Check("old files count", Badges.Count("lines") == 120 && Badges.Count("files") == 2 && string.Join(" ", got) == "first 100" && !Badges.IsNew, Badges.Count("lines") + " " + string.Join(" ", got));
                Wait(100);
                BadgeCard card = (BadgeCard)Field("_badgeCard");
                Check("one card for two badges", card != null && Inside<TextBlock>(card).Any(t => t.Text == "2 new badges!"));
                Shot("260-badge-card");
                Badges.Saved(Badges.In(dir));
                Check("the same files don't count twice", Badges.Count("lines") == 120 && got.Count == 2);
                got.Clear();
                // Saving a file with all kinds of things in it.
                Call("LoadDoc", SubDoc.CreateNew(), null, null, null);
                Call("CountSaved", Path.Combine(dir, "empty.ass"));
                Check("only the example is nothing", Badges.Count("files") == 2);
                d = SubDoc.CreateNew();
                d.Lines.Clear();
                for (int i = 0; i < 10; i++) d.Add(i * 1000, i * 1000 + 900, "Default", "[door slams]");
                d.Add(20000, 22000, "Default", "IS A BABY WITH A GUN OVER");
                Call("LoadDoc", d, null, null, null);
                string file = Path.Combine(dir, "three.ass");
                typeof(MainWindow).GetField("_path", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, file);
                Check("saving works", (bool)typeof(MainWindow).GetMethod("SaveAss", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(w, null) && File.Exists(file));
                Check("saving gives badges", got.Contains("bang") && got.Contains("baby") && Badges.Count("lines") == 131, string.Join(" ", got) + " " + Badges.Count("lines"));
                Check("one for YouTube", w.ExportTo(Path.Combine(dir, "three.ytt")) && got.Contains("youtube"));
                foreach (Preset p in Presets.All.Take(10)) { C<ListView>("List").SelectedIndex = 0; Call("ApplyPreset", p); }
                Check("ten looks", got.Contains("colors"), Badges.Count("presets").ToString());
                // Read again from the file.
                string now = Badges.FileName;
                Badges.FileName = real; Badges.Count("files"); Badges.FileName = now;
                Check("they are remembered", Badges.Count("lines") == 131 && Badges.List.Count(b => b.Earned) == 6 + (got.Contains("night") ? 1 : 0) && Badges.When("first") == DateTime.Now.ToString("yyyy-MM-dd"), Badges.List.Count(b => b.Earned).ToString());
                string text = null; int tiles = 0;
                Answer("Badges", x => { Wait(100); text = string.Join(" | ", Inside<TextBlock>(x).Select(t => t.Text)); tiles = Inside<WrapPanel>(x).First().Children.Count; Shot("261-badges", (FrameworkElement)x.Content); x.Close(); });
                Click("BadgeBtn");
                Check("the shelf shows all of them", tiles == Badges.List.Length && text.Contains((got.Contains("night") ? "7" : "6") + " of 20 badges, and 131 subtitles made") && text.Contains("131 of 1 000") && text.Contains("You found it!"), text);
                Check("the card is gone then", Field("_badgeCard") == null);
                AppSettings.Set("badges", "0");
                Badges.Add("links");
                Check("no card when somebody doesn't want one", Field("_badgeCard") == null && got.Contains("link"));
                AppSettings.Set("badges", "1");
                File.WriteAllText(Badges.FileName, "rubbish\r\n=\r\nfile.x=abc\r\ngot.first\r\nn.songs=-4");
                Badges.FileName = real; Badges.Count("files"); Badges.FileName = now;
                Check("a broken file is no problem", Badges.Count("lines") == 0 && Badges.Count("songs") == 0 && Badges.List.All(b => !b.Earned));
            }
            finally { Badges.Got -= note; Badges.FileName = real; }
            typeof(MainWindow).GetField("_path", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, null);
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        static string RealWord(SubLine l, int n) { return Util.StripTags(l.Text).Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries).Where(x => x.Any(char.IsLetterOrDigit)).Skip(n).FirstOrDefault(); }
        static void Press(Button b) { b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        static Button[] Answers() { return C<WrapPanel>("CheckChoices").Children.OfType<Button>().ToArray(); }
        static string AnswerText() { return string.Join(" | ", Answers().Select(b => ((Choice)b.Tag).Text + " (" + string.Join("+", ((Choice)b.Tag).By) + ")")); }
        static WordMark Mark(int word, params string[] choices) { return new WordMark { Word = word, Choices = choices.Select(c => new Choice { Text = c.Split('=')[0], By = c.Split('=')[1].Split('+').ToList() }).ToList() }; }

        /// <summary>Picking the right word out of what the other whispers heard.</summary>
        static void PickWords()
        {
            string kept = Doc.ToAss();
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            SubLine a = d.Add(1000, 4000, "Default", "Hold them in place with these {\\c&H00FFFF&}flaps{\\r}.");
            SubLine b = d.Add(5000, 8000, "Default", "GET DOWN HERE NOW! {\\i1}Woodwork{\\i0} is grandpa's red thing");
            SubLine c = d.Add(9000, 12000, "Default", "we just can be");
            d.Add(13000, 15000, "Default", "All good here");
            a.Unsure = WordMark.Write(new[] { Mark(6, "clamps=whisper.cpp+large-v3") });
            b.Unsure = WordMark.Write(new[] { Mark(3, "cow=large-v3"), Mark(4, "wood work=second try", "ones=whisper.cpp"), Mark(7, "=whisper.cpp+large-v3") });
            c.Unsure = WordMark.Write(new[] { Mark(1, "must=large-v3", "is=whisper.cpp"), Mark(2, "see=whisper.cpp", "and=large-v3"), Mark(3, "me=whisper.cpp", "big=large-v3") });
            Call("LoadDoc", SubDoc.ParseAss(d.ToAss()), null, null, null);
            Wait(150);
            Check("no answers before somebody asks", Answers().Length == 0 && C<TextBlock>("CheckText").Text.StartsWith("5 places"), C<TextBlock>("CheckText").Text);
            Click("CheckStartBtn");
            Wait(150);
            Check("the answers are there", AnswerText() == "clamps (whisper.cpp+large-v3)", AnswerText());
            Shot("250-pick");
            double wide = w.Width, high = w.Height;
            Press(Answers()[0]);
            Wait(100);
            RichLine r = RichLine.Parse(Doc.Lines[0].Text, Doc.Lines[0].StyleObject, Doc.Lines[0].Duration);
            Check("the word is swapped and keeps its color", r.Plain == "Hold them in place with these clamps." && Doc.Lines[0].Unsure == null && r.Runs.Any(x => x.T == "clamps" && x.Text != null), Doc.Lines[0].Text);
            Check("and the next one comes", Line == Doc.Lines[1] && AnswerText() == "cow (large-v3)", AnswerText());
            w.Undo(); Wait(100);
            Check("one undo brings the word and its mark back", Util.StripTags(Doc.Lines[0].Text).Contains("flaps") && Doc.Lines[0].Unsure != null && Doc.Lines[0].Unsure.Contains("clamps"), Doc.Lines[0].Text);
            w.Redo(); Wait(100);
            C<ListView>("List").SelectedIndex = 1; Wait(100);
            // Clicking on a marked word asks about that one.
            Call("AskAt", Util.StripTags(Doc.Lines[1].Text).IndexOf("Woodwork") + 3); Wait(100);
            Check("a clicked word is asked about", AnswerText() == "wood work (second try) | ones (whisper.cpp)" && C<TextBlock>("CheckText").Text.StartsWith("Is it \"Woodwork\"?"), AnswerText() + " " + C<TextBlock>("CheckText").Text);
            w.Width = w.MinWidth; w.Height = w.MinHeight; w.UpdateLayout(); Wait(100);
            Check("the text box still has room in the smallest window", C<RichTextBox>("Rich").ActualHeight >= 60 && Answers().All(x => x.TranslatePoint(new Point(x.ActualWidth, x.ActualHeight), C<FrameworkElement>("Editor")).X <= C<FrameworkElement>("Editor").ActualWidth), C<RichTextBox>("Rich").ActualHeight.ToString());
            Shot("251-pick-small");
            w.Width = wide; w.Height = high; w.UpdateLayout(); Wait(100);
            Press(Answers()[0]); Wait(100);
            Check("two words in the place of one", Util.StripTags(Doc.Lines[1].Text) == "GET DOWN HERE NOW! Wood work is grandpa's red thing" && string.Join(" ", Doc.Lines[1].UnsureWords) == "3 8" && Doc.Lines[1].Text.Contains("\\i1"), Doc.Lines[1].Text + " " + Doc.Lines[1].Unsure);
            Check("then the first mark of the line", AnswerText() == "cow (large-v3)", AnswerText());
            Press(Answers()[0]); Wait(100);
            Check("in capitals, with its ! mark", Util.StripTags(Doc.Lines[1].Text).StartsWith("GET DOWN HERE COW! Wood"), Doc.Lines[1].Text);
            Check("nothing can be an answer", AnswerText() == " (whisper.cpp+large-v3)", AnswerText());
            Press(Answers()[0]); Wait(100);
            Check("then the word goes away", Util.StripTags(Doc.Lines[1].Text) == "GET DOWN HERE COW! Wood work is grandpa's thing" && Doc.Lines[1].Unsure == null, Doc.Lines[1].Text);
            Check("a line with many marks is asked as a whole", Line == Doc.Lines[2] && AnswerText() == "we must and big (large-v3) | we is see me (whisper.cpp)", AnswerText());
            Shot("252-pick-line");
            Press(Answers()[0]); Wait(100);
            Check("all of it is swapped", Util.StripTags(Doc.Lines[2].Text) == "we must and big" && Doc.Lines[2].Unsure == null && Answers().Length == 0 && !C<FrameworkElement>("CheckBar").IsVisible, Doc.Lines[2].Text);
            // Typing something else keeps the other marks and their answers.
            Doc.Lines[3].Unsure = WordMark.Write(new[] { Mark(0, "Oil=large-v3"), Mark(2, "hear=large-v3") });
            C<ListView>("List").SelectedIndex = 3; Wait(100);
            typeof(MainWindow).GetMethod("KeepMarks", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { Doc.Lines[3], "All good here", "All is good here" });
            Check("answers move with their words", Doc.Lines[3].Unsure == "0:Oil=large-v3 3:hear=large-v3", Doc.Lines[3].Unsure);
            // The switch, and what it still needs.
            bool ticked = false; string note = null;
            Answer("Make my subtitles", x =>
            {
                CheckBox team = Inside<CheckBox>(x).First(t => (t.Content as string ?? "").StartsWith("Two more whispers"));
                ticked = team.IsChecked == true;
                team.IsChecked = true; team.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); x.UpdateLayout(); Wait(100);
                note = string.Join(" ", Inside<TextBlock>(x).Where(t => t.IsVisible).Select(t => t.Text));
                Shot("253-team-switch", (FrameworkElement)x.Content);
                PressIn(x, "Close");
            });
            Click("MagicBtn");
            Check("the extra whispers are off at first, and say what they cost", !ticked && note != null && note.Contains("a lot longer"), note);
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        /// <summary>A whole folder of videos, with one that is broken.</summary>
        static void WholeFolder(string folder)
        {
            string to = Path.Combine(outDir, "made");
            if (Directory.Exists(to)) Directory.Delete(to, true);
            AppSettings.Set("subtitles", to);
            AppSettings.SubtitleFolder = to;
            string says = null, start = null;
            Stopwatch t = Stopwatch.StartNew();
            Answer("Make my subtitles", x =>
            {
                ((MagicWindow)x).Use(MagicWindow.VideosIn(folder));
                Shot("240-folder", (FrameworkElement)x.Content);
                start = Inside<Button>(x).Select(b => b.Content as string).First(c => c != null && (c.StartsWith("Make all") || c.StartsWith("Download")));
                PressIn(x, start);
            });
            Answer("2 videos are done", x => { says = string.Join(" ", Inside<TextBlock>(x).Select(b => b.Text)); PressIn(x, "Open the first"); }, 400);
            Click("MagicBtn");
            for (int i = 0; i < 50 && says == null; i++) Wait(100);
            Wait(1500);
            string[] files = Directory.GetFiles(to).Select(Path.GetFileName).OrderBy(f => f).ToArray();
            Console.WriteLine("  " + t.ElapsedMilliseconds / 1000 + " s: " + string.Join(" | ", files) + "\r\n  " + says);
            Check("every good video has its files", start == "Make all 3" && string.Join("|", files) == "Episode 10.ass|Episode 10.ytt|Episode 2.ass|Episode 2.ytt", start + " " + string.Join("|", files));
            Check("the broken one is named", says != null && says.Contains("Episode 3.mp4"), says);
            Check("the first one is open, with its video", w.Title.StartsWith("Episode 2.ass") && ((string)Field("_mediaPath")).EndsWith("Episode 2.mp3") && Doc.Lines.Count > 5, w.Title + " " + Field("_mediaPath") + " " + Doc.Lines.Count);
            Console.WriteLine("  " + string.Join(" / ", Doc.Lines.Take(5).Select(l => l.Actor + ": " + Util.StripTags(l.Text))));
            Call("ForgetVideo");
        }

        /// <param name="real">Real videos to do the whole work with, or null.</param>
        static void MagicButton(string[] real)
        {
            string[] args2 = real ?? new string[0];
            if (real != null) real = real.Where(File.Exists).ToArray();
            string kept = Doc.ToAss();
            Call("LoadDoc", SubDoc.CreateNew(), null, null, null);
            Wait(100);
            Check("an empty file shows the big button", C<Button>("MagicBtn2").IsVisible && C<Button>("MagicBtn").IsVisible);
            Shot("230-magic-start");
            string says = null; bool can = true;
            Answer("Make my subtitles", x =>
            {
                says = string.Join(" ", Inside<TextBlock>(x).Where(t => t.IsVisible).Select(t => t.Text));
                can = Inside<Button>(x).First(b => (b.Content as string ?? "").Contains("subtitles") || (b.Content as string ?? "").Contains("start")).IsEnabled;
                Shot("231-magic-window", (FrameworkElement)x.Content);
                PressIn(x, "Close");
            });
            Click("MagicBtn2");
            Check("its window", says != null && says.Contains("Get yourself a snack") && says.Contains("Choose a video first") && !can, says);

            // Two people, a scream, a song and sounds.
            Names.Set("Moxxie", "Neon pink");
            SpeechResult r = Sung("Hello there my friend", "Get down here now", "La la we sing a song", "And the song goes on", "It is a long one", "Good night everybody");
            int[] who = { 0, 1, 0, 0, 0, 1 };
            for (int i = 0; i < 6; i++) { r.Segments[i].Who = who[i]; foreach (SpokenWord x in r.Segments[i].Words) x.Who = who[i]; }
            r.Segments[1].Shout = 0.6;
            r.Segments[0].Words[3].Unsure = true;
            r.Segments[2].Words[5].Unsure = true;
            foreach (int i in new[] { 2, 3, 4 }) r.Segments[i].Sung = true;
            r.People = 2;
            r.Persons = new List<HeardPerson> { new HeardPerson { Voice = VoicePrint(1), Seconds = 6 }, new HeardPerson { Name = "Moxxie", Voice = VoicePrint(2), Seconds = 4 } };
            r.Sounds = new List<HeardSound> { new HeardSound { Word = SoundWords.All.First(x => x.Text == "door slams"), Start = 5200, End = 5900, Score = 0.8 }, new HeardSound { Word = SoundWords.All.First(x => x.Text == "duck quacks"), Start = 14000, End = 14500, Score = 0.9 }, new HeardSound { Word = SoundWords.All.First(x => x.Text == "laughs"), Start = 30500, End = 31000, Score = 0.41 } };
            // Somebody whispers in the end, and drags out a word.
            SpokenSegment shy = new SpokenSegment { Start = 34000, End = 36000, Text = "Please be quiet", Timed = true, Who = 0, Whisper = true };
            foreach (string x in shy.Text.Split(' ')) shy.Words.Add(new SpokenWord { Text = x, Space = x != "quiet", Start = 34000 + shy.Words.Count * 600, End = 34500 + shy.Words.Count * 600, Who = 0 });
            // And somebody says three short things in a row.
            foreach (string x in new[] { "Wait.", "Not me.", "Nobody." })
            {
                SpokenSegment quick = new SpokenSegment { Start = 32000 + x.Length * 1, End = 32400, Text = x, Timed = true, Who = 1 };
                double at = r.Segments.Last().Who == 1 && r.Segments.Last().Start >= 32000 ? r.Segments.Last().End + 40 : 32000;
                quick.Start = at;
                foreach (string y in x.Split(' ')) quick.Words.Add(new SpokenWord { Text = y, Space = y == "Not", Start = at + quick.Words.Count * 160, End = at + 150 + quick.Words.Count * 160, Who = 1 });
                quick.End = quick.Words.Last().End;
                r.Segments.Add(quick);
            }
            r.Segments[1].Words[3].Held = 0.9;
            r.Segments.Add(shy);
            string text = w.ApplyMagic(r, new MagicOptions());
            string all = string.Join(" | ", Doc.Lines.Select(l => l.Style + ":" + Util.StripTags(l.Text)));
            Check("everything has its look", all == "Crew green:Hello there my friend | Sound words:[door slams] | Neon pink:GET DOWN HERE NOOOOOOW | Crew green:\u266A La la we sing a song \u266A | Crew green:\u266A And the song goes on \u266A | Crew green:\u266A It is a long one \u266A | Neon pink:Good night everybody | Neon pink:Wait. Not me. Nobody. | Crew green:Please be quiet", all);
            RichLine small = RichLine.Parse(Doc.Lines[8].Text, Doc.Lines[8].StyleObject, Doc.Lines[8].Duration);
            Check("whispers are small and soft", small.Runs.All(x => x.Size < Doc.Lines[8].StyleObject.Size * 0.8 && x.Text != null && x.Text.Value.A < 200 && x.I == true), Doc.Lines[8].Text);
            Check("the given words stay as they were", r.Segments[1].Words[3].Text == "now" && r.Segments[1].Text == "Get down here now");
            Check("it says what is in it", text == "8 subtitles with 2 people, a song, 1 scream, 1 whisper, 1 looong word and 1 sound. Press Names to say who is who.", text);
            RichLine scream = RichLine.Parse(Doc.Lines[2].Text, Doc.Lines[2].StyleObject, Doc.Lines[2].Duration), song = RichLine.Parse(Doc.Lines[3].Text, Doc.Lines[3].StyleObject, Doc.Lines[3].Duration), talk = RichLine.Parse(Doc.Lines[0].Text, Doc.Lines[0].StyleObject, Doc.Lines[0].Duration);
            Check("screams shake, songs light up, talking does not", scream.Shake > 0 && song.Karaoke == KaraokeMode.CurrentWord && song.Words != null && talk.Karaoke == KaraokeMode.None && talk.Shake == 0, scream.Shake + " " + song.Karaoke + " " + talk.Karaoke);
            Check("unsure words are marked", Doc.Lines[0].Unsure == "3" && Doc.Lines[3].Unsure == "5" && Doc.Lines[2].Unsure == null, Doc.Lines[0].Unsure + " / " + Doc.Lines[3].Unsure);
            Check("nothing overlaps", Doc.Lines.Where(l => !l.Text.Contains("[")).Zip(Doc.Lines.Where(l => !l.Text.Contains("[")).Skip(1), (a, b) => a.End <= b.Start).All(z => z), string.Join(" ", Doc.Lines.Select(l => l.Start + "-" + l.End)));
            w.Seek(Doc.Lines[2].Start + 300);
            Shot("232-magic-result");
            string ytt = Path.Combine(outDir, "magic.ytt");
            Check("YouTube gets it", w.ExportTo(ytt) && File.ReadAllText(ytt).Contains("GET DOWN HERE NOOOOOOW"));
            w.Undo();
            Check("one undo", Doc.Lines.Count == 1 && Util.StripTags(Doc.Lines[0].Text) == "Write your subtitle here");
            w.Redo();
            text = null;
            Call("LoadDoc", SubDoc.CreateNew(), null, null, null);
            w.ApplyMagic(r, new MagicOptions { People = false, Songs = false, Shouts = false, Whispers = false, Long = false, Sounds = false, Tidy = false });
            Check("all ticks off is plain text", Doc.Lines.Count >= 6 && Doc.Lines.All(l => l.Style == "Default" && !l.Text.Contains("\\k") && !l.Text.Contains("ytshake") && !l.Text.Contains("\u266A")), string.Join(" | ", Doc.Lines.Select(l => l.Style + ":" + l.Text)));

            // A part is written new.
            w.ApplyMagic(r, new MagicOptions());
            List<SubLine> old = Doc.Lines.Skip(3).Take(1).ToList();
            SpeechResult again = new SpeechResult { Language = "en" };
            SpokenSegment s = new SpokenSegment { Start = old[0].Start + 120, Text = "La la we ring a gong", Timed = true };
            string[] ws = s.Text.Split(' ');
            for (int j = 0; j < ws.Length; j++) s.Words.Add(new SpokenWord { Text = ws[j], Space = j < ws.Length - 1, Start = s.Start + j * 400, End = s.Start + j * 400 + 350 });
            s.End = s.Words.Last().End;
            again.Segments.Add(s);
            int count = Doc.Lines.Count;
            w.ApplyPart(again, old);
            SubLine fresh = Doc.Lines[3];
            Check("new words with the old look", Doc.Lines.Count == count && Util.StripTags(fresh.Text) == "\u266A La la we ring a gong \u266A" && fresh.Style == "Crew green" && fresh.Actor == "Person 1" && RichLine.Parse(fresh.Text, fresh.StyleObject, fresh.Duration).Karaoke == KaraokeMode.CurrentWord && Line == fresh, fresh.Style + " " + fresh.Text);
            old = Doc.Lines.Skip(2).Take(1).ToList();
            s = new SpokenSegment { Start = old[0].Start + 120, End = old[0].Start + 1500, Text = "Get your hat", Timed = false };
            s.Words = s.Text.Split(' ').Select((q, j) => new SpokenWord { Text = q, Space = j < 2, Start = old[0].Start + 120 + j * 400, End = old[0].Start + 480 + j * 400 }).ToList();
            again.Segments = new List<SpokenSegment> { s };
            w.ApplyPart(again, old);
            Check("a scream stays a scream", Util.StripTags(Doc.Lines[2].Text) == "GET YOUR HAT" && Doc.Lines[2].Style == "Neon pink" && Doc.Lines[2].Text.Contains("\\ytshake"), Doc.Lines[2].Text);
            // The menu of the list.
            C<ListView>("List").SelectedIndex = 0;
            Names.Set("Moxxie", null);
            // Videos in a folder, in the right order.
            string folder = Path.Combine(outDir, "episodes");
            Directory.CreateDirectory(folder);
            foreach (string f in new[] { "Episode 10.mp4", "Episode 2.mp4", "Episode 1.MKV", "notes.txt" }) File.WriteAllText(Path.Combine(folder, f), "x");
            Check("2 comes before 10", string.Join("|", MagicWindow.VideosIn(folder).Select(Path.GetFileName)) == "Episode 1.MKV|Episode 2.mp4|Episode 10.mp4", string.Join("|", MagicWindow.VideosIn(folder).Select(Path.GetFileName)));
            Check("a folder that is not there", MagicWindow.VideosIn(Path.Combine(outDir, "nothing here")).Length == 0);
            if (real != null) foreach (string f in real)
            {
                Call("LoadDoc", SubDoc.CreateNew(), null, null, null);
                Stopwatch t = Stopwatch.StartNew();
                AppSettings.Set("team", args2.Contains("team") ? "1" : "");
                Answer("Make my subtitles", x => { ((MagicWindow)x).Use(new[] { f }); x.Dispatcher.BeginInvoke(new Action(() => { })); PressIn(x, "Make my subtitles"); DispatcherTimer look = new DispatcherTimer { Interval = TimeSpan.FromSeconds(22) }; look.Tick += delegate { look.Stop(); if (x.IsVisible) Shot("233-magic-working", (FrameworkElement)x.Content); }; look.Start(); });
                Click("MagicBtn");
                Console.WriteLine("  " + Path.GetFileName(f) + ": " + t.ElapsedMilliseconds / 1000 + " s. " + C<TextBlock>("StatusText").Text);
                foreach (IGrouping<string, SubLine> g in Doc.Lines.GroupBy(l => l.Actor + ", " + l.Style)) Console.WriteLine("     " + g.Key + ": " + g.Count());
                Console.WriteLine("     songs: " + string.Join(" ", Doc.Lines.Where(l => l.Text.Contains("\u266A")).Select(l => l.Start / 1000)));
                Console.WriteLine("     screams: " + string.Join(" | ", Doc.Lines.Where(l => l.Text.Contains("ytshake")).Select(l => l.Start / 1000 + "s " + Util.StripTags(l.Text))));
                Console.WriteLine("     whispers: " + string.Join(" | ", Doc.Lines.Where(l => l.Text.Contains("\\1a")).Select(l => l.Start / 1000 + "s " + Util.StripTags(l.Text))));
                Console.WriteLine("     long: " + string.Join(" | ", Doc.Lines.SelectMany(l => Util.StripTags(l.Text).Split(' ').Where(LongWords.Is).Select(x => l.Start / 1000 + "s " + x))));
                Console.WriteLine("     sounds: " + string.Join(" ", Doc.Lines.Where(l => l.Style == "Sound words").Select(l => l.Start / 1000 + "s " + l.Text)));
                foreach (SubLine l in Doc.Lines.Where(l => l.Duration < 500)) Console.WriteLine("     tiny: " + string.Join(" / ", Doc.Lines.Where(x => Math.Abs(Doc.Lines.IndexOf(x) - Doc.Lines.IndexOf(l)) <= 2).Select(x => x.Start + "-" + x.End + " " + x.Actor + ": " + Util.StripTags(x.Text))));
                Console.WriteLine("     marks: " + string.Join("; ", Doc.Lines.Where(l => l.Unsure != null).SelectMany(l => WordMark.Read(l.Unsure).Select(m => RealWord(l, m.Word) + " <- " + string.Join(", ", m.Choices.Select(c => (c.Text == "" ? "-" : c.Text) + " (" + string.Join("+", c.By) + ")"))))));
                Console.WriteLine("     to check: " + Doc.Lines.Count(l => l.Unsure != null) + " lines, shortest " + Doc.Lines.Min(l => l.Duration) + " ms");
                Check("real subtitles", Doc.Lines.Count > 10);
                Shot("234-magic-real");
                for (int k = 0; k < 3; k++)
                {
                    C<ListView>("List").SelectedItems.Clear();
                    foreach (SubLine l in Doc.Lines.Where(l => l.Start > 14000 && l.End < 24500).ToList()) C<ListView>("List").SelectedItems.Add(l);
                    List<SubLine> part = C<ListView>("List").SelectedItems.Cast<SubLine>().OrderBy(l => l.Start).ToList();
                    string words = string.Join(" ", part.Select(l => Util.StripTags(l.Text)));
                    t.Restart();
                    Call("ListenToPart");
                    List<SubLine> now = C<ListView>("List").SelectedItems.Cast<SubLine>().OrderBy(l => l.Start).ToList();
                    Console.WriteLine("     again, " + t.ElapsedMilliseconds / 1000 + " s: " + part.First().Start + "-" + part.Last().End + " " + words + "  NOW  " + now.First().Start + "-" + now.Last().End + " " + string.Join(" ", now.Select(l => Util.StripTags(l.Text))) + "  (" + C<TextBlock>("StatusText").Text + ")");
                }
            }
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        /// <param name="real">A link to really play. Without one, only what works without the internet is tested.</param>
        static void TubeLinks(string real)
        {
            foreach (string good in new[] { "https://www.youtube.com/watch?v=lD4hM0P7hBI&t=1999s", "youtu.be/lD4hM0P7hBI?si=abc", "https://m.youtube.com/watch?feature=share&v=lD4hM0P7hBI", " https://youtube.com/shorts/lD4hM0P7hBI ", "https://www.youtube.com/embed/lD4hM0P7hBI?start=5", "https://music.youtube.com/watch?v=lD4hM0P7hBI&list=x" })
                Check("a link: " + good, TubeLink.IdOf(good) == "lD4hM0P7hBI", TubeLink.IdOf(good));
            foreach (string bad in new[] { null, "", "hello", "https://www.youtube.com/", "https://www.youtube.com/@Dream", "https://youtu.be/short", "https://evil.example/watch?v=lD4hM0P7hBI", "https://youtube.com.evil.example/watch?v=lD4hM0P7hBI", "C:\\videos\\a.mp4", "https://www.youtube.com/watch?v=lD4hM0P7hBI123" })
                Check("no link: " + bad, TubeLink.IdOf(bad) == null, TubeLink.IdOf(bad));
            Check("where it starts", TubeLink.StartOf("https://youtu.be/lD4hM0P7hBI?t=1999s") == 1999000 && TubeLink.StartOf("https://youtu.be/lD4hM0P7hBI?t=1m30s") == 90000 && TubeLink.StartOf("x&t=1h2m3s") == 3723000 && TubeLink.StartOf("https://youtu.be/lD4hM0P7hBI") == 0);
            string says = null;
            LinkWindow q = new LinkWindow("https://example.com") { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
            q.Show(); Wait(200);
            PressIn(q, "Play");
            says = string.Join(" ", Inside<TextBlock>(q).SelectMany(t => t.Inlines.OfType<Run>()).Select(r => r.Text));
            Check("a wrong link is explained", q.IsVisible && says.Contains("This isn't the link of a YouTube video"), says);
            Shot("220-link", (FrameworkElement)q.Content);
            q.Close();
            // The button is always there, with a video too, and never lies over the time.
            double wide = w.Width;
            foreach (double width in new[] { w.MinWidth, 1320, 1360, 1400, 1450, 1500, 1630, 1900 })
            {
                w.Width = width; w.UpdateLayout(); Wait(60);
                Button link = C<Button>("LinkBtn");
                FrameworkElement row = (FrameworkElement)link.Parent, card = C<FrameworkElement>("VideoCard"), plus = Inside<Button>(card).First(x => (x.Content as string) == "+1 s"), time = Inside<TextBlock>(card).First(x => x.IsVisible && x.Text.Contains(" / 0:"));
                double left = row.TranslatePoint(new Point(), card).X, end = row.TranslatePoint(new Point(row.ActualWidth, 0), card).X, timeLeft = time.TranslatePoint(new Point(), card).X, timeEnd = time.TranslatePoint(new Point(time.ActualWidth, 0), card).X, plusEnd = plus.TranslatePoint(new Point(plus.ActualWidth, 0), card).X;
                Check("the link button fits at " + width, link.IsVisible && end <= card.ActualWidth && timeEnd <= left + 1 && plusEnd <= timeLeft + 1, "card " + card.ActualWidth + ", +1 s ends " + plusEnd + ", time " + timeLeft + "-" + timeEnd + ", buttons " + left + "-" + end + ", word " + C<TextBlock>("LinkText").IsVisible);
                if (width == 1320) Check("the word is there in a normal window", C<TextBlock>("LinkText").IsVisible, card.ActualWidth.ToString());
                if (width == w.MinWidth || width == 1320) Shot("222-link-button-" + (int)width);
            }
            w.Width = wide; w.UpdateLayout(); Wait(60);
            // Ctrl+V outside of the text boxes.
            MethodInfo paste = typeof(MainWindow).GetMethod("PasteLink", BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(string) }, null);
            string shown = null;
            Answer("Play a YouTube link", x => { shown = string.Join(" ", Inside<TextBox>(x).Select(t => t.Text)); x.Close(); });
            bool took = (bool)paste.Invoke(w, new object[] { "https://youtu.be/lD4hM0P7hBI" });
            Check("a pasted link is asked about", took && shown == "https://youtu.be/lD4hM0P7hBI", took + " " + shown);
            Check("other text is left alone", !(bool)paste.Invoke(w, new object[] { "Hello there" }) && !(bool)paste.Invoke(w, new object[] { "" }));
            if (real == null) return;
            // In the real app this comes from Application.Run, which the tests don't use.
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

            string kept = Doc.ToAss();
            SubDoc d = SubDoc.CreateNew();
            for (int i = 1; i < 40; i++) d.Add(i * 3000, i * 3000 + 2800, i % 2 == 0 ? "Red" : "Default", "Subtitle number " + i);
            Call("LoadDoc", d, null, null, null);
            Answer("This link can't be played", x => { says = string.Join(" ", Inside<TextBlock>(x).Select(t => t.Text)); Console.WriteLine("  FAILED: " + says); PressIn(x, "OK"); }, 40);
            w.LoadLink(real);
            Stopwatch clock = Stopwatch.StartNew();
            while ((double)Field("_videoLength") <= 0 && clock.ElapsedMilliseconds < 40000 && Field("_tube") != null) Wait(100);
            Console.WriteLine("  ready after " + clock.ElapsedMilliseconds + " ms, " + (double)Field("_videoLength") / 1000 + " s long, title: " + w.Title);
            Check("the link opens", (double)Field("_videoLength") > 1000 && Field("_tube") != null);
            if (Field("_tube") == null) return;
            Func<double> pos = () => (double)Field("_pos");
            Shot("221-link-loaded");
            FrameworkElement stage = C<FrameworkElement>("Stage"), frame = (FrameworkElement)Field("_tubeFrame");
            Point a = frame.TranslatePoint(new Point(), w), b = stage.TranslatePoint(new Point(), w);
            Check("two screens, and nothing in front of the player", !new Rect(a, new Size(frame.ActualWidth, frame.ActualHeight)).IntersectsWith(new Rect(b, new Size(stage.ActualWidth, stage.ActualHeight))) && frame.ActualWidth >= 270, a + " " + frame.ActualWidth + "x" + frame.ActualHeight + " / " + b);
            w.Seek(9000); Wait(1800);
            Check("going to a place doesn't start it", !(bool)Field("_playing") && Math.Abs(pos() - 9000) < 300, pos() + " " + Field("_playing"));
            Call("PlayPause");
            Wait(6000);
            double p1 = C<PreviewView>("Preview").Time;
            Wait(2000);
            double p2 = C<PreviewView>("Preview").Time;
            Console.WriteLine("  playing: " + p1 + " then " + p2 + ", in the player " + ((TubePlayer)Field("_tube")).Now + ", " + ((TubePlayer)Field("_tube")).IsPlaying);
            Check("it plays, and the subtitles run along", p2 - p1 > 1200 && p2 - p1 < 3000 && p1 > 9500, p1 + " " + p2);
            Call("PlayPause"); Wait(1500);
            double p3 = pos(); Wait(1200);
            w.Seek(60000); Wait(2500);
            Check("also when it has played before", !(bool)Field("_playing") && Math.Abs(pos() - 60000) < 400, pos() + " " + Field("_playing"));
            w.Seek(p3); Wait(1500); p3 = pos();
            Check("pause holds it", Math.Abs(pos() - p3) < 60 && !(bool)Field("_playing") && !((TubePlayer)Field("_tube")).IsPlaying, p3 + " " + pos());
            string file = Path.Combine(outDir, "link.ass");
            File.WriteAllText(file, Doc.ToAss());
            typeof(MainWindow).GetField("_fileKey", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, file);
            Call("RememberVideo");
            typeof(MainWindow).GetField("_saved", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, Field("_last"));
            Call("LoadDoc", SubDoc.CreateNew(), null, null, "nothing.ass");
            Check("another file has no link", Field("_tube") == null);
            w.OpenAny(file);
            Wait(500);
            Check("and it comes back with its file", Field("_tube") != null && TubeLink.IdOf((string)Field("_link")) == TubeLink.IdOf(real));
            Call("ForgetVideo");
            Check("closed again", Field("_tube") == null && C<FrameworkElement>("NoVideo").IsVisible && stage.HorizontalAlignment == HorizontalAlignment.Center);
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        static void UnsureWords()
        {
            string kept = Doc.ToAss();
            Call("LoadDoc", SubDoc.CreateNew(), null, null, null);
            FrameworkElement bar = C<FrameworkElement>("CheckBar");
            Check("nothing to check at first", !bar.IsVisible);
            SpeechResult r = Sung("I have a frend here", "All is fine", "What are you doing there", "Wrong wrong wrong wrong");
            r.Segments[0].Words[3].Unsure = true;
            r.Segments[2].Words[0].Unsure = r.Segments[2].Words[4].Unsure = true;
            foreach (SpokenWord v in r.Segments[3].Words) v.Unsure = true;
            w.ApplySpeech(r, new SpeechOptions { MaxChars = 42, Replace = true }, new List<SubLine>());
            Wait(200);
            TextBlock says = C<TextBlock>("CheckText");
            Check("it says how many", bar.IsVisible && says.Text.StartsWith("4 places to check"), says.Text);
            Shot("210-to-check");
            Click("CheckStartBtn");
            Wait(200);
            Check("the first word is selected", Line == Doc.Lines[0] && C<RichTextBox>("Rich").Selection.Text == "frend" && says.Text == "Is it \"frend\"? 4 left", says.Text + " / " + C<RichTextBox>("Rich").Selection.Text);
            Check("with a line under it", ((IEnumerable<Rect>)typeof(MainWindow).GetMethod("UnsurePlaces", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(w, null)).Count() == 1);
            Shot("211-is-it");
            Call("Pause");
            C<RichTextBox>("Rich").Selection.Text = "friend";
            Check("another word is an answer too", Util.StripTags(Doc.Lines[0].Text) == "I have a friend here" && Doc.Lines[0].Unsure == null && says.Text == "Good! 3 left", Doc.Lines[0].Text + " / " + Doc.Lines[0].Unsure + " / " + says.Text);
            Click("CheckSkipBtn");
            Check("the next subtitle", Line == Doc.Lines[2] && says.Text.StartsWith("Is it \"What\"?"), says.Text);
            Click("CheckRightBtn");
            Check("the second word in it", Line == Doc.Lines[2] && says.Text == "Is it \"there\"? 2 left" && Doc.Lines[2].Unsure == "4", says.Text);
            Click("CheckRightBtn");
            Check("a whole subtitle is one question", Line == Doc.Lines[3] && says.Text == "Is it \"Wrong wrong wrong wrong\"? 1 left" && C<RichTextBox>("Rich").Selection.Text.Trim() == "Wrong wrong wrong wrong", says.Text);
            Click("CheckRightBtn");
            Check("then all of it is checked", !bar.IsVisible && Doc.Lines.All(l => l.Unsure == null) && C<TextBlock>("StatusText").Text == "Everything is checked!", C<TextBlock>("StatusText").Text);
            w.Undo();
            Check("undo brings marks back", bar.IsVisible && Doc.Lines.Any(l => l.Unsure != null));
            Click("CheckCloseBtn");
            Check("the cross takes them all away", !bar.IsVisible && Doc.Lines.All(l => l.Unsure == null));
            // Typing in front of a marked word.
            Doc.Lines[0].Text = "one two three four"; Doc.Lines[0].Unsure = "1 3";
            C<ListView>("List").SelectedIndex = 0; Call("LoadEditor");
            Type("one new two three four");
            Check("marks stay with their words", Doc.Lines[0].Unsure == "2 4", Doc.Lines[0].Unsure);
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        static void TwoLanguages()
        {
            string kept = Doc.ToAss();
            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Text = "Hall\u00F3, hvernig hefur \u00FE\u00FA \u00FEa\u00F0?"; d.Lines[0].Original = "Hello, how are you?";
            d.Add(3000, 6000, "Red", "\u00C9g er h\u00E9r"); d.Lines[1].Original = "I am here";
            Call("LoadDoc", d, null, null, null);
            Wait(400);
            w.Seek(1000); Wait(300);
            Check("one language on the video", !Shown().Contains("Hello") && C<ToggleButton>("BothBtn").IsVisible, Shown());
            Click("BothBtn");
            Wait(500);
            Check("both languages on the video", Shown().Contains("Hello, how are you?") && Shown().Contains("Hall\u00F3"), Shown());
            Shot("190-both-languages");
            w.Undo(); Wait(500);
            Check("undo takes it back", !Shown().Contains("Hello") && C<ToggleButton>("BothBtn").IsChecked == false, Shown());
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
            Check("no button without a translation", !C<ToggleButton>("BothBtn").IsVisible || Doc.HasOriginals);
        }

        /// <summary>Talks over a video with a microphone that is only made of numbers.</summary>
        static void Voiceover()
        {
            string dir = Path.Combine(outDir, "voicetest"), video = Path.Combine(dir, "film.mp4"), ffmpeg = SpeechTools.FindOnPath("ffmpeg.exe");
            if (ffmpeg == null) { Console.WriteLine("no ffmpeg, so no voiceover test"); return; }
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ffmpeg, "-y -v error -f lavfi -i testsrc2=size=640x360:rate=30:duration=9 -f lavfi -i sine=frequency=700:duration=9 -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac \"" + video + "\"") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit();
            MicIn.Fake = i => (short)(Math.Sin(i * 2 * Math.PI * 300 / 48000) * 9000);
            MainWindow.CountDown = 0.5;
            Border card = C<Border>("VoiceCard");
            Click("VoiceBtn");
            Check("without a video it says what to do", card.Visibility != Visibility.Visible && C<TextBlock>("StatusText").Text.StartsWith("Load a video"), C<TextBlock>("StatusText").Text);
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            d.Add(1000, 2500, "Default", @"{\c&H3B3BFF&}Hello and welcome!"); d.Add(3000, 5000, "Default", "This is my own voice."); d.Add(5200, 5900, "Default", "[door slams]"); d.Add(6000, 8000, "Default", "And now I say goodbye.");
            Call("LoadDoc", d, null, null, null);
            w.LoadVideo(video);
            for (int i = 0; i < 60 && C<MediaElement>("Media").NaturalVideoWidth == 0; i++) Wait(100);
            Wait(600);
            Click("VoiceBtn");
            VoicePanel panel = card.Child as VoicePanel;
            w.UpdateLayout();
            Check("the panel is there in the place of the editor", card.Visibility == Visibility.Visible && C<FrameworkElement>("Editor").Visibility == Visibility.Hidden && panel != null && card.ActualHeight > 150, card.ActualHeight.ToString("0"));
            Wait(300);
            Check("it says what comes first", panel.Say.Text == "Hello and welcome!" && panel.Next.Text == "This is my own voice.", panel.Say.Text + " / " + panel.Next.Text);
            Check("nothing to save or delete yet", !panel.SaveVideo.IsEnabled && !panel.SaveSound.IsEnabled && panel.Delete.Visibility != Visibility.Visible);
            Shot("500-voice");
            w.Seek(0);
            Action press = () => { panel.Record.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); };
            press();
            Wait(120);
            Check("it counts down first", panel.State.Text == "Get ready" && panel.Say.Text == "1" && !panel.SaveVideo.IsEnabled && System.Windows.Automation.AutomationProperties.GetName(panel.Record) == "Stop", panel.State.Text + " " + panel.Say.Text);
            Shot("501-voice-count");
            Wait(2400);
            Check("then it records and shows the words", panel.State.Text == "Say it now" && panel.Say.Text == "Hello and welcome!", panel.State.Text + " / " + panel.Say.Text);
            Check("the video is silent without headphones", C<MediaElement>("Media").IsMuted);
            Shot("502-voice-record");
            Wait(2600);
            press();
            Wait(300);
            VoiceTakes takes = (VoiceTakes)typeof(MainWindow).GetField("_takes", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w);
            Check("one recording that starts where the video was", takes.All.Count == 1 && takes.All[0].Start >= 0 && takes.All[0].Start < 160 && takes.All[0].End > 3500 && takes.All[0].End < 5600, takes.All.Count == 0 ? "none, " + panel.State.Text : takes.All[0].Start.ToString("0") + " to " + takes.All[0].End.ToString("0"));
            List<double> shifts = (List<double>)typeof(MainWindow).GetField("_shifts", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w);
            double middle = shifts.OrderBy(x => x).ElementAt(shifts.Count / 2);
            Check("video and microphone stay together", shifts.Count > 60 && shifts.Count(x => Math.Abs(x - middle) < 45) > shifts.Count * 0.9, shifts.Count + " looks, middle " + middle.ToString("0") + ", from " + shifts.Min().ToString("0") + " to " + shifts.Max().ToString("0"));
            Check("it went back to the start and says what to do", panel.State.Text.StartsWith("Recorded!") && Math.Abs(C<PreviewView>("Preview").Time - takes.All[0].Start) < 60, panel.State.Text);
            Check("now it can be saved and deleted", panel.SaveVideo.IsEnabled && panel.SaveSound.IsEnabled && panel.Delete.Visibility == Visibility.Visible);
            Shot("503-voice-done");

            // Playing it.
            Call("PlayPause");
            Wait(1500);
            VoiceOut voice = (VoiceOut)typeof(MainWindow).GetField("_voice", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w);
            Check("the voice plays with the video", voice != null && (!voice.Works || voice.Jumps < 8), voice == null ? "no voice" : voice.Jumps + " jumps");
            int jumps = voice == null ? 0 : voice.Jumps;
            Wait(1200);
            Check("and stays together with it", voice != null && voice.Jumps - jumps <= 2, voice == null ? "" : jumps + " then " + voice.Jumps);
            Check("the video is quieter meanwhile", !C<MediaElement>("Media").IsMuted && C<MediaElement>("Media").Volume < 0.2, C<MediaElement>("Media").Volume.ToString("0.00"));
            Call("PlayPause");
            Wait(200);
            Check("the voice stops with the video", typeof(MainWindow).GetField("_voice", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w) == null);

            // Only one subtitle again.
            C<ListView>("List").SelectedIndex = 1;
            Wait(150);
            panel.One.IsChecked = true;
            MicIn.Fake = i => (short)(Math.Sin(i * 2 * Math.PI * 500 / 48000) * 9000);
            press();
            for (int i = 0; i < 70 && System.Windows.Automation.AutomationProperties.GetName(panel.Record) == "Stop"; i++) Wait(100);
            Check("one subtitle is recorded again, and it stops by itself", takes.All.Any(t => Math.Abs(t.Start - 2750) < 30 && t.End > 5300 && t.End < 5560), string.Join(" ", takes.All.Select(t => t.Start.ToString("0") + "-" + t.End.ToString("0"))));
            panel.One.IsChecked = false;

            // From the middle of a subtitle it goes back, so the first word isn't missing.
            w.Seek(3300);
            press(); Wait(1200); press(); Wait(300);
            Check("in the middle of a subtitle it starts from its beginning", takes.All.Any(t => Math.Abs(t.Start - 2750) < 30), string.Join(" ", takes.All.Select(t => t.Start.ToString("0") + "-" + t.End.ToString("0"))));

            // A jump in the video ends the recording, and nothing is lost.
            w.Seek(6000);
            press();
            Wait(2000);
            w.Seek(500);
            Wait(300);
            Check("a click on the timeline ends the recording", System.Windows.Automation.AutomationProperties.GetName(panel.Record) == "Record" && takes.All.Any(t => Math.Abs(t.Start - 6000) < 90 && t.End > 6700), string.Join(" ", takes.All.Select(t => t.Start.ToString("0") + "-" + t.End.ToString("0"))));
            press(); Wait(100); press(); Wait(200);
            Check("stopping during the countdown changes nothing", takes.All.Count(t => t.Start < 400 && t.End < 400) == 0 && System.Windows.Automation.AutomationProperties.GetName(panel.Record) == "Record");
            MicIn.Fake = i => 0;
            int count = takes.All.Count;
            w.Seek(0);
            press(); Wait(1800); press(); Wait(200);
            Check("a dead microphone gives a hint and no empty recording", takes.All.Count == count && panel.State.Text.StartsWith("Nothing was heard"), panel.State.Text);

            // Saving, with and without ffmpeg.
            string path = Environment.GetEnvironmentVariable("PATH");
            foreach (bool with in new[] { true, false })
            {
                if (!with) { if (!File.Exists(SpeechTools.Python)) break; Environment.SetEnvironmentVariable("PATH", string.Join(";", path.Split(';').Where(x => x.Length > 0 && !File.Exists(Path.Combine(x.Trim('"'), "ffmpeg.exe"))))); }
                string to = Path.Combine(dir, with ? "saved.mp4" : "saved 2.mp4"), name = with ? "with ffmpeg: " : "without ffmpeg: ";
                try { Call("SaveVoiceTo", to, true); }
                finally { Environment.SetEnvironmentVariable("PATH", path); }
                string wav = Path.Combine(dir, "back.wav");
                if (File.Exists(to)) using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ffmpeg, "-y -v error -i \"" + to + "\" -ac 1 -ar 48000 \"" + wav + "\"") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit();
                float[] heard = File.Exists(wav) ? VoiceSound.Read(wav).Select(q => q / 32768f).ToArray() : new float[0];
                Func<double, double, double, double> has = (a, b, high) => { double c = 0, e = 0; int k = (int)(a * 48000), z = Math.Min(heard.Length, (int)(b * 48000)); for (int i = k; i < z; i++) { c += heard[i] * Math.Cos(i * 2 * Math.PI * high / 48000); e += heard[i] * Math.Sin(i * 2 * Math.PI * high / 48000); } return 2 * Math.Sqrt(c * c + e * e) / Math.Max(1, z - k); };
                Check(name + "the saved video has the new voice, and the old one around it", heard.Length > 8.8 * 48000 && heard.Length < 9.3 * 48000 && has(3, 5, 500) > 0.1 && has(3, 5, 300) < 0.01 && has(1, 2.5, 300) > 0.1, (heard.Length / 48000.0).ToString("0.00") + " s, " + has(3, 5, 500).ToString("0.000") + " " + has(3, 5, 300).ToString("0.000") + " " + has(1, 2.5, 300).ToString("0.000"));
                Check(name + "the video is still there under it", has(1, 2.5, 700) > 0.005 && has(8.4, 8.9, 700) > has(1, 2.5, 700) * 3, has(1, 2.5, 700).ToString("0.000") + " " + has(8.4, 8.9, 700).ToString("0.000"));
            }
            string alone = Path.Combine(dir, "voice.wav");
            Call("SaveVoiceTo", alone, false);
            Check("the voice alone is as long as the video", File.Exists(alone) && Math.Abs(new FileInfo(alone).Length / 192000.0 - 9) < 0.15, File.Exists(alone) ? (new FileInfo(alone).Length / 192000.0).ToString("0.00") : "no file");
            Call("SaveVoiceTo", video, true);
            Check("the video itself is never overwritten", panel.State.Text.StartsWith("Choose another name"), panel.State.Text);

            // It is there again the next time.
            count = takes.All.Count;
            Click("VoiceBtn");
            Check("closing brings the editor back", card.Visibility != Visibility.Visible && C<FrameworkElement>("Editor").Visibility == Visibility.Visible && Math.Abs(C<MediaElement>("Media").Volume - 0.5) < 0.01);
            Call("ForgetVideo");
            w.LoadVideo(video);
            for (int i = 0; i < 60 && C<MediaElement>("Media").NaturalVideoWidth == 0; i++) Wait(100);
            Wait(500);
            typeof(MainWindow).GetField("_takesOf", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, null);
            Click("VoiceBtn");
            takes = (VoiceTakes)typeof(MainWindow).GetField("_takes", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w);
            Check("all recordings are there again", takes.All.Count == count && count > 1, takes.All.Count + " of " + count);
            Shot("504-voice-again");
            Click("VoiceBtn");
            MicIn.Fake = i => 0;
            MainWindow.CountDown = 3;
        }

        static void MiniVideo()
        {
            Click("MiniBtn");
            Wait(300);
            MiniPlayer mini = Field("_mini") as MiniPlayer;
            Check("the mini player opens on top", mini != null && mini.IsVisible && mini.Topmost, "");
            if (mini == null) return;
            mini.Left = -4000;
            double shape = mini.ActualWidth / mini.ActualHeight, want = C<FrameworkElement>("Stage").ActualWidth / C<FrameworkElement>("Stage").ActualHeight;
            Check("in the shape of the video", Math.Abs(shape - want) < 0.05, shape + " / " + want);
            mini.Width = 600; Wait(250);
            Check("and it keeps it", Math.Abs(mini.ActualWidth / mini.ActualHeight - want) < 0.05, mini.ActualWidth + "x" + mini.ActualHeight);
            Shot("191-mini", (FrameworkElement)mini.Content);
            Inside<Button>(mini).First(b => (b.ToolTip as string) == "Play or pause").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Wait(100);
            Check("its button plays", (bool)Field("_playing"));
            Call("Pause");
            mini.Close();
            Check("closed again", Field("_mini") == null);
            Click("MiniBtn"); Wait(200);
            mini = (MiniPlayer)Field("_mini");
            Check("it remembers its size", Math.Abs(mini.Width - 600) < 3, mini.Width.ToString());
            Check("the tests stay off the screen", mini.Left < -3000);
            mini.Left = -4000;
            Click("MiniBtn");
            Check("the button closes it too", Field("_mini") == null);
        }

        static void Tracks(string dir)
        {
            string two = Path.Combine(dir, "two.mkv");
            if (!File.Exists(two)) { Console.WriteLine("  no video with two sounds"); return; }
            SoundTracks.Want("");
            AppSettings.Set("tracklanguage", "hin");
            Loads(two);
            ComboBox box = C<ComboBox>("TrackBox");
            for (int i = 0; i < 60 && !box.IsVisible; i++) Wait(50);
            Check("two sounds to choose from", box.IsVisible && box.Items.Count == 2 && box.SelectedIndex == 0, box.Items.Count + " " + box.SelectedIndex);
            Func<double> early = () => { double peak = 0, loud = 0; for (int i = 0; i < 60 && (Field("_reading") != null || Line2.Sound == null); i++) Wait(50); if (Line2.Sound != null) Line2.Sound.Read(300, 1500, out peak, out loud); return loud; };
            double first = early();
            Check("the waves of the first one", first < 0.05, first.ToString());
            string asked = null;
            Answer("Hear it here too?", x => { asked = string.Join(" ", Inside<TextBlock>(x).Select(t => t.Text)); PressIn(x, "Make a copy"); });
            box.SelectedIndex = 1;
            for (int i = 0; i < 200 && (Field("_copying") != null || !(bool)Field("_hasVideo") || !(bool)Field("_playsCopy")); i++) Wait(50);
            double other = early();
            Check("the waves of the other one", other > 0.1 && asked != null && asked.Contains("English"), other + " " + asked);
            Check("and the preview plays it", (bool)Field("_playsCopy") && (bool)Field("_hasVideo") && (string)Field("_mediaPath") == two);
            Shot("192-tracks");
            Check("the language counts for the next video", AppSettings.Get("tracklanguage", "") == "eng");
            box.SelectedIndex = 0;
            for (int i = 0; i < 100 && !(bool)Field("_hasVideo"); i++) Wait(50);
            Check("back to the first one", !(bool)Field("_playsCopy") && early() < 0.05);
            Loads(Path.Combine(Path.GetDirectoryName(outDir), "speechtest", "speech.mp4"));
            Wait(400);
            Check("no choice with one sound", !box.IsVisible);
            AppSettings.Set("tracklanguage", "");
            Call("ForgetVideo");
        }

        /// <summary>Every surface with a dark and a light theme: it must load, look right, and text must stay readable.</summary>
        static void Surfaces()
        {
            string kept = Doc.ToAss();
            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Text = "Glass and {\\c&H0000FF&}light{\\c}";
            for (int i = 1; i < 6; i++) d.Add(i * 3000, i * 3000 + 2500, i % 2 == 0 ? "Red" : "Default", "Line number " + i);
            Call("LoadDoc", d, null, null, null);
            foreach (Surface s in Surface.All)
                foreach (int theme in new[] { 0, 2, Array.FindIndex(Look.Themes, t => t.Name == "Light") })
                {
                    Look.Theme t = Look.Themes[theme];
                    Look.Apply(t.Background, t.Accent);
                    Surface.Now = s;
                    w.UpdateLayout();
                    Border card = C<Border>("ListCard");
                    CornerRadius round = card.CornerRadius;
                    Check(s.Name + " on " + t.Name, Math.Abs(round.TopLeft - s.Card) < 0.1 && Look.Name == t.Name && Look.Contrast(Ui.Text, Ui.Bg) > 5, round + " " + Look.Contrast(Ui.Text, Ui.Bg));
                    if (theme == 0 || (theme != 2 && s.Clear)) Shot("200-" + s.Name.Replace(" ", "-").ToLower() + "-" + t.Name.ToLower());
                }
            Look.Apply(Look.Themes[2].Background, Look.Themes[2].Accent);
            Surface.Now = Surface.All.First(x => x.Name == "Liquid glass");
            Shot("201-glass-midnight");
            Surface.ReadAgain();
            Check("the surface is remembered", Surface.Now.Name == "Liquid glass");
            Check("the desktop shines through", w.Background is DrawingBrush);
            Stopwatch move = Stopwatch.StartNew();
            for (int i = 0; i < 100; i++) w.Left = -4000 - i;
            Console.WriteLine("  moving a glass window: " + move.ElapsedMilliseconds / 100.0 + " ms");
            w.Left = -4000;
            string real = Backdrop.OtherFile;
            Backdrop.OtherFile = Path.Combine(outDir, "settings.txt");
            Look.Apply(Look.Background, Look.Accent);
            Check("a picture that is none is no problem", !(w.Background is DrawingBrush));
            Backdrop.OtherFile = real;
            Look.Apply(Look.Background, Look.Accent);
            SettingsWindow set = new SettingsWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
            set.Show();
            Wait(500);
            Inside<ToggleButton>(set).First(b => b.Content as string == "Look").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Wait(200);
            Shot("202-settings-style", (FrameworkElement)set.Content);
            Inside<Button>(set).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Style Retro").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Wait(200);
            Check("one click changes it", Surface.Now.Name == "Retro" && C<Border>("ListCard").CornerRadius.TopLeft == 0);
            set.Close();
            Look.Apply(Look.Themes[0].Background, Look.Themes[0].Accent);
            Surface.Now = Surface.All.First(x => x.Name == "Normal");
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        static string VoicePrint(int seed) { byte[] b = new byte[256]; new Random(seed).NextBytes(b); return Convert.ToBase64String(b); }

        static void WhoIsThis()
        {
            string kept = Doc.ToAss();
            Names.Set("Moxxie", "Neon pink");
            Func<SpeechResult> talk = () =>
            {
                SpeechResult r = Sung("Hello there my friend", "Hi sir", "Where have you been", "In the office sir", "Good");
                int[] who = { 0, 1, 0, 1, 0 };
                for (int i = 0; i < 5; i++) { r.Segments[i].Who = who[i]; foreach (SpokenWord v in r.Segments[i].Words) v.Who = who[i]; }
                r.People = 2;
                r.Persons = new List<HeardPerson> { new HeardPerson { Voice = VoicePrint(1), Seconds = 6, Best = { new long[] { 2000, 4000 } } }, new HeardPerson { Name = "Moxxie", Voice = VoicePrint(2), Seconds = 4, Best = { new long[] { 7000, 8000 } } } };
                return r;
            };
            Call("LoadDoc", SubDoc.CreateNew(), null, null, null);
            SpeechOptions o = new SpeechOptions { Colors = true, Crew = true, MaxChars = 42, Effect = KaraokeMode.None, Replace = true };
            w.ApplySpeech(talk(), o, new List<SubLine>());
            Check("a known voice has its name and look", Doc.Lines.Count == 5 && Doc.Lines[1].Actor == "Moxxie" && Doc.Lines[1].Style == "Neon pink" && Doc.Lines[0].Actor == "Person 1" && Doc.Lines[0].Style == "Crew green", string.Join(" | ", Doc.Lines.Select(l => l.Actor + " " + l.Style)));
            Check("it says so", C<TextBlock>("StatusText").Text.StartsWith("I hear 2 people") || C<TextBlock>("StatusText").Text.Contains("I hear 2 people: green 3, Moxxie 2. Press Names"), C<TextBlock>("StatusText").Text);
            string says = null;
            Answer("Names", x =>
            {
                says = string.Join(" ", Inside<TextBlock>(x).Select(t => t.Text));
                TextBox name = Inside<TextBox>(x).First(t => t.Text == "Person 1");
                name.Text = "Blitz";
                Shot("183-who", (FrameworkElement)x.Content);
                PressIn(x, Inside<Button>(x).Select(b => b.Content as string).First(c => c != null && c.StartsWith("Use on")));
            });
            Click("NamesBtn");
            Check("the window asks who it is", says != null && says.Contains("knows them again"), says);
            Check("the new name is on all lines", Doc.Lines.Count(l => l.Actor == "Blitz") == 3 && Doc.People.ContainsKey("Blitz") && !Doc.People.ContainsKey("Person 1") && Names.Find("Blitz").Look == "Crew green", string.Join(" ", Doc.Lines.Select(l => l.Actor)));
            Check("and the voice is remembered", Voices.Knows("Blitz") && Voices.Knows("Moxxie"));
            SubDoc again = SubDoc.ParseAss(Doc.ToAss());
            Check("saved with the file", again.People["Blitz"].Voice == VoicePrint(1) && again.Lines[0].Actor == "Blitz");
            // Listening again in a file where the lines have names already.
            SpeechResult second = talk();
            second.Persons[1].Name = null;
            w.ApplySpeech(second, new SpeechOptions { Colors = true, Paint = second.Segments, Effect = KaraokeMode.None }, Doc.Lines.ToList());
            Check("names that are there stay", string.Join(" ", Doc.Lines.Select(l => l.Actor)) == "Blitz Moxxie Blitz Moxxie Blitz", string.Join(" ", Doc.Lines.Select(l => l.Actor)));
            foreach (string n in new[] { "Blitz", "Moxxie" }) { Names.Set(n, null); Voices.Forget(n); }
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        /// <summary>
        /// Somebody who clicks and types everywhere without thinking. Whatever happens, the app must go on, the list and the file must
        /// say the same, and undo must find the way back.
        /// </summary>
        static void Monkey(int seed, int steps)
        {
            Random dice = new Random(seed);
            // These open windows of Windows itself, which nobody here could close.
            string[] never = { "LinkBtn", "LinkBtn2", "OpenBtn", "SaveBtn", "VideoBtn", "ExportBtn", "ExportYouTubeBtn", "SendYouTubeBtn", "ExportSrtBtn", "UpdateBtn" };
            Window[] mine = { w };
            Dictionary<string, int> odd = new Dictionary<string, int>();
            string step = "start";
            // Any window that opens is played with for a moment and closed.
            DispatcherTimer close = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            close.Tick += delegate
            {
                Window x = Application.Current.Windows.Cast<Window>().Where(v => !mine.Contains(v) && v.IsVisible).LastOrDefault();
                if (x == null) return;
                try
                {
                    List<ButtonBase> inside = Inside<ButtonBase>(x).Where(b => b.IsVisible && b.IsEnabled && !(b is RadioButton) && !new[] { "Whole", "Copy", "Save", "Start", "Download", "Make my", "Translate", "Listen", "Choose", "Uninstall", "Move", "Show", "Update", "Folder", "Open" }.Any(n => (b.Content as string ?? "x").StartsWith(n))).ToList();
                    if (inside.Count > 0 && dice.Next(4) > 0) { ButtonBase b = inside[dice.Next(inside.Count)]; step += " > " + x.Title + ":" + (b.Content as string ?? b.Name); ToggleButton t = b as ToggleButton; 
                        // Not right here: a window that opens from it would stop this timer, and nobody would close it.
                        x.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!x.IsVisible) return;
                            if (t != null) t.IsChecked = t.IsChecked != true;
                            try { b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
                            catch (Exception ex) { failed++; Console.WriteLine("CRASH in " + step + ": " + ex); }
                        }));
                    }
                    else x.Close();
                }
                catch (Exception ex) { failed++; Console.WriteLine("CRASH in " + step + ": " + ex); x.Close(); }
            };
            close.Start();
            Application.Current.DispatcherUnhandledException += (o, e) => Console.WriteLine("  while: " + step);
            SubDoc d = SubDoc.CreateNew();
            for (int i = 0; i < 12; i++) d.Add(3000 + i * 1500, 4400 + i * 1500, i % 3 == 0 ? "Red" : "Default", "Line " + i + " with {\\i1}some{\\i0} words");
            Call("LoadDoc", d, null, null, null);
            typeof(MainWindow).GetField("_saved", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, null);
            string first = Doc.ToAss();
            List<ButtonBase> all = Inside<ButtonBase>((FrameworkElement)w.Content);
            RichTextBox rich = C<RichTextBox>("Rich");
            string[] texts = { "Hello", "i am  here ,ok", "\u266A la \u266A", "\u00DE\u00FA og \u00E9g", "\u65E5\u672C\u8A9E", "- Hi", "Blitz: yo", "{\\b1}x", "", " ", "a\nb", "\uD83D\uDE00", "\\N", "<i>" };
            Stopwatch clock = Stopwatch.StartNew(), one = new Stopwatch();
            long slowest = 0; string slow = "";
            // When it hangs, this says where.
            System.Threading.Thread main = System.Threading.Thread.CurrentThread;
            int at = 0;
            bool over = false;
            new System.Threading.Thread(() =>
            {
                int seen = -1, same = 0;
                while (!over)
                {
                    System.Threading.Thread.Sleep(1000);
                    same = at == seen ? same + 1 : 0;
                    seen = at;
                    if (same < 25) continue;
#pragma warning disable 618
                    main.Suspend();
                    StackTrace trace = null;
                    try { trace = new StackTrace(main, false); } finally { main.Resume(); }
#pragma warning restore 618
                    Console.WriteLine("CRASH it hangs in " + step + "\r\n" + string.Join("\r\n", trace.ToString().Split('\n').Select(l => l.TrimEnd()).Take(40)));
                    Environment.Exit(1);
                }
            }) { IsBackground = true }.Start();
            // The last steps are in this file.
            StreamWriter diary = new StreamWriter(Path.Combine(outDir, "monkey-diary.txt")) { AutoFlush = true };
            for (int n = 0; n < steps && failed == 0; n++)
            {
                diary.WriteLine(clock.ElapsedMilliseconds + " " + step);
                at = n;
                one.Restart();
                try
                {
                    int what = dice.Next(100);
                    if (what < 34)
                    {
                        if (n % 40 == 0) all = Inside<ButtonBase>((FrameworkElement)w.Content);
                        List<ButtonBase> can = all.Where(b => b.IsVisible && b.IsEnabled && !never.Contains(b.Name)).ToList();
                        ButtonBase x = can[dice.Next(can.Count)];
                        step = n + " click " + (x.Name.Length > 0 ? x.Name : System.Windows.Automation.AutomationProperties.GetName(x) + " " + x.Content);
                        ToggleButton t = x as ToggleButton;
                        if (t != null && !(t.TemplatedParent is ComboBox)) t.IsChecked = t.IsChecked != true;
                        if (!(x.TemplatedParent is ComboBox) && !(x is RepeatButton)) x.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    }
                    else if (what < 46) { step = n + " select"; ListView list = C<ListView>("List"); if (Doc.Lines.Count > 0) { if (dice.Next(4) == 0) { list.SelectedItems.Clear(); for (int i = dice.Next(1, 5); i > 0; i--) { SubLine l = Doc.Lines[dice.Next(Doc.Lines.Count)]; if (!list.SelectedItems.Contains(l)) list.SelectedItems.Add(l); } } else list.SelectedIndex = dice.Next(Doc.Lines.Count); } }
                    else if (what < 60) { step = n + " type"; if (Line != null && rich.IsVisible && rich.IsEnabled) { string s = texts[dice.Next(texts.Length)]; if (dice.Next(2) == 0) Type(s); else { rich.CaretPosition = rich.Document.ContentEnd; if (s.Length > 0) Keys(s.Replace("\n", "")); } } }
                    else if (what < 68) { step = n + " mark letters"; TextPointer a = rich.Document.ContentStart.GetPositionAtOffset(dice.Next(0, 30)), b = rich.Document.ContentStart.GetPositionAtOffset(dice.Next(0, 30)); if (a != null && b != null) rich.Selection.Select(a, b); }
                    else if (what < 76) { ComboBox box = Inside<ComboBox>((FrameworkElement)w.Content).Where(c => c.IsVisible && c.IsEnabled && c.Items.Count > 0 && c.Name != "FormatBox").OrderBy(c => dice.Next()).FirstOrDefault(); if (box != null) { step = n + " choose in " + box.Name; int i = dice.Next(box.Items.Count); ComboBoxItem item = box.Items[i] as ComboBoxItem; if (item == null || item.IsEnabled) box.SelectedIndex = i; } }
                    else if (what < 80) { TextBox box = Inside<TextBox>((FrameworkElement)w.Content).Where(t => t.IsVisible && t.IsEnabled && !t.IsReadOnly).OrderBy(t => dice.Next()).FirstOrDefault(); if (box != null) { step = n + " write in " + box.Name; box.Focus(); box.Text = new[] { "0:00:02.00", "5", "-3", "abc", "", "99:99:99.99", "0,5", "\u221E" }[dice.Next(8)]; rich.Focus(); } }
                    else if (what < 88)
                    {
                        step = n + " drag on the timeline";
                        TimelineView line = Line2;
                        Point a = new Point(dice.NextDouble() * line.ActualWidth, dice.NextDouble() * line.ActualHeight);
                        line.Press(a, System.Windows.Input.ModifierKeys.None, 1);
                        for (int i = 0; i < 3; i++) line.MoveTo(new Point(dice.NextDouble() * line.ActualWidth, a.Y), System.Windows.Input.ModifierKeys.None);
                        line.Release();
                    }
                    else if (what < 95) { step = n + " undo and redo"; for (int i = dice.Next(1, 6); i > 0; i--) w.Undo(); for (int i = dice.Next(0, 5); i > 0; i--) w.Redo(); }
                    else if (what < 97) { step = n + " seek"; w.Seek(dice.Next(-1000, 40000)); }
                    else if (what < 98) { step = n + " size"; w.Width = dice.Next(1250, 1700); w.Height = dice.Next(640, 1000); }
                    else { step = n + " save and open"; string s = Doc.ToAss(); Call("LoadDoc", SubDoc.ParseAss(s), null, "monkey", null); if (Doc.ToAss() != s) { Check(step, false, "the file is not the same after it was opened again"); File.WriteAllText(Path.Combine(outDir, "monkey-a.ass"), s); File.WriteAllText(Path.Combine(outDir, "monkey-b.ass"), Doc.ToAss()); } }
                    if (dice.Next(6) == 0) Wait(dice.Next(1, 25)); else w.UpdateLayout();
                    // The tour covers everything and has its own test.
                    TourView tour = Field("_tour") as TourView;
                    if (tour != null) tour.End();
                    if (!C<ListView>("List").Items.Cast<SubLine>().SequenceEqual(Doc.Lines)) Check(step, false, "the list shows something else than the file");
                    string now = Doc.ToAss(), last = (string)Field("_last");
                    if (now != last) { File.WriteAllText(Path.Combine(outDir, "monkey-a.ass"), last); File.WriteAllText(Path.Combine(outDir, "monkey-b.ass"), now); Check(step, false, "a change that undo knows nothing about"); }
                    if (Doc.Lines.Any(l => l.Start < 0 || l.End < l.Start)) Check(step, false, "impossible times: " + string.Join(" ", Doc.Lines.Where(l => l.Start < 0 || l.End < l.Start).Select(l => l.Start + "-" + l.End)));
                    if (Doc.Lines.Count == 0 && dice.Next(3) == 0) Call("AddLine", 1000.0);
                }
                catch (Exception ex) { failed++; Console.WriteLine("CRASH in " + step + ": " + (ex is TargetInvocationException ? ex.InnerException : ex)); }
                if (one.ElapsedMilliseconds > slowest) { slowest = one.ElapsedMilliseconds; slow = step; }
                if (one.ElapsedMilliseconds > 1500 && !step.Contains(" > ")) Console.WriteLine("  slow: " + one.ElapsedMilliseconds + " ms, " + step + ", " + Doc.Lines.Count + " lines, longest " + Doc.Lines.Select(l => l.Text.Length).DefaultIfEmpty(0).Max() + " letters, until " + Doc.Lines.Select(l => l.End).DefaultIfEmpty(0).Max() / 1000 + " s");
            }
            close.Stop();
            diary.Close();
            over = true;
            foreach (Window v in Application.Current.Windows.Cast<Window>().Where(v => !mine.Contains(v)).ToList()) v.Close();
            Console.WriteLine("  monkey " + seed + ": " + steps + " steps in " + clock.ElapsedMilliseconds / 1000 + " s, slowest " + slowest + " ms (" + slow + "), memory " + GC.GetTotalMemory(true) / 1000000 + " MB, last: " + step);
            Check("the monkey changed nothing that undo can't find", true);
        }

        /// <summary>Mistakes in the app don't close it and don't lose anything.</summary>
        static void Staying()
        {
            string kept = Doc.ToAss();
            Guard g = new Guard(Application.Current, w);
            SubDoc d = SubDoc.CreateNew();
            Call("LoadDoc", d, null, null, null);
            Type("Precious work");
            string says = null;
            int before = File.Exists(Log.FileName) ? File.ReadAllText(Log.FileName).Length : 0;
            Answer("Something went wrong", x => { says = string.Join(" ", Inside<TextBlock>(x).Select(t => t.Text)); PressIn(x, "OK"); });
            Exception same = null;
            try { throw new InvalidOperationException("a test mistake"); } catch (Exception ex) { same = ex; }
            g.Problem(same);
            Check("a mistake says that the work is safe", says != null && says.Contains("Your work is safe") && says.Contains("a test mistake"), says);
            // The guess of the time that is left.
            WorkClock c = new WorkClock(0);
            c.Report(3);
            Check("too early to say", c.Left(5) < 0 && WorkClock.Words(c.Left(5)).StartsWith("finding out"));
            c.Report(25);
            Check("by the work itself", Math.Abs(c.Left(60) - 180) < 1 && WorkClock.Words(180) == "about 3 minutes left" && WorkClock.Clock(3723) == "1:02:03" && WorkClock.Words(42) == "about 40 seconds left");
            c = new WorkClock(100);
            Check("by the last times", Math.Abs(c.Left(10) - 90) < 1);
            c.Report(50);
            Check("by both", Math.Abs(c.Left(40) - 50) < 1, c.Left(40).ToString());
            c.Report(20);
            Check("it never goes back", Math.Abs(c.Left(40) - 50) < 1 && c.Left(500) > 0);
            Stopwatch t0 = Stopwatch.StartNew();
            for (int i = 0; i < 200; i++) g.Problem(same);
            Check("the same mistake again and again asks nothing", t0.ElapsedMilliseconds < 1000 && Application.Current.Windows.Cast<Window>().Count(v => v.IsVisible) == 1);
            string log = File.ReadAllText(Log.FileName).Substring(before);
            Check("it is written down once, without the subtitles", log.Split(new[] { "a test mistake" }, StringSplitOptions.None).Length == 2 && !log.Contains("Precious"), log);
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        static SpeechResult Sung(params string[] lines)
        {
            SpeechResult r = new SpeechResult { Language = "en" };
            for (int i = 0; i < lines.Length; i++)
            {
                SpokenSegment s = new SpokenSegment { Start = 2000 + i * 5000, Text = lines[i], Timed = true };
                string[] words = lines[i].Split(' ');
                for (int j = 0; j < words.Length; j++) s.Words.Add(new SpokenWord { Text = words[j], Space = j < words.Length - 1, Start = s.Start + j * 500, End = s.Start + j * 500 + 400 });
                s.End = s.Words.Last().End;
                r.Segments.Add(s);
            }
            return r;
        }

        static void SongButton()
        {
            string kept = Doc.ToAss();
            Call("LoadDoc", SubDoc.CreateNew(), null, null, null);
            string says = null;
            bool words = true, start = true;
            Answer("Song", x =>
            {
                says = string.Join(" | ", Inside<ComboBox>(x).Where(c => c.IsVisible).Select(c => c.SelectedItem is ComboBoxItem ? ((ComboBoxItem)c.SelectedItem).Content as string : c.SelectedItem as string));
                words = Inside<TextBlock>(x).Any(t => t.Text == "The words" && t.IsVisible);
                start = Inside<Button>(x).First(b => (b.Content as string ?? "").Contains("song") || (b.Content as string ?? "").Contains("start")).IsEnabled;
                Shot("161-song", (FrameworkElement)x.Content);
                PressIn(x, "Close");
            });
            Click("SongBtn");
            Check("the song window", says == "Find out by itself | The look I use now | " + Ui.WordEffects[(int)KaraokeMode.CurrentWord] && !words && !start, says + " " + words + " " + start);

            SpeechOptions o = new SpeechOptions { Song = true, Notes = true, MaxChars = 38, Effect = KaraokeMode.CurrentWord, Replace = true };
            w.ApplySpeech(Sung("I will run away tonight", "And never look back"), o, new List<SubLine>());
            RichLine r = RichLine.Parse(Doc.Lines[0].Text, Doc.Lines[0].StyleObject, Doc.Lines[0].Duration);
            Check("the words, with notes around them", Doc.Lines.Count == 2 && r.Plain == "\u266A I will run away tonight \u266A" && r.Karaoke == KaraokeMode.CurrentWord, Doc.Lines.Count + " " + r.Plain + " " + r.Karaoke);
            Check("each word keeps its own time", r.Words.Count == 7 && Math.Abs(Doc.Lines[0].Start + r.Words[1].Start * 10 - 2000) <= 10 && Math.Abs(Doc.Lines[0].Start + r.Words[4].Start * 10 - 3500) <= 10, string.Join(" ", r.Words.Select(x => x.Start + "-" + x.End)));
            Check("it says that it is ready", C<TextBlock>("StatusText").Text.StartsWith("Your song is ready: 2 lines"), C<TextBlock>("StatusText").Text);
            C<ListView>("List").SelectedIndex = 0;
            Call("NotesOnLines", "\u266B");
            r = RichLine.Parse(Doc.Lines[0].Text, Doc.Lines[0].StyleObject, Doc.Lines[0].Duration);
            Check("another note keeps the times too", r.Plain == "\u266B I will run away tonight \u266B" && Math.Abs(Doc.Lines[0].Start + r.Words[4].Start * 10 - 3500) <= 10, r.Plain + " " + string.Join(" ", r.Words.Select(x => x.Start + "-" + x.End)));
            Call("NotesOnLines", new object[] { null });
            r = RichLine.Parse(Doc.Lines[0].Text, Doc.Lines[0].StyleObject, Doc.Lines[0].Duration);
            Check("and no note as well", r.Plain == "I will run away tonight" && r.Words.Count == 5 && Math.Abs(Doc.Lines[0].Start + r.Words[3].Start * 10 - 3500) <= 10, r.Plain + " " + string.Join(" ", r.Words.Select(x => x.Start + "-" + x.End)));
            w.Undo(); w.Undo();
            w.Seek(3600);
            Shot("162-song-ready");
            w.Undo();
            Check("one undo takes it all back", Doc.Lines.Count == 1 && Util.StripTags(Doc.Lines[0].Text) == "Write your subtitle here", Doc.Lines[0].Text);

            o = new SpeechOptions { Song = true, Notes = true, Caps = true, Look = "Neon pink", MaxChars = 38, Effect = KaraokeMode.Highlight, Replace = true };
            w.ApplySpeech(Sung("I will run away tonight"), o, new List<SubLine>());
            r = RichLine.Parse(Doc.Lines[0].Text, Doc.Lines[0].StyleObject, Doc.Lines[0].Duration);
            Check("with a look and big letters", r.Plain == "\u266A I WILL RUN AWAY TONIGHT \u266A" && Doc.Lines[0].Style == "Neon pink" && r.Karaoke == KaraokeMode.Highlight && r.Words.Count == 7, r.Plain + " " + Doc.Lines[0].Style + " " + r.Karaoke);
            C<ListView>("List").SelectedIndex = 0;
            Click("CapsBtn");
            Check("AA brings the small letters back", Util.StripTags(Doc.Lines[0].Text) == "\u266A I will run away tonight \u266A", Doc.Lines[0].Text);

            // The words that are there already.
            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Start = 2000; d.Lines[0].End = 5000; d.Lines[0].Text = "I will run away tonight";
            d.Add(6500, 9000, "Red", "And {\\c&H0000FF&}never{\\c} look back");
            d.Add(9500, 10500, "Default", "[door slams]");
            Call("LoadDoc", d, null, null, null);
            Answer("Song", x =>
            {
                says = Inside<ComboBox>(x).First(c => c.IsVisible).SelectedItem as string;
                Shot("163-song-own", (FrameworkElement)x.Content);
                PressIn(x, "Close");
            });
            Click("SongBtn");
            Check("it uses my words", says == "Use the subtitles I have now", says);
            List<SubLine> own = Doc.Lines.Take(2).ToList();
            o = new SpeechOptions { Song = true, Notes = true, Look = "Crew red", MaxChars = 38, Effect = KaraokeMode.Highlight, Replace = true };
            SpeechResult sung = Sung("I will run away tonight", "And never look back");
            o.Match = sung.Segments;
            w.ApplySpeech(sung, o, own);
            r = RichLine.Parse(Doc.Lines[1].Text, Doc.Lines[1].StyleObject, Doc.Lines[1].Duration);
            Check("they stay where they are", Doc.Lines.Count == 3 && Doc.Lines[1].Start == 6500 && Doc.Lines[1].End == 9000 && r.Plain == "\u266A And never look back \u266A" && Doc.Lines[1].Style == "Crew red" && Doc.Lines[2].Text == "[door slams]", string.Join(" / ", Doc.Lines.Select(l => l.Text)));
            string ytt = Path.Combine(outDir, "song.ytt");
            Check("and YouTube gets them", w.ExportTo(ytt) && File.ReadAllText(ytt).Contains("\u266A"));
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        /// <summary>The whole way with a real song, like the user does it.</summary>
        static void RealSong(string file)
        {
            Call("LoadDoc", SubDoc.CreateNew(), null, null, null);
            w.LoadVideo(file);
            Wait(1500);
            System.Diagnostics.Stopwatch time = System.Diagnostics.Stopwatch.StartNew();
            Answer("Song", x => PressIn(x, "Make my song"));
            Click("SongBtn");
            Console.WriteLine("  " + Path.GetFileName(file) + ": " + time.ElapsedMilliseconds / 1000 + " s, " + Doc.Lines.Count + " lines, " + C<TextBlock>("StatusText").Text);
            List<RichLine> all = Doc.Lines.Select(l => RichLine.Parse(l.Text, l.StyleObject, l.Duration)).ToList();
            Check("a real song", all.Count > 5 && all.All(r => r.Plain.StartsWith("\u266A ") && r.Plain.EndsWith(" \u266A") && r.Karaoke == KaraokeMode.CurrentWord));
            Console.WriteLine("  lines with measured word times: " + all.Count(r => r.Words != null) + ", overlaps: " + Doc.Lines.Zip(Doc.Lines.Skip(1), (a, b) => a.End > b.Start).Count(x => x) + ", longest line: " + all.Max(r => r.Plain.Length) + ", shortest: " + Doc.Lines.Min(l => l.Duration) + " ms");
            Console.WriteLine("  start/length/words: " + string.Join(" ", Doc.Lines.Select((l, i) => (l.Start / 1000.0).ToString("0.0") + "/" + l.Duration + "/" + (RichLine.WordMatches(all[i].Plain).Count - 2))));
            w.Seek(Doc.Lines[2].Start + Doc.Lines[2].Duration / 2);
            Shot("164-real-song");
        }

        /// <summary>Types like a keyboard does.</summary>
        static void Keys(string text)
        {
            RichTextBox r = C<RichTextBox>("Rich");
            foreach (char c in text)
            {
                System.Windows.Input.TextCompositionEventArgs e = new System.Windows.Input.TextCompositionEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, new System.Windows.Input.TextComposition(System.Windows.Input.InputManager.Current, r, c.ToString())) { RoutedEvent = UIElement.PreviewTextInputEvent };
                r.RaiseEvent(e);
                if (e.Handled) continue;
                r.Selection.Text = c.ToString();
                r.CaretPosition = r.Selection.End;
            }
        }

        static void BigLetters()
        {
            string kept = Doc.ToAss();
            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Text = "Look out! {\\c&H0000FF&}This{\\c} is a baby with a gun, over";
            d.Add(3000, 5000, "Default", "\u00DE\u00FA og \u00E9g, Blitz\\Nand I");
            d.Add(5000, 7000, "Default", "{\\t(0,500,\\fs60)}Custom \\Ncodes");
            d.Add(7000, 9000, "Default", "");
            Call("LoadDoc", d, null, null, null);
            ToggleButton caps = C<ToggleButton>("CapsBtn");
            Check("caps are off at first", caps.IsChecked == false);
            SelectText(" is a baby with a gun");
            Click("CapsBtn");
            Check("only the selected words", Util.StripTags(d.Lines[0].Text) == "Look out! This IS A BABY WITH A GUN, over" && d.Lines[0].Text.Contains("{\\c&H0000FF&}This{\\c"), d.Lines[0].Text);
            Check("they stay selected, and the button is on", C<RichTextBox>("Rich").Selection.Text == " IS A BABY WITH A GUN" && caps.IsChecked == true, C<RichTextBox>("Rich").Selection.Text);
            Shot("150-caps");
            Click("CapsBtn");
            Check("a second click brings the old letters back", Util.StripTags(d.Lines[0].Text) == "Look out! This is a baby with a gun, over" && caps.IsChecked == false, d.Lines[0].Text);
            C<ListView>("List").SelectAll();
            Click("CapsBtn");
            Check("all selected subtitles", Util.StripTags(d.Lines[0].Text) == "LOOK OUT! THIS IS A BABY WITH A GUN, OVER" && d.Lines[1].Text == "\u00DE\u00DA OG \u00C9G, BLITZ\\NAND I" && d.Lines[2].Text == "{\\t(0,500,\\fs60)}CUSTOM \\NCODES", string.Join(" | ", d.Lines.Select(l => l.Text)));
            Click("CapsBtn");
            Check("and all of them back", Util.StripTags(d.Lines[0].Text) == "Look out! This is a baby with a gun, over" && d.Lines[1].Text == "\u00DE\u00FA og \u00E9g, Blitz\\Nand I" && d.Lines[2].Text == "{\\t(0,500,\\fs60)}Custom \\Ncodes", string.Join(" | ", d.Lines.Select(l => l.Text)));
            for (int i = 0; i < 2; i++) w.Undo();
            Check("undo works too", Util.StripTags(Doc.Lines[0].Text) == "Look out! This is a baby with a gun, over", Doc.Lines[0].Text);

            // Text that was in capitals from the beginning.
            Doc.Lines[0].Text = "HELLO THERE. I'M BLITZ! WHAT DO I DO?";
            Names.Set("Blitz", "Fire");
            C<ListView>("List").SelectedIndex = 0;
            Call("LoadEditor");
            Check("the button sees capitals", caps.IsChecked == true);
            Click("CapsBtn");
            Check("normal letters, with names and sentences", Doc.Lines[0].Text == "Hello there. I'm Blitz! What do I do?", Doc.Lines[0].Text);
            Names.Set("Blitz", null);

            // Typing.
            C<ListView>("List").SelectedIndex = 3;
            RichTextBox rich = C<RichTextBox>("Rich");
            Keys("no caps ");
            Check("normal typing stays normal", Line.Text == "no caps ", Line.Text);
            rich.SelectAll(); rich.Selection.Text = "";
            Click("CapsBtn");
            Check("on, before there is any text", caps.IsChecked == true);
            Keys("he is here! \u00FE\u00E6");
            Check("everything that is typed is big", Line.Text == "HE IS HERE! \u00DE\u00C6" && caps.IsChecked == true, Line.Text);
            C<ListView>("List").SelectedIndex = 1;
            Check("another subtitle is normal again", caps.IsChecked == false);
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        static void NamesSpellingSides()
        {
            string kept = Doc.ToAss();
            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Text = "Blitz: Hello my frend";
            d.Add(3000, 5000, "Default", "Moxxie: Hi sir");
            d.Add(5000, 7000, "Default", "Blitz: Where is Loona?");
            d.Add(7000, 9000, "Default", "x");
            Call("LoadDoc", d, null, null, null);
            string says = null, use = null;
            Answer("Names", x =>
            {
                says = string.Join(" ", Inside<TextBlock>(x).Select(t => t.Text));
                List<ComboBox> looks = Inside<ComboBox>(x);
                looks[0].SelectedItem = looks[0].Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == "Crew red");
                looks[1].SelectedItem = looks[1].Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == "Neon aqua");
                Shot("140-names", (FrameworkElement)x.Content);
                use = Inside<Button>(x).Select(b => b.Content as string).FirstOrDefault(c => c != null && c.StartsWith("Use on"));
                PressIn(x, use);
            });
            Click("NamesBtn");
            Check("it finds the names", says != null && says.Contains("Blitz") && says.Contains("Moxxie") && says.Contains("2 lines") && use == "Use on 3 lines", says + " / " + use);
            Check("everybody gets their look", Doc.Lines[0].Style == "Crew red" && Doc.Lines[1].Style == "Neon aqua" && Doc.Lines[2].Style == "Crew red" && Util.StripTags(Doc.Lines[1].Text) == "Hi sir", string.Join(" | ", Doc.Lines.Select(l => l.Style + " " + Util.StripTags(l.Text))));
            Shot("141-names-used");
            // While typing.
            C<ListView>("List").SelectedIndex = 3;
            Type("Blitz: ");
            Check("only the name does nothing yet", Line.Style == "Default" && Util.StripTags(Line.Text).StartsWith("Blitz:"), Line.Style + " " + Line.Text);
            Type("Blitz: S");
            Check("the first letter behind it does", Line.Style == "Crew red" && Util.StripTags(Line.Text) == "S" && Line.Actor == "Blitz", Line.Style + " " + Line.Text);
            w.Undo();
            Check("undo brings the name back", Util.StripTags(Line.Text) == "Blitz: S" && Line.Style == "Default", Line.Text + " " + Line.Style);
            Type("Blitz: Stay");
            Check("and then it stays", Util.StripTags(Line.Text) == "Blitz: Stay", Line.Text);

            // Spelling.
            C<ListView>("List").SelectedIndex = 0;
            RichTextBox rich = C<RichTextBox>("Rich");
            Check("red lines in the text box", SpellCheck.GetIsEnabled(rich) && rich.Language.IetfLanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase), rich.Language.IetfLanguageTag);
            Wait(600);
            SelectText("frend");
            Call("FillMenu", rich.ContextMenu, rich.Selection.Start.GetPositionAtOffset(1));
            List<string> menu = rich.ContextMenu.Items.OfType<MenuItem>().Select(m => m.Header as string ?? (m.Command as System.Windows.Input.RoutedUICommand).Text).ToList();
            Check("better words with the right mouse button", menu.Contains("friend") && menu.Any(m => m.Contains("is right, remember it")) && menu.Contains("Paste"), string.Join(", ", menu));
            rich.ContextMenu.Items.OfType<MenuItem>().First(m => m.Header as string == "friend").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Wait(100);
            Check("one click repairs it, and the look stays", Util.StripTags(Line.Text) == "Hello my friend" && Line.Style == "Crew red", Line.Text);
            w.Undo();
            string list = null;
            Answer("Spelling", x =>
            {
                Shot("142-spelling", (FrameworkElement)x.Content);
                list = string.Join(" ", Inside<TextBlock>(x).Select(t => t.Text));
                foreach (DockPanel row in Inside<DockPanel>(x).Where(r => r.Tag is string))
                {
                    row.Children.OfType<WordBox>().First().Value = (string)row.Tag == "frend" ? "friend" : "It is right, remember it";
                }
                PressIn(x, Inside<Button>(x).Select(b => b.Content as string).First(c => c != null && c.StartsWith("Fix")));
            });
            Click("SpellBtn");
            Check("the list has the wrong words", list != null && list.Contains("frend"), list);
            Check("they are repaired", Util.StripTags(Doc.Lines[0].Text) == "Hello my friend" && C<TextBlock>("StatusText").Text.StartsWith("Fixed 1 word."), Doc.Lines[0].Text + " " + C<TextBlock>("StatusText").Text);
            string again = null;
            Answer("Spelling", x => { again = string.Join(" ", Inside<TextBlock>(x).Select(t => t.Text)); PressIn(x, "Close"); });
            Click("SpellBtn");
            Check("and names are remembered", again.Contains("No mistakes found"), again);

            // Side by side.
            Check("no second column without a translation", C<GridViewColumn>("OriginalColumn").Width == 0 && !C<ToggleButton>("OriginalBtn").IsVisible);
            List<SubLine> all = Doc.Lines.ToList();
            Translation plan = new Translation(all);
            w.ApplyTranslation(plan.Requests.Select(q => "Hall\u00F3 " + q.Length).ToList(), "is", all, true);
            Wait(100);
            Check("the old text is next to the new one", C<GridViewColumn>("OriginalColumn").Width > 80 && Doc.Lines[0].Original == "Hello my friend" && Util.StripTags(Doc.Lines[0].Text).StartsWith("Hall\u00F3") && C<ToggleButton>("OriginalBtn").IsVisible, Doc.Lines[0].Original + " / " + Doc.Lines[0].Text);
            Check("also over the text box", C<TextBlock>("OriginalText").IsVisible && C<TextBlock>("OriginalText").Text == "Before: " + Line.Original);
            Check("Icelandic isn't checked with English words", SpellCheck.GetIsEnabled(rich) == (Speller.Best("is") != null));
            Shot("143-sides");
            Click("OriginalBtn");
            Check("it can be hidden", C<GridViewColumn>("OriginalColumn").Width == 0 && AppSettings.Get("sidebyside", "") == "0");
            Click("OriginalBtn");
            string file = Path.Combine(outDir, "sides.ass");
            File.WriteAllText(file, Doc.ToAss());
            Call("LoadDoc", SubDoc.CreateNew(), null, null, null);
            Check("gone with another file", C<GridViewColumn>("OriginalColumn").Width == 0 && SpellCheck.GetIsEnabled(rich));
            typeof(MainWindow).GetField("_saved", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, Field("_last"));
            w.OpenAny(file);
            Wait(100);
            Check("and back when it is opened again", C<GridViewColumn>("OriginalColumn").Width > 80 && Doc.Lines[1].Original == "Hi sir" && Doc.Language == "is");
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
            Names.Set("Blitz", null); Names.Set("Moxxie", null);
        }

        static void Tutorial()
        {
            Click("HelpBtn");
            Wait(300);
            TourView tour = (TourView)Field("_tour");
            Check("the tutorial opens", tour != null && tour.IsVisible && tour.At == 0 && tour.Lit.Width < 2);
            Rect all = new Rect(0, 0, tour.ActualWidth, tour.ActualHeight);
            List<string> odd = new List<string>();
            foreach (double width in new[] { w.Width, w.MinWidth })
            {
                w.Width = width;
                w.UpdateLayout();
                while (tour.At > 0) tour.Go(-1);
                for (int i = 0; i < tour.Count; i++)
                {
                    Wait(330);
                    all = new Rect(0, 0, tour.ActualWidth, tour.ActualHeight);
                    if (!all.Contains(tour.Bubble)) odd.Add("outside: " + i);
                    if (tour.Lit.Width > 2 && tour.Bubble.IntersectsWith(tour.Lit)) odd.Add("covers: " + i + " " + tour.Bubble + " " + tour.Lit + " in " + all);
                    if (i > 0 && i < tour.Count - 1 && tour.Lit.Width < 20) odd.Add("nothing lit: " + i);
                    if (width != w.MinWidth && (i == 0 || i == 2 || i == 4 || i == 6 || i == 8)) Shot("130-tour-" + i);
                    if (i < tour.Count - 1) tour.Go(1);
                }
            }
            Check("every step can be seen", odd.Count == 0, string.Join(", ", odd));
            w.Width = 1320;
            tour.Go(1);
            Check("the last step closes it", Field("_tour") == null && !tour.IsVisible && AppSettings.Get("tour", "") == "1");
            Call("SizeEditor", 0.0);
            Click("PresetsBtn");
            w.StartTour();
            tour = (TourView)Field("_tour");
            Check("it brings hidden parts back", C<FrameworkElement>("Editor").IsVisible && !C<FrameworkElement>("PresetHost").IsVisible);
            tour.End();
            Check("skipping works too", Field("_tour") == null);

            SettingsWindow s = new SettingsWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
            s.Show();
            Wait(500);
            ToggleButton about = Inside<ToggleButton>(s).First(b => b.Content as string == "About");
            about.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Wait(300);
            Shot("131-about", (FrameworkElement)s.Content);
            string text = string.Join(" ", Inside<TextBlock>(s).Where(t => t.IsVisible).Select(t => t.Text));
            Check("the About page", text.Contains(Setup.AppName) && text.Contains("Version " + Setup.Version) && text.Contains("New in this version") && !Inside<TextBlock>(s).First(t => t.Text == "Glow").IsVisible, text);
            PressIn(s, "Show the tutorial");
            Check("from there to the tutorial", s.Then == SettingsWindow.Next.Tour && !s.IsVisible);
            SettingsWindow again = new SettingsWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
            again.Show();
            Wait(200);
            Inside<ToggleButton>(again).First(b => b.Content as string == "Look").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            again.Close();
        }

        static void BetterTimeline()
        {
            string kept = Doc.ToAss(), dir = Path.Combine(Path.GetDirectoryName(outDir), "speechtest");
            w.LoadVideo(Path.Combine(dir, "speech.mp4"));
            WaitForSound();
            for (int i = 0; i < 100 && (double)Field("_videoLength") <= 0; i++) Wait(50);
            double[] words = File.ReadAllLines(Path.Combine(dir, "speech.tsv")).Select(l => double.Parse(l.Split('\t')[0], Util.Inv)).OrderBy(v => v).ToArray();
            List<long> edges = Line2.Sound.Edges;
            Console.WriteLine("  sound starts and stops at " + string.Join(" ", edges));
            Check("the starts and stops of the voice are found", edges.Count >= 4 && Math.Abs(edges[0] - words[0]) < 90 && edges.Zip(edges.Skip(1), (a, b) => b > a).All(v => v), edges.FirstOrDefault() + " / " + words[0]);
            // Words after a pause of half a second must be near one.
            int near = 0, all = 0;
            for (int i = 1; i < words.Length; i++) if (words[i] - words[i - 1] > 900) { all++; if (edges.Any(v => Math.Abs(v - words[i]) < 110)) near++; }
            Check("also after every pause", near >= all - 1 && all > 0, near + " of " + all);

            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            d.Add(1000, 2000, "Default", "One that is much too long to be read on such a short piece of the timeline");
            d.Add(2500, 3500, "Yellow", "Two");
            d.Add(4000, 5000, "Default", "Three");
            d.Add(9000, 10000, "Default", "Four");
            Call("LoadDoc", d, null, null, null);
            Call("LoadEditor");
            Line2.SetView(0, 13000);
            Wait(200);
            Check("the view can be chosen", Math.Abs(Line2.ViewStart) < 1 && Math.Abs(Line2.ViewLength - 13000) < 5);
            Func<double, double> x = ms => (ms - Line2.ViewStart) / Line2.ViewLength * Line2.ActualWidth;
            Action<double, double, double, System.Windows.Input.ModifierKeys> drag = (from, to, y, keys) =>
            {
                Line2.Press(new Point(x(from), y), System.Windows.Input.ModifierKeys.None, 1);
                Line2.MoveTo(new Point(x(from) + (x(to) - x(from)) / 2, y), keys);
                Line2.MoveTo(new Point(x(to), y), keys);
                Line2.Release();
            };
            const double Y = 85;
            const System.Windows.Input.ModifierKeys none = System.Windows.Input.ModifierKeys.None, alt = System.Windows.Input.ModifierKeys.Alt, ctrl = System.Windows.Input.ModifierKeys.Control;
            long edge = edges.First(v => v > 5300 && v < 8800);
            w.Seek(0);
            drag(4990, edge + 25, Y, none);
            Check("an edge jumps to where the sound changes", d.Lines[2].End == edge, d.Lines[2].End + " / " + edge);
            drag(d.Lines[2].End - 10, edge + 35, Y, alt);
            Check("not while Alt is held", d.Lines[2].End != edge && Math.Abs(d.Lines[2].End - edge - 45) < 25, d.Lines[2].End + " / " + edge);
            w.Undo(); w.Undo();
            d = Doc;

            // Several at once.
            C<ListView>("List").SelectedIndex = 0;
            Line2.Press(new Point(x(3000), Y), ctrl, 1);
            Check("Ctrl and a click adds one", C<ListView>("List").SelectedItems.Count == 2 && C<ListView>("List").SelectedItems.Contains(d.Lines[1]));
            Line2.Press(new Point(x(4500), Y), ctrl, 1);
            Line2.Press(new Point(x(4500), Y), ctrl, 1);
            Check("and another click takes it out", C<ListView>("List").SelectedItems.Count == 2);
            drag(3000, 3600, Y, alt);
            Func<string> times = () => string.Join(" ", Doc.Lines.Select(l => l.Start + "-" + l.End));
            Check("both move together", Math.Abs(Doc.Lines[0].Start - 1600) < 15 && Doc.Lines[1].Start - Doc.Lines[0].Start == 1500 && Doc.Lines[1].Duration == 1000 && Doc.Lines[2].Start == 4000, times());
            Check("and stay selected", C<ListView>("List").SelectedItems.Count == 2 && C<TextBlock>("StatusText").Text == "Moved 2 subtitles.");
            drag(3600, -9000, Y, alt);
            Check("never before the start", Doc.Lines[0].Start == 0 && Doc.Lines[1].Start == 1500, times());
            w.Undo(); w.Undo();
            Check("undo in one step each", times() == "1000-2000 2500-3500 4000-5000 9000-10000", times());
            C<ListView>("List").SelectedItems.Clear();
            C<ListView>("List").SelectedItems.Add(Doc.Lines[0]); C<ListView>("List").SelectedItems.Add(Doc.Lines[1]);
            Line2.Press(new Point(x(3000), Y), none, 1); Line2.Release();
            Check("a click without moving selects only that one", C<ListView>("List").SelectedItems.Count == 1 && Line == Doc.Lines[1]);
            Line2.MoveTo(new Point(x(1500), Y), none);
            Check("the whole text at the mouse", (Line2.ToolTip as string ?? "").StartsWith("One that is much too long"));

            // Three people at once, and a fourth.
            SubDoc three = SubDoc.CreateNew();
            three.Lines.Clear();
            three.Add(1000, 5000, "Default", "First person"); three.Add(2000, 6000, "Yellow", "Second person"); three.Add(3000, 7000, "Red", "Third person"); three.Add(5200, 8000, "Default", "First again");
            Call("LoadDoc", three, null, null, null);
            Line2.SetView(0, 13000);
            Wait(150);
            Shot("121-three");
            MethodInfo rect = typeof(TimelineView).GetMethod("BlockRect", BindingFlags.NonPublic | BindingFlags.Instance);
            List<KeyValuePair<SubLine, int>> rows = ((IEnumerable<KeyValuePair<SubLine, int>>)typeof(TimelineView).GetMethod("Lanes", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(Line2, null)).ToList();
            List<Rect> blocks = rows.Select(r => (Rect)rect.Invoke(Line2, new object[] { r.Key, r.Value })).ToList();
            Check("three rows, and nobody covers anybody", string.Join("", rows.Select(r => r.Value)) == "0120" && !blocks.Any(a => blocks.Any(b => a != b && a.IntersectsWith(b))) && blocks.All(b => b.Height > 22 && b.Bottom < Line2.ActualHeight), string.Join("", rows.Select(r => r.Value)) + " " + string.Join(" | ", blocks));
            foreach (int i in new[] { 0, 1, 2 }) Line2.Press(new Point(x(three.Lines[i].Start + 500), blocks[i].Top + 10), none, 1);
            Line2.Release();
            Check("each row can be clicked", Line == Doc.Lines[2]);
            three.Add(3500, 4500, "Default", "A fourth one");
            Call("LoadDoc", d, null, null, null);
            Call("LoadEditor");

            // Zoom, and the overview.
            OverviewView over = (OverviewView)Field("_overview");
            double length = Line2.ViewLength;
            w.Seek(6000);
            double place = x(6000);
            Click("ZoomInBtn");
            Wait(60);
            Check("bigger, around the playhead", Math.Abs(Line2.ViewLength - length / 1.6) < 20 && Math.Abs(x(6000) - place) < 2, Line2.ViewLength + " " + x(6000) + " / " + place);
            Click("ZoomOutBtn"); Click("ZoomAllBtn");
            Wait(60);
            Check("everything", Line2.ViewStart == 0 && Line2.ViewLength >= Line2.Length && Line2.ViewLength < Line2.Length * 1.1, Line2.ViewLength + " / " + Line2.Length);
            Line2.SetView(2000, 6000);
            Wait(120);
            Shot("120-timeline");
            double total = Math.Max(Line2.Length, 8000), px = over.ActualWidth / total;
            over.Press(5000 * px); over.MoveTo(8000 * px); over.Release();
            Wait(60);
            Check("the overview scrolls", Math.Abs(Line2.ViewStart - 5000) < 150 && Math.Abs(Line2.ViewLength - 6000) < 50, Line2.ViewStart + " " + Line2.ViewLength);
            double end = Line2.ViewStart + Line2.ViewLength;
            over.Press(end * px - 3); over.MoveTo((end + 4000) * px - 3); over.Release();
            Wait(60);
            Check("and zooms at its ends", Math.Abs(Line2.ViewLength - 10000) < 150 && Math.Abs(Line2.ViewStart - 5000) < 150, Line2.ViewStart + " " + Line2.ViewLength);
            Line2.SetView(0, 3000);
            Wait(60);
            over.Press(18000 * px); over.Release();
            Wait(60);
            Check("a click goes there", Line2.ViewStart > 15000 && Math.Abs(Line2.ViewLength - 3000) < 30, Line2.ViewStart.ToString());
            Line2.SetView(0, 16000);

            // Two hours and 1500 subtitles.
            SubDoc many = SubDoc.CreateNew();
            many.Lines.Clear();
            for (int i = 0; i < 1500; i++) many.Add(i * 4500, i * 4500 + 3500, i % 2 == 0 ? "Default" : "Yellow", "Subtitle number " + i);
            Call("LoadDoc", many, null, null, null);
            Line2.UpdateLayout(); over.UpdateLayout();
            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < 20; i++) { Line2.SetView(i * 1000, 60000); Line2.UpdateLayout(); over.UpdateLayout(); }
            double each = sw.ElapsedMilliseconds / 20.0;
            sw.Restart();
            over.Refresh(); over.UpdateLayout();
            Console.WriteLine("  scrolling through 1500 subtitles: " + each + " ms, new overview: " + sw.ElapsedMilliseconds + " ms");
            Check("scrolling is quick with many subtitles", each < 40, each.ToString());
            Line2.SetView(0, 16000);
            Call("ForgetVideo");
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        /// <summary>Clicking sound words, and letting the app listen for real.</summary>
        static void SoundList()
        {
            string kept = Doc.ToAss(), dir = Path.Combine(Path.GetDirectoryName(outDir), "speechtest");
            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Text = "Somebody talks here";
            d.Lines[0].Start = 500; d.Lines[0].End = 11500;
            Call("LoadDoc", d, null, null, null);
            w.Seek(4000);
            Click("SoundsBtn");
            Wait(250);
            Popup list = C<Popup>("SoundsPopup");
            FrameworkElement panel = (FrameworkElement)list.Child;
            Check("the list opens", list.IsOpen && Parts<Button>(panel).Count(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("Sound ")) == SoundWords.All.Length);
            Shot("110-sounds", panel);
            Action<string> press = n => Parts<Button>(panel).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == n).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            press("Sound door slams");
            Check("a click puts it on the video", Doc.Lines.Count == 2 && Line.Text == "[door slams]" && Line.Start == 4000 && Line.End == 5500 && Line.Style == "Sound words", Line.Text + " " + Line.StartText);
            press("Sound sighs");
            Check("another click only changes the word", Doc.Lines.Count == 2 && Line.Text == "[sighs]", Line.Text);
            TextBox own = Parts<TextBox>(panel).First();
            own.Text = "evil laugh";
            press("Add your own sound");
            Check("or any other sound", Doc.Lines.Count == 2 && Line.Text == "[evil laugh]" && own.Text == "", Line.Text);
            list.IsOpen = false;
            Wait(600);
            Shot("111-sound-used");
            Click("SoundsBtn");
            press("Sound thunder");
            Check("opened again it makes a new one", Doc.Lines.Count == 3 && Doc.Lines.Count(l => l.Text == "[thunder]") == 1);
            list.IsOpen = false;
            for (int i = 0; i < 4; i++) w.Undo();
            Check("undo takes them away", Doc.Lines.Count == 1, Doc.Lines.Count.ToString());

            string media = Path.Combine(dir, "sounds.wav");
            w.LoadVideo(media);
            ListenWindow x = new ListenWindow(media) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
            x.Show();
            Wait(200);
            Shot("112-listen", (FrameworkElement)x.Content);
            Button go = Inside<Button>(x).First(), close = Inside<Button>(x).Last();
            List<CheckBox> groups = Inside<CheckBox>(x);
            foreach (CheckBox c in groups) { c.IsChecked = false; c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
            Check("nothing to listen for, nothing to start", !go.IsEnabled);
            foreach (CheckBox c in groups) { c.IsChecked = true; c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
            Action<Button> click = b => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            click(go);
            Wait(700);
            click(close);
            for (int i = 0; i < 100 && !go.IsEnabled; i++) Wait(50);
            Check("it can be stopped", go.IsEnabled && x.IsVisible && Inside<TextBlock>(x).Any(t => t.Text == "Stopped. Nothing was changed."));
            Stopwatch sw = Stopwatch.StartNew();
            click(go);
            for (int i = 0; i < 900 && x.IsVisible; i++) Wait(100);
            Check("it listens", x.Done && !x.IsVisible, string.Join(" ", Inside<TextBlock>(x).Select(t => t.Text)));
            Console.WriteLine("  listened in " + sw.ElapsedMilliseconds + " ms: " + string.Join(", ", x.Result.Select(h => h.Word.Text + " " + h.Start)));
            w.ApplySounds(x.Result, true);
            string[][] truth = File.ReadAllLines(Path.Combine(dir, "sounds.tsv")).Select(l => l.Split('\t')).ToArray();
            string[] wrong = truth.Where(t => !Doc.Lines.Any(l => l.Text == "[" + t[1] + "]" && Math.Abs(l.Start - Util.ParseNum(t[0], 0)) < 700)).Select(t => t[1] + " " + t[0]).ToArray();
            Check("every sound is there at the right time", wrong.Length == 0, string.Join(", ", wrong));
            Check("and nothing else", Doc.Lines.Count == truth.Length + 1 && Doc.Lines[0].Text == "Somebody talks here", string.Join(" | ", Doc.Lines.Select(l => l.Text)));
            Check("it says what it found", C<TextBlock>("StatusText").Text.StartsWith("Added 5 sounds: "), C<TextBlock>("StatusText").Text);
            w.Undo();
            Check("one undo for all", Doc.Lines.Count == 1);
            Call("ForgetVideo");
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        static void ScreenSizes()
        {
            string kept = Doc.ToAss();
            w.LoadVideo(Path.Combine(Path.GetDirectoryName(outDir), "speechtest", "speech.mp4"));
            WaitForSound();
            for (int i = 0; i < 100 && !(bool)Field("_hasVideo"); i++) Wait(50);
            Wait(300);
            FrameworkElement stage = C<FrameworkElement>("Stage"), editor = C<FrameworkElement>("Editor");
            Action<string, double> drag = (bar, by) =>
            {
                Thumb t = C<Thumb>(bar);
                t.RaiseEvent(new DragStartedEventArgs(0, 0));
                t.RaiseEvent(new DragDeltaEventArgs(0, by));
                t.RaiseEvent(new DragCompletedEventArgs(0, by, false));
                w.UpdateLayout();
            };
            double video = stage.ActualHeight, text = editor.ActualHeight, wave = Line2.ActualHeight;
            Shot("100-normal");
            drag("EditorSize", -60);
            Check("pulling the edge up gives the text more room", editor.ActualHeight > text + 50 && stage.ActualHeight < video - 40, editor.ActualHeight + " / " + stage.ActualHeight);
            // A drag that has no room left first stops, and then hides the editor.
            C<Thumb>("EditorSize").RaiseEvent(new DragStartedEventArgs(0, 0));
            C<Thumb>("EditorSize").RaiseEvent(new DragDeltaEventArgs(0, 100));
            w.UpdateLayout();
            Check("downwards it stops where the buttons need the room", editor.IsVisible && Math.Abs(editor.ActualHeight - text) < 3, editor.ActualHeight + " / " + text);
            C<Thumb>("EditorSize").RaiseEvent(new DragDeltaEventArgs(0, 140));
            C<Thumb>("EditorSize").RaiseEvent(new DragCompletedEventArgs(0, 0, false));
            Wait(150);
            Check("further down the video gets all of it", !editor.IsVisible && stage.ActualHeight > video * 1.3, stage.ActualHeight + " / " + video);
            Check("it says how to get back", C<TextBlock>("StatusText").Text.StartsWith("The text box is hidden."));
            Shot("101-big-video");
            Check("that is remembered", AppSettings.Get("sizes", "").StartsWith("0 0 "), AppSettings.Get("sizes", ""));
            drag("EditorSize", -200);
            Check("pulling it up brings the text back", editor.IsVisible && Math.Abs(editor.ActualHeight - text) < 70, editor.ActualHeight + " / " + text);
            C<Thumb>("EditorSize").RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent });
            w.UpdateLayout();
            Check("two clicks for the normal size", Math.Abs(stage.ActualHeight - video) < 3, stage.ActualHeight + " / " + video);
            drag("TimelineSize", -90);
            Check("a higher timeline with bigger waves", Line2.ActualHeight > wave + 80, Line2.ActualHeight.ToString());
            Shot("102-high-timeline");
            drag("TimelineSize", -2000);
            Check("but the video never disappears", stage.ActualHeight > 60 && Line2.ActualHeight <= wave + 262, stage.ActualHeight + " " + Line2.ActualHeight);
            drag("TimelineSize", 3000);
            Check("and it never gets too low", Math.Abs(Line2.ActualHeight - wave) < 3);
            double list = C<FrameworkElement>("ListCard").ActualWidth;
            Call("SizeList", 0.3);
            w.UpdateLayout();
            Check("a wider video", C<FrameworkElement>("ListCard").ActualWidth < list * 0.7);
            Call("SizeList", 0.512);
            w.UpdateLayout();

            w.FullScreen(true, false);
            Wait(300);
            Shot("103-full");
            Check("full screen shows only the video and its buttons", !C<FrameworkElement>("ListCard").IsVisible && !editor.IsVisible && !Line2.IsVisible && !C<Button>("NewBtn").IsVisible && C<Button>("PlayBtn").IsVisible && stage.ActualWidth > w.ActualWidth * 0.8, stage.ActualWidth + " of " + w.ActualWidth);
            Call("Play", -1.0);
            Wait(400);
            Check("it plays there too", C<PreviewView>("Preview").Time > 0);
            Call("Pause");
            w.FullScreen(false, false);
            Wait(200);
            Check("and everything comes back", C<FrameworkElement>("ListCard").IsVisible && editor.IsVisible && Line2.IsVisible && Math.Abs(stage.ActualHeight - video) < 3 && Math.Abs(C<FrameworkElement>("ListCard").ActualWidth - list) < 4, stage.ActualHeight + " / " + video + ", " + C<FrameworkElement>("ListCard").ActualWidth + " / " + list);

            // The next time the app starts.
            drag("TimelineSize", -50);
            Call("SizeList", 0.4);
            w.UpdateLayout();
            Call("KeepSizes");
            AppSettings.Set("window", "40 60 1400 900");
            MainWindow next = new MainWindow { ShowInTaskbar = false, ShowActivated = false };
            next.RestoreWindow();
            Check("the window comes back where it was", next.Left == 40 && next.Top == 60 && next.Width == 1400 && next.Height == 900);
            next.WindowStartupLocation = WindowStartupLocation.Manual; next.Left = -4000; next.Top = 0;
            next.Show();
            Wait(400);
            TimelineView line = (TimelineView)((FrameworkElement)next.Content).FindName("Timeline");
            FrameworkElement card = (FrameworkElement)((FrameworkElement)next.Content).FindName("ListCard");
            Check("with the same sizes", line.ActualHeight > 140 && Math.Abs(card.ActualWidth / (1400 - 44) - 0.4) < 0.03, line.ActualHeight + " " + card.ActualWidth);
            AppSettings.Set("window", "-9000 60 1400 900");
            next.Left = 7;
            next.RestoreWindow();
            Check("not on a screen that is gone", next.Left == 7);
            next.Close();
            drag("TimelineSize", 500);
            Call("SizeList", 0.512);
            w.UpdateLayout();
            Call("KeepSizes");
            Call("ForgetVideo");
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        /// <summary>Repairs a copy of a real file, to see what that does.</summary>
        static void RealFile(string file)
        {
            SubDoc d = SubDoc.ParseAss(File.ReadAllText(file)), was = SubDoc.ParseAss(File.ReadAllText(file));
            FixPlan p = new FixPlan(d, null, 0, null) { Overlaps = false, Short = false, Gaps = false, Extra = false, Long = false, Spaces = false, Words = false, Fast = false };
            p.PlanTimes();
            Console.WriteLine("  " + d.Lines.Count + " lines, " + p.DarkLines.Count + " too dark, " + p.Changes + " to change");
            typeof(MainWindow).GetMethod("Repair", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { d, p });
            int other = 0;
            for (int i = 0; i < d.Lines.Count; i++)
            {
                RichLine a = RichLine.Parse(was.Lines[i].Text, was.Lines[i].StyleObject, was.Lines[i].Duration), b = RichLine.Parse(d.Lines[i].Text, d.Lines[i].StyleObject, d.Lines[i].Duration);
                bool words = (a.Words == null) == (b.Words == null) && (a.Words == null || a.Words.Select(v => v.Start + "-" + v.End).SequenceEqual(b.Words.Select(v => v.Start + "-" + v.End)));
                if (a.Plain != b.Plain || !words || a.Karaoke != b.Karaoke || a.PosX != b.PosX || a.PosY != b.PosY || !a.Runs.Select(r => r.T + r.Text + r.B + r.I + r.Size).SequenceEqual(b.Runs.Select(r => r.T + r.Text + r.B + r.I + r.Size)) || d.Lines[i].Start != was.Lines[i].Start || d.Lines[i].End != was.Lines[i].End) { other++; Console.WriteLine("  CHANGED: " + was.Lines[i].Text + "\r\n  INTO:    " + d.Lines[i].Text); }
            }
            Check("only the dark words changed", other == 0, other + " others");
            Check("no dark words are left", !d.Lines.Any(l => CrewPreset.IsTooDark(RichLine.Parse(l.Text, l.StyleObject, l.Duration), l.StyleObject)));
            string before = Path.Combine(outDir, "dark-before.ytt"), after = Path.Combine(outDir, "dark-after.ytt");
            YouTubeConverter.Export(YouTubeConverter.Prepare(was, was.Lines), before); YouTubeConverter.Export(YouTubeConverter.Prepare(d, d.Lines), after);
            Console.WriteLine("  for YouTube: " + new FileInfo(before).Length + " and " + new FileInfo(after).Length + " bytes");
        }

        static void FixTimes()
        {
            string kept = Doc.ToAss();
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            d.Add(0, 2200, "Default", "This one overlaps");
            d.Add(2000, 4000, "Default", "with this one");
            d.Add(4120, 6000, "Default", "after a tiny gap");
            RichLine sung = new RichLine { Karaoke = KaraokeMode.CurrentWord, Words = new List<WordTime> { new WordTime(5, 15), new WordTime(20, 38) } };
            sung.Runs.Add(new RunFmt { T = "Oh no" });
            d.Add(8000, 8400, "Default", sung.ToAss(d.FindStyle("Default"), 400));
            d.Add(12000, 14000, "Default", "The last one");
            Call("LoadDoc", d, null, null, null);
            C<ListView>("List").SelectedIndex = 3;
            Shot("95-fix-button");
            Check("the button is under the timeline", C<Button>("FixBtn").IsVisible && C<Button>("FixBtn").TranslatePoint(new Point(), Line2).Y > Line2.ActualHeight);
            string before = Doc.ToAss(), note = null, label = null, counts = null, less = null;
            Answer("Fix", x =>
            {
                List<TextBlock> all = Inside<TextBlock>(x);
                counts = string.Join(", ", all.Where(t => t.Text.EndsWith(" found") || t.Text == "none").Select(t => t.Text));
                Shot("96-fix-window", (FrameworkElement)x.Content);
                CheckBox gaps = Inside<CheckBox>(x).First(c => c.Content as string == "Close tiny gaps");
                gaps.IsChecked = false; gaps.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Button fix = Inside<Button>(x).First();
                less = fix.Content as string;
                gaps.IsChecked = true; gaps.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                label = fix.Content as string;
                note = string.Join(" ", all.Select(t => t.Text));
                fix.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            });
            Click("FixBtn");
            Check("it counts what is wrong", counts.StartsWith("1 found, 1 found, 1 found, none, none, none"), counts);
            Check("the button says how many it changes", label == "Fix 3 subtitles" && less == "Fix 2 subtitles", less + " / " + label);
            Check("everything is repaired", string.Join(" ", Doc.Lines.Select(l => l.Start + "-" + l.End)) == "0-2000 2000-4120 4120-6000 8000-9000 12000-14000", string.Join(" ", Doc.Lines.Select(l => l.Start + "-" + l.End)));
            RichLine after = RichLine.Parse(Doc.Lines[3].Text, Doc.Lines[3].StyleObject, 1000);
            Check("the words stay with the voice", after.Words != null && after.Words[1].Start == 20 && after.Words[1].End == 38 && after.Karaoke == KaraokeMode.CurrentWord, Doc.Lines[3].Text);
            Check("it says what it did", C<TextBlock>("StatusText").Text == "Fixed 1 overlap, 1 short subtitle and 1 tiny gap. Ctrl+Z brings everything back.", C<TextBlock>("StatusText").Text);
            string says = null;
            bool can = true;
            Answer("Fix", x => { says = string.Join(" ", Inside<TextBlock>(x).Select(t => t.Text)); can = Inside<Button>(x).First().IsEnabled; PressIn(x, "Close"); });
            Click("FixBtn");
            Check("a second time there is nothing left", says.Contains("Everything looks good") && !can, says);
            w.Undo();
            Check("one undo", Doc.ToAss() == SubDoc.ParseAss(before).ToAss());

            // Everything at once, with words that are chosen in the next window.
            d = SubDoc.CreateNew();
            d.Lines.Clear();
            d.Add(0, 2200, "Default", "i have  a {\\c&H0000FF&}frend{\\c}");
            d.Add(2000, 4000, "Default", "");
            d.Add(2000, 4000, "Default", "Hello ,Loona");
            d.Add(5000, 9000, "Default", "This is a really long subtitle that nobody reads, because it goes on and on");
            d.Add(10000, 11000, "Default", "So many words that nobody here can read all of it");
            Call("LoadDoc", d, null, null, null);
            before = Doc.ToAss();
            Answer("Fix", x =>
            {
                counts = string.Join(", ", Inside<TextBlock>(x).Where(t => t.Text.EndsWith(" found") || t.Text == "none").Select(t => t.Text));
                Shot("170-fix-all", (FrameworkElement)x.Content);
                label = Inside<Button>(x).First().Content as string;
                Answer("Spelling", y =>
                {
                    foreach (DockPanel row in Inside<DockPanel>(y).Where(r => r.Tag is string))
                        row.Children.OfType<WordBox>().First().Value = (string)row.Tag == "frend" ? "friend" : "Leave it";
                    PressIn(y, "Fix 1 word");
                });
                PressIn(x, label);
            });
            Click("FixBtn");
            Check("it finds all kinds", counts == "1 found, none, none, 1 found, 1 found, 2 found, none, 2 found, 1 found, none" && label == "Fix 4 subtitles", counts + " / " + label);
            Check("all of it is repaired", string.Join(" | ", Doc.Lines.Select(l => l.Start + "-" + l.End + " " + Util.StripTags(l.Text))) == "0-2000 I have a friend | 2000-4000 Hello, Loona | 5000-9000 This is a really long subtitle that nobody reads,\\Nbecause it goes on and on | 10000-11000 So many words that nobody here can read all of it"
                || Doc.Lines.Count == 4 && Util.StripTags(Doc.Lines[0].Text) == "I have a friend" && Doc.Lines[0].End == 2000 && Util.StripTags(Doc.Lines[1].Text) == "Hello, Loona" && RichLine.Parse(Doc.Lines[2].Text, Doc.Lines[2].StyleObject, 4000).Plain.Contains("reads,\nbecause"), string.Join(" | ", Doc.Lines.Select(l => l.Start + "-" + l.End + " " + l.Text)));
            Check("the color stays on its word", RichLine.Parse(Doc.Lines[0].Text, Doc.Lines[0].StyleObject, 2000).Runs.Single(r => r.Text != null && r.Text.Value.R == 255 && r.Text.Value.G == 0).T == "friend", Doc.Lines[0].Text);
            Check("it says everything", C<TextBlock>("StatusText").Text == "Fixed 6 problems. Ctrl+Z brings everything back. 1 subtitle is too fast to read and selected now.", C<TextBlock>("StatusText").Text);
            Check("the fast one is selected", Line == Doc.Lines[3] && C<ListView>("List").SelectedItems.Count == 1);
            Shot("171-fixed");
            w.Undo();
            Check("one undo for all of it, with the words", Doc.ToAss() == SubDoc.ParseAss(before).ToAss() && !C<Button>("UndoBtn").IsEnabled, Doc.Lines[0].Text);
            // Karaoke in colors that somebody picked by hand, as in a real file. Only the words that nobody can read get another color.
            d = SubDoc.CreateNew();
            d.Lines.Clear();
            string red = @"{\an5\pos(640,643.4)\2c&H000035&\2a&H00&\c&H3B3BFF&\k12}{\k10}Hey {\k2}{\k22}Donovan, {\k2}{\k6}you {\k2}{\k10}got {\k2}{\k26}anything {\k2}{\k4}to {\k4}{\k22}drink?";
            d.Add(980, 3240, "Default", red);
            d.Add(4000, 6160, "Default", @"{\2c&H8C8C8C&\2a&H00&\c&H1C9FFF&\k12}{\k14}Hey {\k4}{\k74}Josh, {\k2}{\k16}grab {\k2}{\k8}me");
            d.Add(7000, 9000, "Default", @"{\c&H000035&}Dark, but no karaoke");
            Call("LoadDoc", d, null, null, null);
            string[] texts = Doc.Lines.Select(l => l.Text).ToArray();
            RichLine dim = RichLine.Parse(texts[0], Doc.Lines[0].StyleObject, Doc.Lines[0].Duration);
            Answer("Fix", x => { counts = string.Join(", ", Inside<TextBlock>(x).Where(t => t.Text.EndsWith(" found") || t.Text == "none").Select(t => t.Text)); Shot("172-fix-dark", (FrameworkElement)x.Content); PressIn(x, "Fix 1 subtitle"); });
            Click("FixBtn");
            RichLine lighter = RichLine.Parse(Doc.Lines[0].Text, Doc.Lines[0].StyleObject, Doc.Lines[0].Duration);
            Check("dark karaoke is found", counts.StartsWith("none, none, none, none, none, none, 1 found"), counts);
            Check("the words can be read now", lighter.Unsung == CrewPreset.Dark(Ui.Hex("#FF3B3B")) && lighter.Runs[0].Text == Ui.Hex("#FF3B3B") && Look.Contrast(lighter.Unsung, Ui.Hex("#464646")) > 1.9 && Look.Contrast(lighter.Unsung, Ui.Hex("#080808")) > 3.8, lighter.Unsung.ToString());
            Check("and nothing else changed", lighter.Plain == dim.Plain && lighter.Karaoke == dim.Karaoke && lighter.PosY == dim.PosY && string.Join(" ", lighter.Words.Select(v => v.Start + "-" + v.End)) == string.Join(" ", dim.Words.Select(v => v.Start + "-" + v.End)) && Doc.Lines[1].Text == texts[1] && Doc.Lines[2].Text == texts[2], Doc.Lines[0].Text);
            Check("it says that too", C<TextBlock>("StatusText").Text == "Fixed 1 too dark one. Ctrl+Z brings everything back.", C<TextBlock>("StatusText").Text);
            w.Undo();
            Check("one undo brings the dark ones back", Doc.Lines[0].Text == texts[0], Doc.Lines[0].Text);
            Call("LoadDoc", SubDoc.ParseAss(before), null, null, null);
            // A tick that was taken away stays away.
            Answer("Fix", x =>
            {
                foreach (CheckBox c in Inside<CheckBox>(x).Where(c => c.Content as string != "Throw out empty ones and doubles")) { c.IsChecked = false; c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
                PressIn(x, "Fix 1 subtitle");
            });
            Click("FixBtn");
            Check("only what was ticked", Doc.Lines.Count == 4 && Util.StripTags(Doc.Lines[0].Text) == "i have  a frend" && Doc.Lines[0].End == 2200, Doc.Lines[0].Text);
            Answer("Fix", x => { can = Inside<Button>(x).First().IsEnabled; PressIn(x, "Close"); });
            Click("FixBtn");
            Check("the choices are remembered", !can);
            AppSettings.Set("fixoff", "");
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        /// <summary>Answers the next window with this title, as soon as it is there.</summary>
        static void Answer(string title, Action<Window> act, int seconds = 8)
        {
            DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            int tries = 0;
            t.Tick += delegate
            {
                Window x = Application.Current.Windows.Cast<Window>().FirstOrDefault(v => v != w && v.IsVisible && v.Title.StartsWith(title));
                if (x == null && ++tries < seconds * 8) return;
                t.Stop();
                if (x != null) { act(x); return; }
                Check("window " + title, false, "it never came");
                // Whatever is open instead would keep the tests waiting forever.
                foreach (Window other in Application.Current.Windows.Cast<Window>().Where(v => v != w && v.IsVisible).ToList()) other.Close();
            };
            t.Start();
        }

        static void PressIn(Window x, string button) { Inside<Button>(x).First(b => b.Content as string == button).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

        static void MyPresets()
        {
            string kept = Doc.ToAss();
            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Text = "My own beautiful look";
            Presets.Apply(d, d.Lines, Presets.All.First(p => p.Name == "Comic"));
            Call("LoadDoc", d, null, null, null);
            Call("SetTextColor", Ui.Hex("#5CFF5C"), null, Goal());
            Call("SetEdgeColor", Ui.Hex("#6A00C8"), Goal());
            Click("ShakeCheck");
            Click("PresetsBtn");
            PresetPanel panel = (PresetPanel)Field("_presets");
            Wait(300);
            Func<string, Button> named = n => Parts<Button>(panel).FirstOrDefault(b => System.Windows.Automation.AutomationProperties.GetName(b) == n);
            Action<string> press = n => named(n).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("a place for own presets", named("Save this look") != null && Presets.Mine.Count == 0);
            Shot("91-my-presets-empty");
            string first = null, bad = null;
            Answer("Save this look", x =>
            {
                TextBox box = Inside<TextBox>(x).First();
                first = box.Text;
                box.Text = "Fire";
                PressIn(x, "Save");
                bad = x.IsVisible ? string.Join(" ", Inside<TextBlock>(x).Select(t => t.Text)) : "closed";
                box.Text = "Green monster";
                Shot("92-name", (FrameworkElement)x.Content);
                PressIn(x, "Save");
            });
            press("Save this look");
            Check("it suggests a name, and refuses one that is taken", first == "My look" && bad.Contains("\"Fire\" is already the name"), first + " / " + bad);
            Check("the look is saved and shown", Presets.Mine.Count == 1 && named("Preset Green monster") != null && C<TextBlock>("StatusText").Text.StartsWith("Saved \"Green monster\""), C<TextBlock>("StatusText").Text);
            Answer("Save this look", x => PressIn(x, "Cancel"));
            press("Save this look");
            Check("cancel saves nothing", Presets.Mine.Count == 1);
            for (int i = 0; i < 60 && !panel.AllDrawn; i++) Wait(50);
            Wait(300);
            Shot("93-my-presets");

            // In another file, after the app was started again.
            Presets.ReadAgain();
            panel.ReadMine();
            SubDoc e = SubDoc.CreateNew();
            e.Lines[0].Text = "Another video";
            Call("LoadDoc", e, null, null, null);
            press("Preset Green monster");
            SubStyle st = Line.StyleObject;
            Check("one click gives another subtitle the same look", st.Primary == Ui.Hex("#5CFF5C") && st.EdgeColor == Ui.Hex("#6A00C8") && st.Font == "Comic Sans MS" && Line.Text.Contains("\\ytshake(14)") && C<ComboBox>("KaraokeBox").SelectedIndex == (int)KaraokeMode.PopWord, st.ToAss() + " " + Line.Text);
            Answer("Replace \"green monster\"?", x => PressIn(x, "Cancel"));
            Answer("Save this look", x => { Inside<TextBox>(x).First().Text = "green monster"; PressIn(x, "Save"); });
            press("Save this look");
            Check("it asks before it replaces one", Presets.Mine.Count == 1 && Presets.Mine[0].Name == "Green monster");
            Answer("Delete \"Green monster\"?", x => PressIn(x, "Delete"));
            press("Delete preset Green monster");
            Check("and it can be deleted", Presets.Mine.Count == 0 && named("Preset Green monster") == null && Line.Style == "Green monster" && Line.StyleObject.Primary == Ui.Hex("#5CFF5C"));
            Click("PresetsBtn");
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        /// <summary>The settings for the second color and the glow: they work at once, are remembered, and can be put back.</summary>
        static void GlowSettings()
        {
            FancyLook look = (FancyLook)Field("_fancy");
            LightView light = Of<LightView>(look, "_light");
            RadialGradientBrush around = Of<RadialGradientBrush>(look, "_around");
            Func<Color> rim = () => Of<List<RadialGradientBrush>>(look, "_rims")[0].GradientStops[0].Color;
            Func<int> lightness = () => Of<RadialGradientBrush[]>(light, "_spots")[0].GradientStops[0].Color.A;
            w.Seek(Doc.Lines[0].Start + 300);
            Wait(600);
            SettingsWindow s = new SettingsWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
            s.Show();
            Wait(700);
            ToggleButton pageLook = Inside<ToggleButton>(s).First(b => b.Content as string == "Look"), pageApp = Inside<ToggleButton>(s).First(b => b.Content as string == "App and files");
            Action<ButtonBase> press = b => { ToggleButton t = b as ToggleButton; if (t != null) t.IsChecked = t.IsChecked != true; b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); };
            press(pageLook);
            Wait(300);
            Shot("80-settings-look", (FrameworkElement)s.Content);
            Check("the look has a page of its own", pageLook.IsChecked == true && pageApp.IsChecked == false && Inside<TextBlock>(s).First(t => t.Text == "Glow").IsVisible && !Inside<TextBlock>(s).First(t => t.Text == "Updates").IsVisible);
            press(pageApp);
            Wait(300);
            Shot("81-settings-app", (FrameworkElement)s.Content);
            Check("and the rest another one", !Inside<TextBlock>(s).First(t => t.Text == "Glow").IsVisible && Inside<TextBlock>(s).First(t => t.Text == "Updates").IsVisible);
            press(pageLook);

            Slider strength = Inside<Slider>(s).First();
            int normal = lightness();
            Check("the slider starts at 100%", Math.Round(strength.Value) == 100);
            strength.Value = 180;
            Wait(250);
            Check("stronger", Math.Abs(FancyLook.Strength - 1.8) < 0.001 && lightness() > normal * 1.6 && AppSettings.Get("glow", "") == "180", lightness() + " / " + normal);
            Shot("82-glow-strong");
            strength.Value = 30;
            Wait(250);
            Check("weaker", lightness() < normal * 0.4 && Math.Abs((double)Application.Current.FindResource("Fancy") - 0.3) < 0.001);
            Shot("83-glow-weak");
            strength.Value = 100;
            Wait(250);

            // Text must stay readable with the strongest light behind it, in every theme.
            foreach (Look.Theme t in Look.Themes)
            {
                Look.Apply(t.Background, t.Accent);
                Color bar = Ui.Mix(Ui.Bg, t.Accent, 0.5), glass = Ui.Mix(bar, Ui.Panel, 0.8);
                Check("text on the strongest glow, " + t.Name, Look.Contrast(Ui.Text, glass) > 4.5 && Look.Contrast(Ui.Text, bar) > 3, Look.Contrast(Ui.Text, glass).ToString("0.0") + ", " + Look.Contrast(Ui.Text, bar).ToString("0.0"));
            }
            Look.Apply(Look.Themes[0].Background, Look.Themes[0].Accent);

            FancyLook.OwnColor = Ui.Hex("#00C8FF");
            Look.Apply(Look.Background, Look.Accent);
            Color c = rim();
            Check("the light can have a color of its own", c.B > c.R + 60 && FancyLook.LightColor == Ui.Hex("#00C8FF") && AppSettings.Get("glowcolor", "") == "#00C8FF", c.ToString());
            Look.OwnSecond = Ui.Hex("#FFB000");
            Look.Apply(Look.Background, Look.Accent);
            Look.Save();
            Check("the buttons can blend into another color", ((LinearGradientBrush)Application.Current.FindResource("Accent")).GradientStops[1].Color == Ui.Hex("#FFB000") && Look.Name == "Your own");
            Color on = ((SolidColorBrush)Application.Current.FindResource("OnAccent")).Color;
            Check("text on them can be read", Look.Contrast(on, Look.Accent) > 3 && Look.Contrast(on, Ui.Hex("#FFB000")) > 3, on.ToString());
            Shot("84-own-colors");
            Look.OwnSecond = null;
            typeof(FancyLook).GetField("_colorRead", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, false);
            typeof(FancyLook).GetField("_strength", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, null);
            Look.ApplySaved();
            Check("all of it is there after a restart", Look.OwnSecond == Ui.Hex("#FFB000") && FancyLook.OwnColor == Ui.Hex("#00C8FF") && FancyLook.Strength == 1);

            Func<string, CheckBox> tick = text => Inside<CheckBox>(s).First(b => (b.Content as string ?? "").Contains(text));
            Wait(400);
            Color shine = around.GradientStops[0].Color;
            press(tick("around the video"));
            Wait(500);
            Check("no color around the video", shine != Ui.Hex("#161618") && around.GradientStops[0].Color == Ui.Hex("#161618"), shine + " > " + around.GradientStops[0].Color);
            press(tick("around the video"));
            Wait(500);
            Check("and back", around.GradientStops[0].Color == shine);
            press(tick("with the sound"));
            look.Play(500000, null);
            Check("the light stands still", light.Time < 400);
            press(tick("near the mouse"));
            Check("each switch is remembered", AppSettings.Get("glowsound", "") == "0" && AppSettings.Get("glowmouse", "") == "0" && AppSettings.Get("glowvideo", "") == "1");
            // The motion follows Windows until it is chosen here.
            List<Border> panels = Of<List<Border>>(look, "_cards");
            CheckBox motion = tick("slide in");
            Check("motion is like in Windows at first", FancyLook.Motion == SystemParameters.ClientAreaAnimation && motion.IsChecked == FancyLook.Motion && AppSettings.Get("motion", "") == "");
            if (motion.IsChecked == true) press(motion);
            Check("nothing slides without it", panels.All(p => p.RenderTransform == null || p.RenderTransform.Value.IsIdentity));
            press(motion);
            Wait(60);
            Check("switching it on shows it right away", FancyLook.Motion && AppSettings.Get("motion", "") == "1" && panels.Any(p => p.RenderTransform is TranslateTransform && ((TranslateTransform)p.RenderTransform).Y > 1) && panels.Last().Opacity < 0.5, panels.Last().Opacity.ToString());
            Wait(1500);
            Check("and nothing is left of it", panels.All(p => p.Opacity == 1 && (p.RenderTransform == null || p.RenderTransform.Value.IsIdentity)));
            around.GradientStops[0].BeginAnimation(GradientStop.ColorProperty, null);
            look.Around(Colors.Lime);
            Wait(90);
            Color half = around.GradientStops[0].Color;
            Wait(500);
            Check("colors change softly", half != around.GradientStops[0].Color && around.GradientStops[0].Color.G > 80, half + " > " + around.GradientStops[0].Color);
            typeof(FancyLook).GetField("_motion", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, null);
            Check("the choice is remembered", FancyLook.Motion);
            press(motion);
            Check("and off again", !FancyLook.Motion && AppSettings.Get("motion", "") == "0");
            press(tick("Glow and motion"));
            Check("without glow the rest can't be changed", !strength.IsEnabled && light.Visibility != Visibility.Visible);
            press(Inside<Button>(s).First(b => b.Content as string == "Normal glow"));
            Wait(250);
            Check("the glow goes back to normal", FancyLook.On && FancyLook.OwnColor == null && FancyLook.Strength == 1 && FancyLook.WithSound && FancyLook.AtMouse && strength.IsEnabled && tick("with the sound").IsChecked == true && lightness() == normal);
            Check("but the colors stay", Look.OwnSecond == Ui.Hex("#FFB000"));
            press(Inside<Button>(s).First(b => b.Content as string == "Back to normal"));
            Wait(250);
            Check("those have a button too", Look.Name == "Studio" && AppSettings.Get("second", "x") == "");
            Look.Apply(Look.Themes[0].Background, Look.Themes[0].Accent); Look.Save(); Wait(250);
            s.Close();
        }

        /// <summary>How busy one processor core is, in percent.</summary>
        static double Busy(int ms)
        {
            TimeSpan a = Process.GetCurrentProcess().TotalProcessorTime;
            Stopwatch sw = Stopwatch.StartNew();
            Wait(ms);
            return (Process.GetCurrentProcess().TotalProcessorTime - a).TotalMilliseconds / sw.ElapsedMilliseconds * 100;
        }

        /// <summary>Glow and motion must look good, cost nothing while nobody plays a video, and go away completely.</summary>
        static void Fancy()
        {
            string kept = Doc.ToAss(), dir = Path.Combine(Path.GetDirectoryName(outDir), "speechtest");
            Check("it is on at first", FancyLook.On);
            w.LoadVideo(Path.Combine(dir, "speech.mp4"));
            WaitForSound();
            double[] words = File.ReadAllLines(Path.Combine(dir, "speech.tsv")).Select(l => double.Parse(l.Split('\t')[0], Util.Inv)).OrderBy(x => x).ToArray();
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            string[] says = { "Welcome back to my channel!", "Today we build a house", "- It's behind you! Run!", "That was so close", "Nobody has ever done this before", "Give me your shield", "We did it!", "See you next time" };
            for (int i = 0; i + 6 <= words.Length && i / 6 < says.Length; i += 6) d.Add((long)words[i] / 10 * 10, (long)words[Math.Min(words.Length - 1, i + 5)] / 10 * 10 + 300, "Default", says[i / 6]);
            Call("LoadDoc", d, null, null, null);
            CrewPreset.Apply(d, d.Lines.Where((l, i) => i % 4 == 0), CrewPreset.People[0], null);
            CrewPreset.Apply(d, d.Lines.Where((l, i) => i % 4 == 1), CrewPreset.People[1], null);
            Presets.Apply(d, d.Lines.Where((l, i) => i % 4 == 2), Presets.All.First(p => p.Name == "Neon pink"));
            Presets.Apply(d, d.Lines.Where((l, i) => i % 4 == 3), Presets.All.First(p => p.Name == "Fire"));
            C<ListView>("List").SelectedIndex = 2;
            Call("LoadEditor");
            Call("Commit", new object[] { null });
            Wait(1500);
            FancyLook look = (FancyLook)Field("_fancy");
            LightView light = Of<LightView>(look, "_light");
            Check("all seven panels are found", look.Cards == 7, look.Cards.ToString());
            Shot("70-fancy");
            double still = Busy(3000);
            Call("Play", -1.0);
            Wait(1200);
            double playing = Busy(3000), least = 2, most = -1;
            for (int i = 0; i < 40; i++) { Wait(30); least = Math.Min(least, light.Energy); most = Math.Max(most, light.Energy); }
            Check("the light follows the sound", most - least > 0.15 && most > 0.3, least + " to " + most);
            Call("Pause");
            Wait(1200);
            Check("and calms down after it", light.Energy < 0.01, light.Energy.ToString());
            Console.WriteLine("  busy: " + still.ToString("0.0") + "% standing still, " + playing.ToString("0.0") + "% while playing");
            Check("nothing moves while nobody plays", still < 4, still.ToString("0.0") + "%");
            // The mouse: everything lights up, gets pressed and goes back.
            Func<Type, string, DependencyPropertyKey> key = (t, n) => (DependencyPropertyKey)t.GetField(n, BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            DependencyPropertyKey over = key(typeof(UIElement), "IsMouseOverPropertyKey"), pressed = key(typeof(ButtonBase), "IsPressedPropertyKey");
            List<UIElement> targets = new List<UIElement> { C<Button>("ExportBtn"), C<Button>("PlayBtn"), C<Button>("OpenBtn"), C<Button>("AddBtn"), C<ToggleButton>("ItalicBtn"), (UIElement)C<Panel>("CrewDots").Children[4], ((Panel)C<FrameworkElement>("Palette")).Children[4], (UIElement)C<ListView>("List").ItemContainerGenerator.ContainerFromIndex(4), C<CheckBox>("GrowCheck"), C<Slider>("SeekBar") };
            int errors = failed;
            foreach (UIElement el in targets) el.SetValue(over, true);
            List<RadialGradientBrush> rims = Of<List<RadialGradientBrush>>(look, "_rims");
            List<Border> cards = Of<List<Border>>(look, "_cards");
            for (int i = 0; i < rims.Count; i++) rims[i].Center = rims[i].GradientOrigin = ((UIElement)w.Content).TranslatePoint(new Point(700, 400), cards[i]);
            Wait(120);
            Shot("74-mouse");
            foreach (UIElement el in targets.OfType<ButtonBase>()) el.SetValue(pressed, true);
            Wait(150);
            Shot("75-pressed");
            foreach (UIElement el in targets.OfType<ButtonBase>()) el.SetValue(pressed, false);
            foreach (UIElement el in targets) el.SetValue(over, false);
            Wait(600);
            Check("pointing and pressing works everywhere", failed == errors);
            Check("the light at the mouse is there", rims.Count == 7 && cards.All(c => c.BorderBrush is RadialGradientBrush));
            foreach (string theme in new[] { "Midnight", "Plum", "Ocean", "Light", "Sky", "Black" })
            {
                Look.Theme t = Look.Themes.First(x => x.Name == theme);
                Look.Apply(t.Background, t.Accent);
                Shot("71-fancy-" + theme.ToLowerInvariant());
            }
            Look.Apply(Look.Themes[0].Background, Look.Themes[0].Accent);
            FancyLook.On = false;
            Wait(200);
            Check("it can be switched off", light.Visibility != Visibility.Visible && (double)Application.Current.FindResource("Fancy") == 0 && ((SolidColorBrush)Application.Current.FindResource("Glass")).Opacity == 1 && AppSettings.Get("fancy", "") == "0");
            Shot("72-plain");
            Call("Play", -1.0);
            Wait(1200);
            Console.WriteLine("  without it: " + Busy(3000).ToString("0.0") + "% while playing");
            Call("Pause");
            FancyLook.On = true;
            Check("and on again", light.Visibility == Visibility.Visible && (double)Application.Current.FindResource("Fancy") == 1);
            SettingsWindow s = new SettingsWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
            s.Show();
            Wait(600);
            Shot("73-settings", (FrameworkElement)s.Content);
            s.Close();
            Call("ForgetVideo");
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        static T Of<T>(object o, string field) where T : class { return (T)o.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }

        static TranslateWindow OpenTranslate(List<SubLine> all, List<SubLine> some, string language)
        {
            TranslateWindow t = new TranslateWindow(all, some) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
            t.Show();
            ComboBox box = Of<ComboBox>(t, "_language");
            box.SelectedItem = box.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == language);
            return t;
        }

        static void Go(TranslateWindow t) { Of<Button>(t, "_start").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

        /// <summary>The real translator, from its window to the finished file.</summary>
        static void Translating()
        {
            string kept = Doc.ToAss(), dir = Path.Combine(Path.GetDirectoryName(outDir), "speechtest");
            SubDoc d = SubDoc.CreateNew();
            d.Lines.Clear();
            d.Add(0, 1800, "Default", "Today we are going to");
            d.Add(1900, 3600, "Default", "build the biggest house");
            d.Add(3700, 5000, "Default", "in the whole world.");
            d.Add(5200, 7000, "Red", "- He's behind you! Run!");
            d.Add(7200, 9500, "Default", "I bought a {\\c&H0000FF&}red car{\\c} yesterday.");
            d.Add(9700, 12000, "Default", "Thank you so much for watching!");
            d.Add(12200, 14000, "Default", "{\\t(0,500,\\fs60)}Custom codes");
            Presets.Apply(d, new[] { d.Lines[5] }, Presets.All.First(p => p.Name == "Rainbow"));
            string file = Path.Combine(outDir, "english.ass");
            File.WriteAllText(file, d.ToAss());
            w.OpenAny(file);
            w.LoadVideo(Path.Combine(dir, "speech.mp4"));
            Check("there is a button for it", C<Button>("TranslateBtn").IsVisible);
            List<SubLine> all = Doc.Lines.ToList();
            string before = Doc.ToAss();

            TranslateWindow t = OpenTranslate(all, all.Take(2).ToList(), "is");
            Check("one can choose the selected ones", Of<ComboBox>(t, "_which").Items.Count == 2 && !t.OnlySelected && t.NewFile);
            Of<ComboBox>(t, "_which").SelectedIndex = 1;
            Check("those stay in the same file", t.OnlySelected && !t.NewFile && Of<CheckBox>(t, "_newFile").Visibility != Visibility.Visible);
            Of<ComboBox>(t, "_which").SelectedIndex = 0;
            Wait(200);
            Shot("63-translate", (FrameworkElement)t.Content);
            t.BeforeStart = () => false;
            Go(t);
            Check("nothing starts when saving was cancelled", Of<Button>(t, "_start").IsEnabled);
            t.BeforeStart = null;
            Go(t);
            Wait(3000);
            Shot("64-translating", (FrameworkElement)t.Content);
            Of<Button>(t, "_close").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            for (int i = 0; i < 80 && !Of<Button>(t, "_start").IsEnabled; i++) Wait(50);
            Check("it can be stopped", Of<TextBlock>(t, "_status").Text == "Stopped. Nothing was changed." && t.Answers == null && Doc.ToAss() == before, Of<TextBlock>(t, "_status").Text);
            Stopwatch sw = Stopwatch.StartNew();
            Go(t);
            for (int i = 0; i < 1200 && t.IsVisible; i++) Wait(100);
            Console.WriteLine("  translated in " + sw.ElapsedMilliseconds + " ms, " + Of<TextBlock>(t, "_status").Text);
            Check("the window closes when it is done", !t.IsVisible && t.Answers != null, Of<TextBlock>(t, "_status").Text);
            Check("the language is remembered", AppSettings.Get("translate", "") == "is");
            w.ApplyTranslation(t.Answers, t.Target, all, true);
            foreach (SubLine l in Doc.Lines) Console.WriteLine("    " + Util.StripTags(l.Text));
            string plain = string.Join(" ", Doc.Lines.Select(l => Util.StripTags(l.Text)));
            Check("it is a new file with a name of its own", w.Title.Contains("english (Icelandic)") && w.Title.StartsWith("\u2022") && Field("_path") == null, w.Title);
            Check("the other file is as it was", File.ReadAllText(file) == before || SubDoc.ParseAss(File.ReadAllText(file)).ToAss() == before);
            Check("the video stays", ((string)Field("_mediaPath")).EndsWith("speech.mp4"));
            Check("real Icelandic, with its own letters", plain.Contains("\u00FE") && plain.Contains("\u00F0") && !plain.Any(c => "\u0111\u016B\u0137\u0169".IndexOf(c) >= 0) && plain.Contains("bíl"), plain);
            Check("both sentences are there", Util.StripTags(Doc.Lines[3].Text).StartsWith("- ") && Util.StripTags(Doc.Lines[3].Text).Count(c => c == '!') == 2, Doc.Lines[3].Text);
            Check("the red words are still red", Regex.IsMatch(Doc.Lines[4].Text, @"\\c&H0000FF&\}[^\{]*b\u00EDl"), Doc.Lines[4].Text);
            Check("the rainbow too", Regex.Matches(Doc.Lines[5].Text, @"\\c&H").Count > 8 && Doc.Lines[5].Style == "Rainbow", Doc.Lines[5].Text);
            Check("times stay", Doc.Lines.Select(l => l.Start + "-" + l.End).SequenceEqual(all.Select(l => l.Start + "-" + l.End)));
            Check("custom codes stay and are told about", Doc.Lines[6].Text.Contains("Custom codes") && C<TextBlock>("StatusText").Text.Contains("1 line uses"), C<TextBlock>("StatusText").Text);
            C<ListView>("List").SelectedIndex = 4;
            Shot("65-translated");
            w.Undo();
            Check("undo brings the English back", Util.StripTags(Doc.Lines[0].Text) == "Today we are going to");
            w.Redo();

            // Again from the translated file, only two lines, in the same file. Two small files are missing and are downloaded.
            string aside = Path.Combine(outDir, "aside");
            Directory.CreateDirectory(aside);
            string[] small = { "config.json", "shared_vocabulary.json" };
            foreach (string s in small) { File.Delete(Path.Combine(aside, s)); File.Move(Path.Combine(Translator.Folder, s), Path.Combine(aside, s)); }
            try
            {
                List<SubLine> two = Doc.Lines.Skip(4).Take(2).ToList();
                TranslateWindow u = OpenTranslate(Doc.Lines.ToList(), two, "de");
                Check("it says what it downloads", Of<TextBlock>(u, "_note").Text.Contains("the translator (5 MB)") && (string)Of<Button>(u, "_start").Content == "Download and translate", Of<TextBlock>(u, "_note").Text);
                Of<ComboBox>(u, "_which").SelectedIndex = 1;
                Go(u);
                for (int i = 0; i < 1200 && u.IsVisible; i++) Wait(100);
                Check("the download works", !u.IsVisible && u.Answers != null && Translator.HasModel, Of<TextBlock>(u, "_status").Text);
                string rest = Doc.Lines[0].Text;
                w.ApplyTranslation(u.Answers, u.Target, two, false);
                Check("only those two changed, from Icelandic to German", Doc.Lines[0].Text == rest && Util.StripTags(Doc.Lines[4].Text).Contains("Auto") && w.Title.Contains("(Icelandic)"), Util.StripTags(Doc.Lines[4].Text) + " / " + w.Title);
            }
            finally { foreach (string s in small) if (!File.Exists(Path.Combine(Translator.Folder, s))) File.Move(Path.Combine(aside, s), Path.Combine(Translator.Folder, s)); }
            Check("no temporary files stay behind", !Directory.Exists(SpeechJob.WorkFolder) || !Directory.EnumerateFileSystemEntries(SpeechJob.WorkFolder).Any());
            Call("ForgetVideo");
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        static void PresetGallery()
        {
            string kept = Doc.ToAss();
            SubDoc d = SubDoc.CreateNew();
            d.Lines[0].Text = "Look at this subtitle";
            d.Add(3000, 6000, "Default", "And at {\\c&H0000FF&}this{\\c&HFFFFFF&} one");
            d.Add(6000, 9000, "Default", "{\\t(0,500,\\fs60)}Custom codes");
            Call("LoadDoc", d, null, null, null);
            // The whole toolbar must fit in the smallest window, also while there is an update.
            double normalWidth = w.Width;
            w.Width = w.MinWidth;
            string updateText = C<TextBlock>("UpdateText").Text;
            typeof(MainWindow).GetField("_newVersion", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, new Version(1, 13, 0));
            Call("ShowUpdateText");
            Check("a short text in a small window", C<TextBlock>("UpdateText").Text == "Update");
            w.Width = 1500; w.UpdateLayout(); Wait(50);
            Check("and the version in a wide one", C<TextBlock>("UpdateText").Text == "Update to 1.13.0", C<TextBlock>("UpdateText").Text);
            w.Width = w.MinWidth; w.UpdateLayout(); Wait(50);
            w.UpdateLayout();
            double leftEnd = C<ComboBox>("FormatBox").TranslatePoint(new Point(C<ComboBox>("FormatBox").ActualWidth, 0), (UIElement)w.Content).X, rightStart = C<Button>("UpdateBtn").TranslatePoint(new Point(0, 0), (UIElement)w.Content).X;
            Check("the toolbar fits in a small window", rightStart - leftEnd > 4, leftEnd + " / " + rightStart);
            Shot("66-small");
            typeof(MainWindow).GetField("_newVersion", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, null);
            C<TextBlock>("UpdateText").Text = updateText;
            w.Width = normalWidth;
            Click("PresetsBtn");
            PresetPanel panel = (PresetPanel)Field("_presets");
            Stopwatch sw = Stopwatch.StartNew();
            while (!panel.AllDrawn && sw.ElapsedMilliseconds < 20000) Wait(50);
            Console.WriteLine("  " + Presets.All.Length + " presets drawn in " + sw.ElapsedMilliseconds + " ms");
            Check("the gallery shows every preset", panel.IsVisible && panel.AllDrawn);
            Shot("61-presets");
            List<Button> tiles = Parts<Button>(panel).Where(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("Preset ")).ToList();
            Check("one tile for each", tiles.Count == Presets.All.Length);
            ScrollViewer scroll = Parts<ScrollViewer>(panel).First();
            for (int i = 1; i <= 2; i++) { scroll.ScrollToVerticalOffset(i * scroll.ViewportHeight); Shot("61-presets-" + (i + 1), panel); }
            Action<string> pick = n => tiles.First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Preset " + n).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            pick("Fire");
            Check("a click gives the subtitle that look", Line.Style == "Fire" && Regex.Matches(Line.Text, @"\\c&H").Count > 10 && d.Lines[1].Style == "Default", Line.Text);
            C<ListView>("List").SelectAll();
            pick("Scary");
            Check("on all selected subtitles, and off with the old look", d.Lines[0].Text == "{\\ytshake(8)}Look at this subtitle" && d.Lines[1].Text == "{\\ytshake(8)}And at this one", d.Lines[0].Text + " | " + d.Lines[1].Text);
            Check("custom codes are left alone", d.Lines[2].Text == "{\\t(0,500,\\fs60)}Custom codes" && d.Lines[2].Style == "Default" && C<TextBlock>("StatusText").Text.Contains("1 line uses"), C<TextBlock>("StatusText").Text);
            w.Undo();
            Check("one undo for all of them", Doc.Lines[0].Style == "Fire" && Doc.Lines[1].Style == "Default");
            w.Undo();
            C<ListView>("List").SelectedIndex = 0;
            pick("Short video");
            Check("a preset can bring a word effect", C<ComboBox>("KaraokeBox").SelectedIndex == (int)KaraokeMode.CurrentWord, Line.Text);
            pick("Movie");
            Check("which goes away with it", Line.Text == "{\\fad(300,300)}Look at this subtitle" && Line.Style == "Movie", Line.Text);
            Shot("62-preset-used");
            Call("AddLine", 9500.0);
            Check("the next new line has the same look", Line.Style == "Movie");
            Click("PresetsBtn");
            Check("the button closes the gallery", !panel.IsVisible && C<ListView>("List").IsVisible);
            Call("LoadDoc", SubDoc.ParseAss(kept), null, null, null);
        }

        static IEnumerable<T> Parts<T>(DependencyObject from) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
            {
                DependencyObject c = VisualTreeHelper.GetChild(from, i);
                if (c is T) yield return (T)c;
                foreach (T t in Parts<T>(c)) yield return t;
            }
        }

        static void Themes()
        {
            Color bg = Res("Bg"), panel = Res("Panel"), text = Res("Text");
            Check("the normal look is unchanged", Look.IsNormal && bg == Ui.Hex("#222224") && panel == Ui.Hex("#2C2C2F") && text == Ui.Hex("#DCDCDC") && Look.Name == "Normal");
            C<ListView>("List").SelectedIndex = 3;
            string doc = Doc.ToAss();
            List<Look.Theme> all = Look.Themes.ToList();
            // Colors that somebody could pick, also difficult ones.
            all.Add(new Look.Theme { Name = "own yellow", Background = Ui.Hex("#3A1C71"), Accent = Ui.Hex("#FFE600") });
            all.Add(new Look.Theme { Name = "own red", Background = Ui.Hex("#B00020"), Accent = Ui.Hex("#FFFFFF") });
            all.Add(new Look.Theme { Name = "own gray", Background = Ui.Hex("#6F6F6F"), Accent = Ui.Hex("#6F6F6F") });
            all.Add(new Look.Theme { Name = "own pink", Background = Ui.Hex("#FFC0E0"), Accent = Ui.Hex("#000000") });
            foreach (Look.Theme t in all)
            {
                Stopwatch clock = Stopwatch.StartNew();
                Look.Apply(t.Background, t.Accent);
                long ms = clock.ElapsedMilliseconds;
                double a = Look.Contrast(Res("Text"), Res("Panel")), b = Look.Contrast(Res("Dim"), Res("Panel")), c = Look.Contrast(Res("OnAccent"), t.Accent), d = Look.Contrast(Res("Text"), Res("Raised")), e = Look.Contrast(Res("Text"), Res("Field"));
                Console.WriteLine("  " + t.Name.PadRight(11) + "text " + a.ToString("0.0") + ", quiet text " + b.ToString("0.0") + ", on buttons " + d.ToString("0.0") + ", in boxes " + e.ToString("0.0") + ", on the accent " + c.ToString("0.0") + ", " + ms + " ms");
                Check("readable: " + t.Name, a >= 4.5 && d >= 4 && e >= 4.5 && b >= 2.6 && c >= 2.9);
                Check("changes at once: " + t.Name, ((SolidColorBrush)((Panel)w.Content).Background).Color == t.Background && ms < 400, ms + " ms");
                if (t.Name.StartsWith("own ") || t.Name == "Normal") continue;
                Wait(150);
                Shot("50-theme-" + t.Name.ToLowerInvariant());
            }
            Check("colors never change the subtitles", Doc.ToAss() == doc);

            // The settings window.
            Look.Apply(Look.Themes[2].Background, Look.Themes[2].Accent);
            SettingsWindow s = new SettingsWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
            s.Show();
            Wait(900);
            Func<string, Button> named = n => Inside<Button>(s).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == n);
            named("Theme Light").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Wait(400);
            Check("a theme from the settings", Look.Name == "Light" && AppSettings.Get("background", "") == "#F2F2F5" && Inside<TextBlock>(s).Any(t => t.Text == "Light"), Look.Name);
            Shot("51-settings-light", (FrameworkElement)s.Content);
            named("Color of buttons and marks").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Wait(200);
            ColorPopup picker = (ColorPopup)typeof(SettingsWindow).GetField("_picker", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(s);
            typeof(ColorPopup).GetMethod("Set", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(picker, new object[] { Ui.Hex("#7C5CFF"), true });
            Wait(300);
            Check("an own color for buttons", Look.Accent == Ui.Hex("#7C5CFF") && Look.Background == Ui.Hex("#F2F2F5") && Look.Name == "Your own", Look.Name + " " + Look.Accent);
            ((Popup)typeof(ColorPopup).GetField("_popup", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(picker)).IsOpen = false;
            CheckBox line = Inside<CheckBox>(s).First();
            line.IsChecked = false;
            line.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("the line at the top can go", !C<FrameworkElement>("PeopleLine").IsVisible && !Look.ShowLine);
            line.IsChecked = true;
            line.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            // Starting the app again.
            Look.Apply(Look.Themes[0].Background, Look.Themes[0].Accent);
            Look.ApplySaved();
            Check("the colors are kept for next time", Look.Accent == Ui.Hex("#7C5CFF") && Look.IsLight);
            Inside<Button>(s).First(b => b.Content as string == "Back to normal").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Wait(400);
            Check("back to the colors of a fresh installation", Look.Name == "Studio" && AppSettings.Get("accent", "") == Look.Text(Look.Start.Accent));
            Look.Apply(Look.Themes[0].Background, Look.Themes[0].Accent); Look.Save(); Wait(300);
            Check("back to normal", Look.IsNormal && Res("Bg") == bg && Res("Panel") == panel && Res("Text") == text && Ui.Accent == Ui.Hex("#F03A45") && C<FrameworkElement>("PeopleLine").IsVisible);
            Shot("52-settings-colors", (FrameworkElement)s.Content);
            s.Close();
        }

        static string CopyText { get { return C<FrameworkElement>("CopyPanel").IsVisible ? C<TextBlock>("CopyTitle").Text + ": " + C<TextBlock>("CopyText").Text.Replace("\n", " ") : ""; } }

        /// <summary>Loads a file and waits until it plays or the app gives up.</summary>
        static bool Loads(string file, int seconds = 40)
        {
            w.LoadVideo(file);
            for (int i = 0; i < seconds * 20; i++)
            {
                Wait(50);
                if (C<Button>("CopyStopBtn").Content.Equals("OK") && C<FrameworkElement>("CopyPanel").IsVisible) return false;
                // A video that opened with only its sound may still get a copy.
                if ((bool)Field("_hasVideo") && Field("_copying") == null && (C<MediaElement>("Media").HasVideo || i > 25)) return true;
            }
            return false;
        }

        /// <summary>Going to another file and back must bring back the video, at the same place.</summary>
        static void Switching(string dir)
        {
            string home = Path.Combine(outDir, "switch"), a = Path.Combine(home, "one.ass"), b = Path.Combine(home, "two \u00FE\u00E6.ass"), srt = Path.Combine(home, "three.srt"), beside = Path.Combine(home, "four.srt"), aegi = Path.Combine(home, "five.ass");
            if (Directory.Exists(home)) Directory.Delete(home, true);
            Directory.CreateDirectory(home);
            string plain = Path.Combine(dir, "plain.mp4"), ten = Path.Combine(dir, "tenbit.mp4"), own = Path.Combine(home, "mine.mp4");
            File.Copy(plain, own);
            File.Copy(plain, Path.Combine(home, "aegisub.mp4"));
            File.Copy(Path.Combine(dir, "stream.ts"), Path.Combine(home, "four.ts"));
            Func<string, string> ass = extra => string.Join("\r\n", "[Script Info]", "ScriptType: v4.00+", "PlayResX: 1280", "PlayResY: 720", "", extra + "[V4+ Styles]", "Format: Name, Fontname, Fontsize", "Style: Default,Roboto,38", "",
                "[Events]", "Format: Layer, Start, End, Style, Text", "Dialogue: 0,0:00:00.00,0:00:01.00,Default,First", "Dialogue: 0,0:00:01.00,0:00:03.00,Default,Second", "");
            File.WriteAllText(a, ass(""));
            File.WriteAllText(b, ass(""));
            // Aegisub writes the video as a path from where the subtitles are.
            File.WriteAllText(aegi, ass("[Aegisub Project Garbage]\r\nVideo File: aegisub.mp4\r\nVideo Position: 5\r\n\r\n"));
            foreach (string s in new[] { srt, beside }) File.WriteAllText(s, "1\r\n00:00:00,000 --> 00:00:01,000\r\nHello\r\n");
            // With a place of its own. Without one the app asks where to save it, and nobody here could answer.
            typeof(MainWindow).GetField("_path", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, Path.Combine(home, "before.ass"));
            Call("SaveAss");
            Func<string, bool> plays = video =>
            {
                for (int i = 0; i < 300 && !((bool)Field("_hasVideo") && Field("_copying") == null && (double)Field("_resumeAt") < 0); i++) Wait(50);
                Wait(200);
                return (bool)Field("_hasVideo") && (string)Field("_mediaPath") == video && C<MediaElement>("Media").HasVideo;
            };
            Func<double> pos = () => (double)Field("_pos");

            w.OpenAny(a);
            Check("a file without a video starts without one", Field("_mediaPath") == null || !(bool)Field("_hasVideo"), "" + Field("_mediaPath"));
            w.LoadVideo(plain);
            Check("the video of the first file", plays(plain));
            w.Seek(2200);
            w.OpenAny(b);
            Check("another file doesn't get the wrong video", Field("_mediaPath") == null && !(bool)Field("_hasVideo") && C<FrameworkElement>("NoVideo").IsVisible, "" + Field("_mediaPath"));
            w.LoadVideo(ten);
            Check("the second file gets its own", plays(ten));
            w.Seek(1500);
            w.OpenAny(a);
            Check("back in the first file, its video is there again", plays(plain), Field("_mediaPath") + " " + CopyText);
            Check("at the same place", Math.Abs(pos() - 2200) < 60 && Math.Abs(C<MediaElement>("Media").Position.TotalMilliseconds - 2200) < 120 && Util.StripTags(Line.Text) == "Second", pos() + " " + C<MediaElement>("Media").Position + " " + Line.Text);
            Console.WriteLine("  status: " + C<TextBlock>("StatusText").Text);
            Shot("47-back");
            w.OpenAny(b);
            Check("and the same for the second one", plays(ten) && Math.Abs(pos() - 1500) < 60, Field("_mediaPath") + " " + pos());
            Check("switching doesn't change the files", !w.Title.StartsWith("\u2022"), w.Title);

            // Closing the app and starting it again.
            Call("RememberVideo");
            MainWindow second = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
            second.Show();
            Wait(300);
            second.OpenAny(a);
            Wait(1200);
            FieldInfo media = typeof(MainWindow).GetField("_mediaPath", BindingFlags.NonPublic | BindingFlags.Instance), at = typeof(MainWindow).GetField("_pos", BindingFlags.NonPublic | BindingFlags.Instance);
            Check("it is remembered after the app was closed", (string)media.GetValue(second) == plain && Math.Abs((double)at.GetValue(second) - 2200) < 60, media.GetValue(second) + " " + at.GetValue(second));
            second.Close();

            // A video that is deleted later.
            w.OpenAny(a);
            w.LoadVideo(own);
            Check("a new video for the same file", plays(own));
            w.OpenAny(b);
            plays(ten);
            for (int i = 0; i < 20 && File.Exists(own); i++) { try { File.Delete(own); } catch (IOException) { Wait(200); } }
            w.OpenAny(a);
            Wait(300);
            Check("a deleted video is explained", Field("_mediaPath") == null && C<TextBlock>("StatusText").Text.Contains("isn't there anymore"), C<TextBlock>("StatusText").Text);

            // Other ways a file gets its video.
            w.OpenAny(beside);
            Check("a video with the same name is found", plays(Path.Combine(home, "four.ts")), "" + Field("_mediaPath"));
            w.OpenAny(aegi);
            Check("a video from an Aegisub file is found", plays(Path.Combine(home, "aegisub.mp4")), "" + Field("_mediaPath"));
            Call("NewFile");
            w.LoadVideo(ten);
            Check("a new file with a video", plays(ten));
            w.OpenAny(srt);
            Check("a video that was loaded first stays for the file opened after it", (string)Field("_mediaPath") == ten && (bool)Field("_hasVideo"), "" + Field("_mediaPath"));
            w.OpenAny(b);
            plays(ten);
            w.OpenAny(srt);
            Check("and belongs to it from then on", plays(ten));
            // An unsaved file that is saved for the first time.
            Call("NewFile");
            w.LoadVideo(plain);
            plays(plain);
            string fresh = Path.Combine(home, "six.ass");
            typeof(MainWindow).GetField("_path", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, fresh);
            Call("SaveAss");
            w.OpenAny(srt);
            plays(ten);
            w.OpenAny(fresh);
            Check("a first save remembers the video too", plays(plain));
            w.OpenAny(Path.Combine(outDir, "test.ass"));
        }

        /// <summary>One video right after another. A late message of the first one must not count for the second.</summary>
        static void QuickChanges(string dir)
        {
            string first = Path.Combine(dir, "plain.mp4"), second = Path.Combine(dir, "dvd.mpg");
            int empty = 0, wrong = 0, never = 0;
            string all = "";
            for (int i = 0; i < 40; i++)
            {
                w.LoadVideo(i % 2 == 0 ? first : second);
                Stopwatch t = Stopwatch.StartNew();
                // Sometimes the app is busy in between, and then the message of the first one waits in the line.
                if (i % 4 < 2) { Wait(5 + i); System.Threading.Thread.Sleep(i * 12 % 480); }
                while (t.ElapsedMilliseconds < i * 12 % 480) Wait(5);
                w.LoadVideo(i % 2 == 0 ? second : first);
                for (int k = 0; k < 250 && !(bool)Field("_hasVideo"); k++) Wait(20);
                double early = (double)Field("_videoLength");
                Wait(350);
                double late = (double)Field("_videoLength"), right = i % 2 == 0 ? 3000 : 4000;
                if (!(bool)Field("_hasVideo")) never++;
                if (early < 1) empty++;
                if (Math.Abs(late - right) > 300) wrong++;
                if (early < 1 || Math.Abs(late - right) > 300) all += " " + i * 12 % 480 + " ms: " + early + " then " + late;
            }
            Check("a video right after another one", empty == 0 && wrong == 0 && never == 0, "no length at first: " + empty + ", wrong in the end: " + wrong + ", never open: " + never + " of 40;" + all);
        }

        /// <summary>Every kind of video and sound, the way somebody would load them.</summary>
        static void Kinds(string dir)
        {
            MediaElement media = C<MediaElement>("Media");
            foreach (string file in Directory.GetFiles(dir).OrderBy(f => f))
            {
                string name = Path.GetFileName(file);
                Stopwatch clock = Stopwatch.StartNew();
                bool ok = Loads(file), picture = media.HasVideo, sound = media.HasAudio, copy = (bool)Field("_playsCopy");
                double length = (double)Field("_videoLength") / 1000;
                Console.WriteLine("  " + name.PadRight(24) + (ok ? copy ? "copy   " : "direct " : "FAILED ") + clock.Elapsed.TotalSeconds.ToString("0.0") + " s, picture " + picture + ", sound " + sound + ", " + length.ToString("0.0") + " s " + CopyText);
                Check("opens " + name, ok && sound && picture == !name.StartsWith("song.") && length > 2.9 && length < 4.4, CopyText);
                Check("speech still hears the real file " + name, (string)Field("_mediaPath") == file);
            }
            QuickChanges(dir);
            string ten = Path.Combine(dir, "tenbit.mp4");
            w.Seek(0);
            Stopwatch quick = Stopwatch.StartNew();
            w.LoadVideo(Path.Combine(dir, "song.mp3"));
            while (!(bool)Field("_hasVideo") && quick.ElapsedMilliseconds < 8000) Wait(20);
            Check("sound opens right away", quick.ElapsedMilliseconds < 1500, quick.ElapsedMilliseconds + " ms");
            // A song after a video sometimes only opened when it was over.
            List<long> after = new List<long>();
            for (int i = 0; i < 12; i++)
            {
                w.LoadVideo(Path.Combine(dir, "plain.mp4"));
                for (int k = 0; k < 100 && !(bool)Field("_hasVideo"); k++) Wait(20);
                Stopwatch t = Stopwatch.StartNew();
                w.LoadVideo(Path.Combine(dir, i % 2 == 0 ? "song.mp3" : "song.aac"));
                while (!(bool)Field("_hasVideo") && t.ElapsedMilliseconds < 8000) Wait(20);
                after.Add(t.ElapsedMilliseconds);
            }
            Check("also right after a video, every time", after.All(t => t < 1500), string.Join(" ", after));
            Wait(300);
            Check("and waits until it is played", !(bool)Field("_playing") && media.Position.TotalMilliseconds < 100 && !media.IsMuted, media.Position.ToString());
            Stopwatch again = Stopwatch.StartNew();
            Check("the second time the copy is there already", Loads(ten) && again.ElapsedMilliseconds < 1500 && (bool)Field("_playsCopy"), again.ElapsedMilliseconds + " ms");
            Check("no half copies are left", !Directory.GetFiles(MediaCopy.Folder).Any(f => f.Contains(".part.")) && Directory.GetFiles(MediaCopy.Folder).Length <= 9, Directory.GetFiles(MediaCopy.Folder).Length.ToString());

            // Files that are no video at all.
            string broken = Path.Combine(outDir, "broken.mp4"), text = Path.Combine(outDir, "text.mkv");
            byte[] noise = new byte[200000];
            new Random(1).NextBytes(noise);
            File.WriteAllBytes(broken, noise);
            File.WriteAllText(text, "this is no video");
            foreach (string bad in new[] { broken, text })
            {
                Check("a broken file is explained: " + Path.GetFileName(bad), !Loads(bad, 20) && CopyText.Contains("can't be opened"), CopyText);
                Console.WriteLine("  " + CopyText);
            }
            Shot("27-broken");
            Click("CopyStopBtn");
            Check("and the message can be closed", CopyText == "");

            // Cancel, and another video while a copy is being made.
            string big = Path.Combine(Path.GetDirectoryName(dir), "big.mkv");
            if (File.Exists(big))
            {
                w.LoadVideo(big);
                for (int i = 0; i < 100 && (CopyText == "" || C<ProgressBar>("CopyBar").Value < 3); i++) Wait(50);
                Shot("26-copying");
                Check("the progress is shown", CopyText.StartsWith("Getting this file ready") && C<ProgressBar>("CopyBar").Value > 0, CopyText + C<ProgressBar>("CopyBar").Value);
                Click("CopyStopBtn");
                Wait(800);
                // The waves on the timeline are read by another ffmpeg, which may go on.
                for (int i = 0; i < 200 && Field("_reading") != null; i++) Wait(100);
                Check("cancel stops it", CopyText == "" && !Directory.GetFiles(MediaCopy.Folder).Any(f => f.Contains(".part.")) && MyHelpers("ffmpeg") == 0, MyHelpers("ffmpeg") + " still running");
                w.LoadVideo(big);
                Wait(1200);
                Check("another video goes first", Loads(Path.Combine(dir, "plain.mp4")) && CopyText == "" && media.Source.LocalPath.EndsWith("plain.mp4"));
                Wait(1500);
                Check("and stays", media.Source != null && media.Source.LocalPath.EndsWith("plain.mp4"));
                Stopwatch full = Stopwatch.StartNew();
                Check("a long video gets ready", Loads(big, 120));
                Console.WriteLine("  2 minutes of 1080p HEVC: ready in " + full.Elapsed.TotalSeconds.ToString("0.0") + " s");
            }

            // A PC without ffmpeg.
            string path = Environment.GetEnvironmentVariable("PATH");
            Environment.SetEnvironmentVariable("PATH", string.Join(";", path.Split(';').Where(p => p.Length > 0 && !File.Exists(Path.Combine(p.Trim('"'), "ffmpeg.exe")))));
            w.LoadVideo(Path.Combine(dir, "plain.mp4"));
            Wait(500);
            MediaCopy.DeleteAll();
            foreach (string name in new[] { "vp9.webm", "tenbit.mp4", "av1.mp4", "theora.ogv", "song.opus", "song.ogg" })
            {
                bool ok = Loads(Path.Combine(dir, name));
                double length = (double)Field("_videoLength") / 1000;
                Console.WriteLine("  without ffmpeg: " + name.PadRight(14) + (ok ? "ok " : "FAILED ") + media.HasVideo + " " + media.HasAudio + " " + length.ToString("0.0") + " s " + CopyText);
                Check("without ffmpeg: " + name, ok && media.HasVideo == !name.StartsWith("song.") && media.HasAudio && length > 2.9 && length < 4.4, CopyText);
            }
            Environment.SetEnvironmentVariable("PATH", path);
            w.LoadVideo(Path.Combine(dir, "plain.mp4"));
            Wait(400);
        }

        static List<T> Inside<T>(DependencyObject o) where T : DependencyObject
        {
            List<T> found = new List<T>();
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                DependencyObject c = VisualTreeHelper.GetChild(o, i);
                if (c is T) found.Add((T)c);
                found.AddRange(Inside<T>(c));
            }
            return found;
        }

        static void Settings()
        {
            Check("first settings", AppSettings.LookForUpdates && !AppSettings.ReopenLast && !AppSettings.NewIsCrew && AppSettings.NewLineMs == 2000);
            Check("the last saved file is remembered", AppSettings.LastFile.EndsWith("test.ass"), AppSettings.LastFile);
            Func<SettingsWindow> open = () =>
            {
                SettingsWindow x = new SettingsWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
                x.Show();
                Wait(900);
                return x;
            };
            SettingsWindow s = open();
            Shot("23-settings", (FrameworkElement)s.Content);
            Check("a copy that isn't installed has no installation switches", Inside<CheckBox>(s).Count == 10 && Inside<TextBlock>(s).Any(t => t.Text.Contains("isn't installed")));
            Check("the size of the speech tools is shown", Inside<TextBlock>(s).Any(t => t.Text.EndsWith("on your drive")));
            foreach (CheckBox c in Inside<CheckBox>(s).Skip(6)) { c.IsChecked = c.IsChecked != true; c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
            List<ComboBox> boxes = Inside<ComboBox>(s);
            boxes[0].SelectedIndex = 1;
            boxes[1].SelectedIndex = 4;
            Check("choices are kept", !AppSettings.LookForUpdates && !AppSettings.ShowSound && AppSettings.ReopenLast && AppSettings.NewIsCrew && AppSettings.NewLineMs == 4000, File.ReadAllText(AppSettings.FileName));
            Inside<Button>(s).First(b => b.Content as string == "Check now").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("the update button leaves the window", s.Then == SettingsWindow.Next.Update && !s.IsVisible);

            // As if it were installed.
            string dir = Setup.Dir, start = Setup.StartMenuDir, desk = Setup.DesktopDir, key = Setup.UninstallKey, classes = Setup.ClassesKey;
            Setup.StartMenuDir = Path.Combine(outDir, "start"); Setup.DesktopDir = Path.Combine(outDir, "desk");
            Setup.UninstallKey = @"Software\YTColorSubtitles-Test"; Setup.ClassesKey = @"Software\YTColorSubtitles-Test-Classes";
            Setup.Dir = Path.GetDirectoryName(Setup.Self);
            Directory.CreateDirectory(Setup.StartMenuDir); Directory.CreateDirectory(Setup.DesktopDir);
            s = open();
            Shot("24-settings-installed", (FrameworkElement)s.Content);
            Check("subtitles are saved in the installation", AppSettings.SubtitleFolder == Path.Combine(Setup.Dir, "Subtitles") && Inside<TextBlock>(s).Any(t => t.Text == AppSettings.SubtitleFolder), AppSettings.SubtitleFolder);
            Func<string> folder = () => (string)typeof(MainWindow).GetMethod("SaveFolder", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(w, null);
            FieldInfo path = typeof(MainWindow).GetField("_path", BindingFlags.NonPublic | BindingFlags.Instance);
            object openFile = path.GetValue(w);
            path.SetValue(w, null);
            Check("a new file starts there, and the folder is made", folder() == Path.Combine(Setup.Dir, "Subtitles") && Directory.Exists(folder()), folder());
            path.SetValue(w, Path.Combine(outDir, "test.ass"));
            Check("a file that is open stays in its own folder", folder() == outDir, folder());
            path.SetValue(w, null);
            AppSettings.SubtitleFolder = Path.Combine(outDir, "elsewhere");
            Check("another folder can be chosen", folder() == Path.Combine(outDir, "elsewhere") && AppSettings.Get("folder", "") != "");
            AppSettings.SubtitleFolder = @"Q:\gone";
            Check("a folder that is gone is no problem", folder() == Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), folder());
            AppSettings.SubtitleFolder = Path.Combine(Setup.Dir, "Subtitles");
            Check("the normal folder follows the app", AppSettings.Get("folder", "x") == "");
            path.SetValue(w, openFile);
            Directory.Delete(Path.Combine(Setup.Dir, "Subtitles")); Directory.Delete(Path.Combine(outDir, "elsewhere"));
            List<CheckBox> ticks = Inside<CheckBox>(s).Skip(6).ToList();
            Check("the installed app has its switches", ticks.Count == 8 && Inside<Button>(s).Any(b => b.Content as string == "Move") && Inside<Button>(s).Any(b => b.Content as string == "Uninstall"));
            foreach (CheckBox c in ticks.Take(3)) { c.IsChecked = true; c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
            Check("shortcuts and Open with can be switched on", Setup.HasShortcut(Setup.DesktopDir) && Setup.HasShortcut(Setup.StartMenuDir) && Setup.HasOpenWith);
            foreach (CheckBox c in ticks.Take(3)) { c.IsChecked = false; c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
            Check("and off", !Setup.HasShortcut(Setup.DesktopDir) && !Setup.HasShortcut(Setup.StartMenuDir) && !Setup.HasOpenWith);
            CheckBox link = ticks.Single(c => ((string)c.Content).Contains("extension in your browser"));
            Check("the extension isn't allowed by itself", link.IsChecked == false && !BrowserLink.IsOn);
            link.IsChecked = true; link.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("the extension can be allowed here", BrowserLink.IsOn && File.Exists(Path.Combine(BrowserLink.Folder, "chrome.json")));
            link.IsChecked = false; link.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("and stopped again", !BrowserLink.IsOn && !File.Exists(Path.Combine(BrowserLink.Folder, "chrome.json")));
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(BrowserLink.KeyRoot.TrimEnd('\\'), false);
            Directory.Delete(BrowserLink.Folder, true);
            s.Close();
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(Setup.ClassesKey, false);
            Setup.Dir = dir; Setup.StartMenuDir = start; Setup.DesktopDir = desk; Setup.UninstallKey = key; Setup.ClassesKey = classes;

            // The choices do something.
            string before = Doc.ToAss();
            C<ListView>("List").SelectedIndex = 0;
            Call("AddLine", 20000.0);
            Check("a new line has the chosen length", Line.Duration == 4000, Line.Duration.ToString());
            w.Undo();
            Check("back to the old file", Doc.ToAss() == before);
            SubDoc fresh = (SubDoc)typeof(MainWindow).GetMethod("NewDoc", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
            Check("new files start with the chosen look", fresh.Lines.Count == 1 && fresh.Lines[0].Style == "Crew green" && Util.StripTags(fresh.Lines[0].Text) == "Write your subtitle here");
            AppSettings.NewIsCrew = false; AppSettings.NewLineMs = 2000; AppSettings.LookForUpdates = AppSettings.ShowSound = true; AppSettings.ReopenLast = false;
        }

        static T Part<T>(SpeechWindow s, string field) where T : class { return (T)typeof(SpeechWindow).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(s); }

        static SpeechWindow OpenSpeech(string media, List<SpokenSegment> match)
        {
            SpeechWindow s = new SpeechWindow(media, match, true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
            s.Show();
            Part<ComboBox>(s, "_engine").SelectedIndex = 0;
            Part<ComboBox>(s, "_model").SelectedIndex = 1;
            Part<ComboBox>(s, "_language").SelectedIndex = 0;
            Part<ComboBox>(s, "_length").SelectedIndex = 0;
            SetDash(s, false);
            SetKaraoke(s, true);
            Part<ComboBox>(s, "_effect").SelectedIndex = (int)KaraokeMode.CurrentWord - 1;
            Wait(300);
            return s;
        }

        static void SetDashOff(SubLine l) { typeof(MainWindow).GetMethod("SetDash", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { l, false }); }

        static void SetDash(SpeechWindow s, bool on)
        {
            Part<CheckBox>(s, "_dash").IsChecked = on;
            Part<CheckBox>(s, "_dash").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        static void SetKaraoke(SpeechWindow s, bool on)
        {
            Part<CheckBox>(s, "_karaoke").IsChecked = on;
            Part<CheckBox>(s, "_karaoke").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        static void Press(SpeechWindow s, string button) { Part<Button>(s, button).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        static void Finish(SpeechWindow s) { for (int i = 0; i < 900 && s.IsVisible; i++) Wait(100); }

        /// <summary>Speech to text from the window to the YouTube file, with the real engines.</summary>
        static void Speech(string video)
        {
            string old = Doc.ToAss();
            w.LoadVideo(video);
            for (int i = 0; i < 50 && !(bool)Field("_hasVideo"); i++) Wait(100);
            Check("the button remembers the loaded video", (string)Field("_mediaPath") == video);

            List<SpokenSegment> some = new List<SpokenSegment> { new SpokenSegment { Start = 0, End = 1000, Text = "x" } };
            SpeechWindow s = OpenSpeech(video, some);
            Button start = Part<Button>(s, "_start");
            Check("speech window is ready to start", start.IsEnabled && (string)start.Content == "Start", start.Content + " / " + Part<TextBlock>(s, "_needs").Text);
            Shot("10-speech", (FrameworkElement)s.Content);
            Part<ComboBox>(s, "_model").SelectedIndex = 3;
            Part<ComboBox>(s, "_language").SelectedIndex = SpeechTools.Languages.ToList().FindIndex(l => l.StartsWith("no")) + 1;
            Check("big downloads are announced", (string)start.Content == "Download and start" && (SpeechTools.AllModels[3].IsHere || Part<TextBlock>(s, "_needs").Text.Contains("3.1 GB")) && Part<TextBlock>(s, "_needs").Text.Contains("Norwegian (3.9 GB)"), Part<TextBlock>(s, "_needs").Text);
            Shot("11-speech-download", (FrameworkElement)s.Content);
            Part<ComboBox>(s, "_engine").SelectedIndex = 2;
            Part<ComboBox>(s, "_language").SelectedIndex = 0;
            Check("Const-me alone asks for the language", !start.IsEnabled);
            s.Close();

            NoKaraoke(video, some);

            // Closing the window in the middle stops the work and changes nothing.
            s = OpenSpeech(video, some);
            Press(s, "_start");
            Wait(1500);
            s.Close();
            Finish(s);
            Check("closing the window stops the work", !s.IsVisible && s.Result == null && Doc.ToAss() == old);

            s = OpenSpeech(video, some);
            Press(s, "_start");
            Wait(4000);
            Shot("12-speech-running", (FrameworkElement)s.Content);
            Finish(s);
            Check("speech to text finishes", s.Result != null, Part<TextBlock>(s, "_status").Text);
            w.ApplySpeech(s.Result, s.Options, new List<SubLine>());
            Check("lines appear with word times and the chosen effect", Doc.Lines.Count == 15 && Doc.Lines.All(l => { RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration); return !r.Advanced && r.Words != null && r.Karaoke == KaraokeMode.CurrentWord; }), Doc.Lines.Count.ToString());
            string spoken = Doc.ToAss();
            Console.WriteLine("status: " + C<TextBlock>("StatusText").Text);
            Shot("13-speech-result");
            w.Undo();
            Check("one undo brings the old lines back", Doc.ToAss() == old);
            w.Redo();
            Check("redo brings the speech back", Doc.ToAss() == spoken);

            // Every effect, picked in the window, seen on the video.
            SubLine first = Doc.Lines.First(l => l.Text.Contains("listen"));
            string words = Show(first);
            for (int i = 0; i < Ui.WordEffects.Length; i++)
            {
                C<ListView>("List").SelectAll();
                C<ComboBox>("KaraokeBox").SelectedIndex = i;
                Check(Ui.WordEffects[i] + ": word times stay", Doc.Lines.All(l => RichLine.Parse(l.Text, l.StyleObject, l.Duration).Karaoke == (KaraokeMode)i) && Show(first) == words, first.Text);
                Check(Ui.WordEffects[i] + ": color button " + (i > 1 ? "on" : "off"), C<Button>("UnsungBtn").IsEnabled == (i > 1));
                C<ListView>("List").SelectedItem = first;
                w.Seek(9500);
                Wait(600);
                Shot("20-effect-" + i, (FrameworkElement)C<FrameworkElement>("Preview").Parent);
            }

            // Editing keeps the words on the voice.
            C<ComboBox>("KaraokeBox").SelectedIndex = (int)KaraokeMode.BoxWord;
            Func<SubLine, int, double> said = (l, i) => l.Start + RichLine.Parse(l.Text, l.StyleObject, l.Duration).Words[i].Start * 10.0;
            double before = said(first, 2);
            Call("SetTimes", first, first.Start + 100, first.End, null);
            Check("a later start keeps the words on the voice", Math.Abs(said(first, 2) - before) <= 10, before + " -> " + said(first, 2));
            before = said(first, 2);
            Call("SetTimes", first, first.Start + 500, first.End + 500, null);
            Check("moving the whole line moves its words", Math.Abs(said(first, 2) - before - 500) <= 10, before + " -> " + said(first, 2));
            w.Undo();
            C<ListView>("List").SelectedItem = first = Doc.Lines.First(l => l.Text.Contains("listen"));
            List<WordTime> timesBefore = RichLine.Parse(first.Text, first.StyleObject, first.Duration).Words;
            Type(Util.StripTags(first.Text).Replace("listen", "Listen"));
            Check("fixing a word keeps the times", RichLine.Parse(first.Text, first.StyleObject, first.Duration).Words.SequenceEqual(timesBefore), first.Text);

            string ytt = Path.Combine(outDir, "speech.ytt"), ass = Path.Combine(outDir, "speech.ass");
            Check("export works", w.ExportTo(ytt) && File.ReadAllText(ytt).Contains("Listen"));
            typeof(MainWindow).GetField("_path", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, ass);
            Call("SaveAss"); // otherwise opening it again asks about unsaved changes and waits
            string text = Doc.ToAss();
            w.OpenAny(ass);
            Check("the saved file opens the same", Doc.ToAss() == text);

            // Lines somebody typed by hand, timed to the voice.
            Doc.Lines.Clear();
            SubLine a = Doc.Add(0, 3000, "Default", "Hello everyone and welcome back to my channel"), b = Doc.Add(3200, 6600, "Yellow", "Today we are going to {\\i1}make{\\i0} some colorful subtitles");
            List<SubLine> own = new List<SubLine> { a, b };
            s = OpenSpeech(video, own.Select(l => new SpokenSegment { Start = l.Start, End = l.End, Text = Util.StripTags(l.Text) }).ToList());
            Part<ComboBox>(s, "_task").SelectedIndex = 1;
            Shot("14-speech-match", (FrameworkElement)s.Content);
            Press(s, "_start");
            Finish(s);
            Check("timing my own lines finishes", s.Result != null, Part<TextBlock>(s, "_status").Text);
            w.ApplySpeech(s.Result, s.Options, own);
            Check("own lines keep their text, looks and times", Util.StripTags(b.Text).Trim() == "Today we are going to make some colorful subtitles" && b.Text.Contains("\\i1") && b.Start == 3200 && b.End == 6600, b.Text);
            Check("own lines got real word times", own.All(l => RichLine.Parse(l.Text, l.StyleObject, l.Duration).Words != null) && Math.Abs(said(a, 4) - 1520) < 150, said(a, 4).ToString());
            Console.WriteLine("status: " + C<TextBlock>("StatusText").Text);
            Crew(Path.Combine(Path.GetDirectoryName(video), "sky.mp4"), video, some);
        }

        static ButtonBase CrewDot(int i) { return ((Panel)C<FrameworkElement>(i < 7 ? "CrewDots" : "CrewMore")).Children.OfType<Button>().ElementAt(i % 7); }

        /// <summary>The "Color Crew" preset, used the way somebody would.</summary>
        static void Crew(string plain, string speech, List<SpokenSegment> some)
        {
            FreshColors();
            w.LoadVideo(plain);
            for (int i = 0; i < 50 && !(bool)Field("_hasVideo"); i++) Wait(100);
            Wait(300);
            Doc.Lines.Clear();
            // The same moment as at 33:21 in the video the preset comes from: red has one word to go, blue is done.
            SubLine red = Doc.Add(0, 3000, "Default", "{\\ytwords(0 50 0 60 60 60)}Okay, okay, okay."), blue = Doc.Add(300, 3000, "Default", "{\\ytwords(0 20 0 20 0 20 0 20 0 10 0 10)}I'll give you some of it.");
            string before = Doc.ToAss();
            Call("Commit", new object[] { null });
            C<ListView>("List").SelectedItem = red;
            CrewDot(5).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            C<ListView>("List").SelectedItem = blue;
            CrewDot(1).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("one click per person", red.Style == "Crew red" && blue.Style == "Crew blue" && (string)C<ComboBox>("KaraokeBox").SelectedItem == "Karaoke fill", red.Text);
            Check("real word times are kept", Show(red) == "0-50 50-110 170-230", Show(red));
            w.Seek(1500);
            Wait(500);
            Shot("30-dream", (FrameworkElement)C<FrameworkElement>("Preview").Parent);
            Shot("31-dream-window");
            C<ListView>("List").SelectedItem = red;
            C<ComboBox>("StyleBox").SelectedIndex = Doc.Styles.FindIndex(s => s.Name == "Crew blue");
            RichLine r = RichLine.Parse(red.Text, red.StyleObject, red.Duration);
            Check("the style box works like the dots", red.Style == "Crew blue" && r.Unsung == Color.FromRgb(0x40, 0x7A, 0x9A) && Math.Abs(r.PosY.Value - RichLine.Parse(blue.Text, blue.StyleObject, blue.Duration).PosY.Value) > 50, red.Text + " / " + blue.Text);
            w.Undo();
            red = Doc.Lines[0];
            Check("undo takes back one click", red.Style == "Crew red");
            C<ListView>("List").SelectedItem = red;
            Click("GrowCheck"); Click("ShakeCheck");
            Check("shouting", red.Text.Contains("\\t(0,450,\\fs") && red.Text.Contains("\\ytshake") && !RichLine.Parse(red.Text, red.StyleObject, red.Duration).Advanced, red.Text);
            w.Seek(1500);
            Wait(500);
            Shot("32-dream-shout", (FrameworkElement)C<FrameworkElement>("Preview").Parent);

            Call("AddLine", 5000.0);
            Check("a new line goes on in the same look", Line.Style == "Crew red" && !RichLine.Parse(Line.Text, Line.StyleObject, Line.Duration).Advanced, Line.Text);
            Type("Something new");
            Check("and gets its words lit up", Regex.Matches(Line.Text, @"\\k\d+").Count == 2 && Line.Text.Contains("\\an5\\pos("), Line.Text);

            C<ListView>("List").SelectAll();
            C<ComboBox>("KaraokeBox").SelectedIndex = 0;
            CrewDot(0).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("the preset works without karaoke", Doc.Lines.All(l => l.Style == "Crew green" && !l.Text.Contains("\\k")));
            C<ComboBox>("KaraokeBox").SelectedIndex = 2;
            Check("karaoke switched on again gets the dark color", Doc.Lines.All(l => RichLine.Parse(l.Text, l.StyleObject, l.Duration).Unsung == Color.FromRgb(0x54, 0x8C, 0x1C)));

            // From speech.
            C<ListView>("List").SelectedIndex = 0;
            C<ComboBox>("StyleBox").SelectedIndex = 0;
            w.LoadVideo(speech);
            for (int i = 0; i < 50 && !(bool)Field("_hasVideo"); i++) Wait(100);
            SpeechWindow s2 = OpenSpeech(speech, some);
            SetKaraoke(s2, false);
            Part<ComboBox>(s2, "_look").SelectedIndex = 1;
            Check("choosing the look switches its karaoke on", Part<CheckBox>(s2, "_karaoke").IsChecked == true && (string)Part<ComboBox>(s2, "_effect").SelectedItem == "Karaoke fill" && Part<ComboBox>(s2, "_length").SelectedIndex == 0);
            Wait(200);
            Shot("33-dream-speech", (FrameworkElement)s2.Content);
            Press(s2, "_start");
            Finish(s2);
            Check("speech with the look finishes", s2.Result != null, Part<TextBlock>(s2, "_status").Text);
            w.ApplySpeech(s2.Result, s2.Options, new List<SubLine>());
            Check("one voice is heard as one person", s2.Result.People == 1, s2.Result.People + " people");
            Check("all lines have the look and real times", Doc.Lines.Count > 8 && Doc.Lines.All(l => l.Style == "Crew green" && RichLine.Parse(l.Text, l.StyleObject, l.Duration).Words != null && RichLine.Parse(l.Text, l.StyleObject, l.Duration).PosY > 640));
            Check("no lines on top of each other", Doc.Lines.Zip(Doc.Lines.Skip(1), (x, y) => x.End <= y.Start).All(x => x));
            Console.WriteLine("status: " + C<TextBlock>("StatusText").Text);
            // Give some lines to other people, like a user would. The app only heard one person, so this is not about everything they say.
            Check("everything belongs to one person", C<TextBlock>("ColorAllText").Text == "All of " + Line.Actor, C<TextBlock>("ColorAllText").Text);
            C<ToggleButton>("ColorAllBtn").IsChecked = false;
            C<ToggleButton>("ColorAllBtn").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            foreach (int[] p in new[] { new[] { 2, 1 }, new[] { 3, 5 }, new[] { 4, 5 }, new[] { 5, 3 }, new[] { 6, 6 }, new[] { 7, 4 }, new[] { 8, 2 } })
            {
                C<ListView>("List").SelectedIndex = p[0];
                CrewDot(p[1]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            C<ListView>("List").SelectedIndex = 3;
            w.Seek(3900);
            Wait(500);
            Shot("34-dream-result");
            string ytt = Path.Combine(outDir, "dream.ytt");
            Check("export works with the look", w.ExportTo(ytt) && File.ReadAllText(ytt).Contains("#548C1C"));
            FreshColors();
            w.Width = w.MinWidth;
            Call("ShowUpdate", new UpdateInfo { Version = new Version(1, 10, 10) });
            Wait(400);
            Shot("35-narrow");
            FrameworkElement format = C<FrameworkElement>("FormatBox"), update = C<FrameworkElement>("UpdateBtn");
            Check("the toolbar fits in the smallest window", format.TransformToAncestor(w).Transform(new Point(format.ActualWidth, 0)).X < update.TransformToAncestor(w).Transform(new Point(0, 0)).X);
            w.Width = 1320;
            People(Path.Combine(Path.GetDirectoryName(speech), "people.wav"), some);
        }

        /// <summary>How many lines have the color of the person who really talks there. people.json says who that is.</summary>
        static double RightPeople(string truth, out int colors)
        {
            var turns = System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(truth), "\"start\": ([\\d.]+), \"end\": ([\\d.]+), \"who\": \"(\\w+)\"").Cast<Match>()
                .Select(m => new { Start = double.Parse(m.Groups[1].Value, Util.Inv) * 1000, End = double.Parse(m.Groups[2].Value, Util.Inv) * 1000, Who = m.Groups[3].Value }).ToList();
            List<KeyValuePair<string, string>> pairs = new List<KeyValuePair<string, string>>();
            foreach (SubLine l in Doc.Lines)
            {
                RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                List<WordTime> t = r.Timing(l.Duration);
                double middle = l.Start + (t[0].Start + t[t.Count - 1].End) * 5.0;
                pairs.Add(new KeyValuePair<string, string>(l.Style, turns.OrderBy(x => middle >= x.Start && middle <= x.End ? 0 : Math.Min(Math.Abs(x.Start - middle), Math.Abs(x.End - middle))).First().Who));
            }
            colors = pairs.Select(p => p.Key).Distinct().Count();
            // Every color stands for the person it is used for most.
            return pairs.GroupBy(p => p.Key).Sum(g => g.GroupBy(p => p.Value).Max(x => x.Count())) / (double)pairs.Count;
        }

        static void People(string sound, List<SpokenSegment> some)
        {
            string truth = Path.ChangeExtension(sound, ".json");
            w.LoadVideo(sound);
            for (int i = 0; i < 50 && !(bool)Field("_hasVideo"); i++) Wait(100);
            SpeechWindow s = OpenSpeech(sound, some);
            SetKaraoke(s, false);
            CheckBox people = Part<CheckBox>(s, "_people");
            Part<ComboBox>(s, "_look").SelectedIndex = 0;
            Check("people are off without the look", people.IsChecked == false && !Part<ComboBox>(s, "_count").IsVisible);
            people.IsChecked = true;
            people.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("people bring the look, but no karaoke by themselves", Part<ComboBox>(s, "_look").SelectedIndex == 1 && Part<CheckBox>(s, "_karaoke").IsChecked == false && Part<ComboBox>(s, "_count").IsVisible);
            if (!SpeechTools.HasVoices) Check("the voice model is announced", Part<TextBlock>(s, "_needs").Text.Contains("the voice model (27 MB)"), Part<TextBlock>(s, "_needs").Text);
            Part<ComboBox>(s, "_look").SelectedIndex = 0;
            Part<ComboBox>(s, "_look").SelectedIndex = 1;
            Check("the look brings people and karaoke", people.IsChecked == true && Part<CheckBox>(s, "_karaoke").IsChecked == true);
            Wait(200);
            Shot("40-people", (FrameworkElement)s.Content);
            s.MaxHeight = 460;
            Wait(200);
            Shot("43-small-screen", (FrameworkElement)s.Content);
            Check("the start button stays in sight on a small screen", s.ActualHeight <= 460 && Part<Button>(s, "_start").TransformToAncestor(s).Transform(new Point(0, Part<Button>(s, "_start").ActualHeight)).Y < 460);
            s.MaxHeight = 2000;
            Press(s, "_start");
            Finish(s);
            Check("speech with people finishes", s.Result != null && SpeechTools.HasVoices, Part<TextBlock>(s, "_status").Text);
            w.ApplySpeech(s.Result, s.Options, new List<SubLine>());
            Console.WriteLine("status: " + C<TextBlock>("StatusText").Text);
            int colors;
            double right = RightPeople(truth, out colors);
            Console.WriteLine("people: " + colors + " colors on " + Doc.Lines.Count + " lines, " + (right * 100).ToString("0") + "% right");
            Check("three people are found", colors == 3, colors.ToString());
            Check("nearly all lines have the right person", right > 0.9, right.ToString("0.00"));
            Check("nobody covers anybody", Doc.Lines.All(a => Doc.Lines.All(b => a == b || a.End <= b.Start || b.End <= a.Start || Math.Abs(RichLine.Parse(a.Text, a.StyleObject, 1).PosY.Value - RichLine.Parse(b.Text, b.StyleObject, 1).PosY.Value) > 50)));
            Check("people can be on screen together", Doc.Lines.Zip(Doc.Lines.Skip(1), (a, b) => a.End > b.Start).Any(x => x));
            SubLine show = Doc.Lines.Zip(Doc.Lines.Skip(1), (a, b) => new { a, b }).Where(x => x.a.End > x.b.Start + 700 && x.a.Style != x.b.Style && x.b.Text.Length > 60).Select(x => x.b).FirstOrDefault() ?? Doc.Lines[1];
            C<ListView>("List").SelectedItem = show;
            w.Seek(show.Start + 500);
            Wait(500);
            Shot("41-people-result");

            // Swapping two people.
            string mine = show.Style, other = Doc.Lines.First(l => l.Style != mine).Style;
            int m1 = Doc.Lines.Count(l => l.Style == mine), o1 = Doc.Lines.Count(l => l.Style == other);
            Call("SwapPeople", CrewPreset.People.First(p => p.StyleName == other));
            Check("two people can be swapped", show.Style == other && Doc.Lines.Count(l => l.Style == mine) == o1 && Doc.Lines.Count(l => l.Style == other) == m1);
            Console.WriteLine("status: " + C<TextBlock>("StatusText").Text);
            Call("SwapPeople", CrewPreset.People[6]);
            Check("or somebody gets a new color", show.Style == "Crew gold" && Doc.Lines.Count(l => l.Style == "Crew gold") == m1);

            // The dash button knows from the colors where another person starts.
            C<ListView>("List").SelectAll();
            string noDash = Doc.ToAss();
            Click("DashBtn");
            Console.WriteLine("status: " + C<TextBlock>("StatusText").Text);
            Func<SubLine, bool> dashed = l => RichLine.HasDash(Util.StripTags(l.Text));
            Check("dashes where the color changes", dashed(Doc.Lines[0]) && Doc.Lines.Skip(1).Select((l, i) => dashed(l) == (l.Style != Doc.Lines[i].Style)).All(x => x) && Doc.Lines.Count(dashed) < Doc.Lines.Count, dashed(Doc.Lines[0]) + " " + string.Join(" | ", Doc.Lines.Skip(1).Select((l, i) => new { l, i }).Where(q => dashed(q.l) != (q.l.Style != Doc.Lines[q.i].Style)).Take(4).Select(q => q.l.Start + " " + q.l.Style + " " + q.l.Text + " after " + Doc.Lines[q.i].Start + " " + Doc.Lines[q.i].Style)));
            C<ListView>("List").SelectedIndex = 6;
            w.Seek(Line.Start + 500);
            Wait(400);
            Shot("44-dashes-colors");
            C<ListView>("List").SelectAll();
            Click("DashBtn");
            string[] one1 = Doc.ToAss().Split('\n'), two2 = noDash.Split('\n');
            Check("a second click takes them away", Doc.ToAss() == noDash, string.Join(" / ", one1.Zip(two2, (x, y) => x == y ? null : x.Trim() + " WAS " + y.Trim()).Where(x => x != null).Take(3)));

            // Dashes from the voices alone, in normal subtitles.
            s = OpenSpeech(sound, some);
            SetKaraoke(s, false);
            Part<ComboBox>(s, "_look").SelectedIndex = 0;
            Check("no people, no question about them", !Part<ComboBox>(s, "_count").IsVisible);
            SetDash(s, true);
            Check("dashes need to know the people too", Part<ComboBox>(s, "_count").IsVisible && Part<CheckBox>(s, "_people").IsChecked == false && Part<ComboBox>(s, "_look").SelectedIndex == 0);
            Part<ComboBox>(s, "_length").SelectedIndex = 1;
            Wait(200);
            Shot("45-dash-window", (FrameworkElement)s.Content);
            C<ListView>("List").SelectedIndex = 0;
            C<ComboBox>("StyleBox").SelectedIndex = 0;
            Press(s, "_start");
            Finish(s);
            Check("speech with dashes finishes", s.Result != null && s.Result.People == 3, Part<TextBlock>(s, "_status").Text);
            w.ApplySpeech(s.Result, s.Options, new List<SubLine>());
            Console.WriteLine("status: " + C<TextBlock>("StatusText").Text);
            foreach (SubLine l in Doc.Lines.Take(9)) Console.WriteLine("    " + l.StartText + "  " + Util.StripTags(l.Text));
            Check("normal subtitles, one at a time", Doc.Lines.All(l => l.Style == "Default" && !l.Text.Contains("\\pos")) && Doc.Lines.Zip(Doc.Lines.Skip(1), (a, b) => a.End <= b.Start).All(x => x), Doc.Lines[0].Style + " " + Doc.Lines[0].Text);
            // Compared with who is really talking.
            var real = Regex.Matches(File.ReadAllText(truth), "\"start\": ([\\d.]+), \"end\": ([\\d.]+), \"who\": \"(\\w+)\"").Cast<Match>().Select(m => new { Start = double.Parse(m.Groups[1].Value, Util.Inv) * 1000, End = double.Parse(m.Groups[2].Value, Util.Inv) * 1000, Who = m.Groups[3].Value }).ToList();
            Func<SubLine, string> talks = l => { double at = (l.Start + l.End) / 2.0; return real.OrderBy(x => at >= x.Start && at <= x.End ? 0 : Math.Min(Math.Abs(x.Start - at), Math.Abs(x.End - at))).First().Who; };
            int good = Doc.Lines.Skip(1).Where((l, i) => dashed(l) == (talks(l) != talks(Doc.Lines[i]))).Count();
            Console.WriteLine("dashes: " + Doc.Lines.Count(dashed) + " on " + Doc.Lines.Count + " subtitles, " + (good * 100 / (Doc.Lines.Count - 1)) + "% right");
            Check("dashes are where another person really starts", good > (Doc.Lines.Count - 1) * 0.88, good + " of " + (Doc.Lines.Count - 1));
            C<ListView>("List").SelectedIndex = 1;
            w.Seek(Line.Start + 500);
            Wait(400);
            Shot("46-dash-result");

            // The button on its own: without known people, every selected subtitle gets one.
            string talk = Doc.ToAss();
            foreach (SubLine l in Doc.Lines) l.Text = "Line " + l.Index;
            Call("Commit", new object[] { null });
            C<ListView>("List").SelectedIndex = 2;
            Click("DashBtn");
            Check("one click, one dash", Util.StripTags(Line.Text) == "- Line 3" && Doc.Lines.Count(dashed) == 1, Line.Text);
            Click("DashBtn");
            Check("and off", Util.StripTags(Line.Text) == "Line 3", Line.Text);
            C<ListView>("List").SelectAll();
            Click("DashBtn");
            Check("on all selected subtitles", Doc.Lines.All(dashed));
            for (int i = 0; i < 8 && Doc.ToAss() != talk; i++) w.Undo();
            foreach (SubLine l in Doc.Lines) SetDashOff(l);

            // Lines that are already there, without word times and without karaoke.
            foreach (SubLine l in Doc.Lines.ToList()) { string text = Util.StripTags(l.Text); l.Style = "Default"; l.Text = text; }
            List<SubLine> own = Doc.Lines.ToList();
            s = OpenSpeech(sound, own.Select(l => new SpokenSegment { Start = l.Start, End = l.End, Text = l.Text }).ToList());
            SetKaraoke(s, false);
            Part<ComboBox>(s, "_task").SelectedIndex = 2;
            Check("nothing to do, nothing to start", Part<CheckBox>(s, "_people").IsVisible && (Part<CheckBox>(s, "_people").IsChecked == true || !Part<Button>(s, "_start").IsEnabled));
            Part<CheckBox>(s, "_people").IsChecked = true;
            Part<CheckBox>(s, "_people").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SetDash(s, true);
            Check("coloring shows only what it needs", Part<ComboBox>(s, "_count").IsVisible && !Part<ComboBox>(s, "_engine").IsVisible && !Part<ComboBox>(s, "_language").IsVisible);
            Part<ComboBox>(s, "_count").SelectedIndex = 2;
            Wait(200);
            Shot("42-paint", (FrameworkElement)s.Content);
            string before = string.Join("|", own.Select(l => l.Text + l.Start));
            Press(s, "_start");
            Finish(s);
            Check("coloring finishes", s.Result != null && s.Options.People == 3, Part<TextBlock>(s, "_status").Text);
            w.ApplySpeech(s.Result, s.Options, own);
            right = RightPeople(truth, out colors);
            Console.WriteLine("own lines: " + colors + " colors, " + (right * 100).ToString("0") + "% right. " + C<TextBlock>("StatusText").Text);
            Check("own lines get the right people", colors == 3 && right > 0.85, right.ToString("0.00"));
            Check("and dashes where the color changes", own.Count(dashed) > 10 && own.OrderBy(l => l.Start).Skip(1).Select((l, i) => dashed(l) == (l.Style != own.OrderBy(x => x.Start).ElementAt(i).Style)).All(x => x));
            Check("text and times stay, and no karaoke appears", string.Join("|", own.Select(l => Regex.Replace(Util.StripTags(l.Text), "^- ", "") + l.Start)) == before && own.All(l => !l.Text.Contains("\\k")));
        }

        /// <summary>Normal subtitles from speech, and karaoke added to them later.</summary>
        static void NoKaraoke(string video, List<SpokenSegment> some)
        {
            string old = Doc.ToAss(), settings = SpeechWindow.Settings;
            File.Delete(settings);
            SpeechWindow s = new SpeechWindow(video, some, true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
            s.Show();
            Wait(300);
            ComboBox length = Part<ComboBox>(s, "_length"), effect = Part<ComboBox>(s, "_effect");
            Check("karaoke is off at first, with normal lines", Part<CheckBox>(s, "_karaoke").IsChecked == false && !effect.IsVisible && length.SelectedIndex == 1);
            Shot("15-speech-plain", (FrameworkElement)s.Content);
            SetKaraoke(s, true);
            Check("karaoke on shows the effects and short lines", effect.IsVisible && length.SelectedIndex == 0 && (string)effect.SelectedItem == "Karaoke word", (string)effect.SelectedItem);
            Wait(200);
            Shot("16-speech-karaoke", (FrameworkElement)s.Content);
            length.SelectedIndex = 2;
            SetKaraoke(s, false);
            Check("a choice of long lines stays", length.SelectedIndex == 2);
            Part<ComboBox>(s, "_task").SelectedIndex = 1;
            Check("timing my own words always has an effect", effect.IsVisible && !Part<CheckBox>(s, "_karaoke").IsVisible);
            Part<ComboBox>(s, "_task").SelectedIndex = 0;
            length.SelectedIndex = 1;
            Part<ComboBox>(s, "_model").SelectedIndex = 1;
            Press(s, "_start");
            Finish(s);
            Check("speech without karaoke finishes", s.Result != null, Part<TextBlock>(s, "_status").Text);
            w.ApplySpeech(s.Result, s.Options, new List<SubLine>());
            Check("the lines are normal subtitles", Doc.Lines.Count > 4 && Doc.Lines.All(l => RichLine.Parse(l.Text, l.StyleObject, l.Duration).Karaoke == KaraokeMode.None && !l.Text.Contains("\\k") && !l.Text.Contains("\\ytword(")), Doc.Lines[0].Text);
            Check("the Words box says so", (string)C<ComboBox>("KaraokeBox").SelectedItem == "No karaoke");
            int late = 0;
            while (late < 5000 && !Shown().Contains("Hello everyone and welcome")) { Wait(20); late += 20; }
            Console.WriteLine("the video shows the new line after " + late + " ms: " + Shown());
            Check("the video shows the new line soon", late < 1500, late + " ms, shows: " + Shown());
            Shot("17-plain-result");
            foreach (SubLine l in Doc.Lines) Console.WriteLine("    " + l.StartText + "  " + Util.StripTags(l.Text));
            string ytt = Path.Combine(outDir, "plain.ytt");
            w.ExportTo(ytt);
            int captions = Regex.Matches(File.ReadAllText(ytt), "<p ").Count;
            Check("YouTube gets one still caption per line", captions == Doc.Lines.Count, captions + " for " + Doc.Lines.Count);

            // Changing your mind later needs no second run: the word times are still there.
            C<ListView>("List").SelectAll();
            C<ComboBox>("KaraokeBox").SelectedIndex = (int)KaraokeMode.CurrentWord;
            Check("karaoke can be added later with the real times", Doc.Lines.All(l => { RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration); return r.Karaoke == KaraokeMode.CurrentWord && r.Words != null; }));
            C<ComboBox>("KaraokeBox").SelectedIndex = 0;
            Check("and taken away again", Doc.Lines.All(l => RichLine.Parse(l.Text, l.StyleObject, l.Duration).Karaoke == KaraokeMode.None));

            s = new SpeechWindow(video, some, true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowActivated = false };
            Check("the choice is remembered", Part<CheckBox>(s, "_karaoke").IsChecked == false && Part<ComboBox>(s, "_length").SelectedIndex == 1);
            s.Close();
            for (int i = 0; i < 10 && Doc.ToAss() != old; i++) w.Undo();
            Check("undo goes back to the old lines", Doc.ToAss() == old);
        }

        static string Show(SubLine l)
        {
            List<WordTime> t = RichLine.Parse(l.Text, l.StyleObject, l.Duration).Words;
            return t == null ? "none" : string.Join(" ", t.Select(x => x.Start + "-" + x.End));
        }
    }
}
