using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace YTColorSubtitles
{
    /// <summary>Subtitles that wait for the browser.</summary>
    public class Parcel
    {
        public string Id, Name, Language;
        /// <summary>"titles" for titles and descriptions. Nothing in it means subtitles.</summary>
        public string Kind = "";
        public long Size;
        public DateTime Time;
    }

    /// <summary>
    /// The way from the app to the ColorSubs extension in the browser. The app puts a file into a folder, and the extension takes it out of there.
    /// Browsers have a way for that: they start this program without a window and talk to it through its input and output. There is no server and no
    /// internet in it, and the browser only lets the extension in that is named here. The program only ever reads that one folder.
    /// </summary>
    public static class BrowserLink
    {
        public const string Name = "app.colorsubs.link";
        /// <summary>The names of the extension: Chrome and Edge make one out of its key, and Firefox has it in its manifest.</summary>
        public const string ChromeId = "hlelkbcoccmefdgkmhhkflellpkjkgfc", FirefoxId = "uploader@colorsubs.app";
        private const int PartSize = 480000;

        private static readonly string[] ChromeKeys = { @"Software\Google\Chrome\NativeMessagingHosts\", @"Software\Microsoft\Edge\NativeMessagingHosts\", @"Software\Chromium\NativeMessagingHosts\", @"Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\" };
        private const string FirefoxKey = @"Software\Mozilla\NativeMessagingHosts\";

        /// <summary>A copy with a test folder writes somewhere else, so no real browser notices anything and the real program keeps its place.</summary>
        public static string KeyRoot = Environment.GetEnvironmentVariable("YTCOLORSUBTITLES_HOME") == null ? "" : @"Software\ColorSubs tests\";

        public static string Folder = Path.Combine(SpeechTools.Root, "browser");
        private static string Waiting { get { return Path.Combine(Folder, "waiting"); } }
        private static string SeenFile { get { return Path.Combine(Folder, "extension.txt"); } }

        private static JavaScriptSerializer Json { get { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; } }

        // ---------------------------------------------------------------- What waits

        /// <summary>Puts a file down for the browser. The same subtitles in the same language replace the ones from before.</summary>
        public static string Put(string name, string language, string file) { return Put(name, language, "", to => File.Copy(file, to, true)); }

        /// <summary>Puts down the titles and descriptions of a video, all languages in one.</summary>
        public static string PutTitles(string name, string json) { return Put(name, "", "titles", to => File.WriteAllText(to, json, new UTF8Encoding(false))); }

        private static string Put(string name, string language, string kind, Action<string> write)
        {
            Directory.CreateDirectory(Waiting);
            foreach (Parcel old in List().Where(p => p.Name == name && p.Language == (language ?? "") && p.Kind == kind || p.Time < DateTime.UtcNow.AddDays(-7))) Drop(old.Id);
            string id = Guid.NewGuid().ToString("N");
            write(Path.Combine(Waiting, id + ".ytt"));
            // The note comes last, so nobody sees a file that is only half there.
            string note = Path.Combine(Waiting, id + ".json");
            File.WriteAllText(note + ".new", Json.Serialize(new Dictionary<string, object> { { "name", name }, { "language", language ?? "" }, { "kind", kind }, { "time", DateTime.UtcNow.ToString("o") } }), new UTF8Encoding(false));
            File.Move(note + ".new", note);
            return id;
        }

        public static List<Parcel> List()
        {
            List<Parcel> all = new List<Parcel>();
            if (!Directory.Exists(Waiting)) return all;
            foreach (string note in Directory.GetFiles(Waiting, "*.json"))
            {
                try
                {
                    Guid id;
                    string file = Path.ChangeExtension(note, ".ytt");
                    if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(note), "N", out id) || !File.Exists(file)) continue;
                    IDictionary<string, object> d = (IDictionary<string, object>)Json.DeserializeObject(File.ReadAllText(note, Encoding.UTF8));
                    all.Add(new Parcel { Kind = Word(d, "kind"), Id = id.ToString("N"), Name = (string)d["name"], Language = (string)d["language"], Size = new FileInfo(file).Length, Time = DateTime.Parse((string)d["time"], null, System.Globalization.DateTimeStyles.RoundtripKind) });
                }
                // A note that can't be read is no reason to lose the others.
                catch (Exception e) { if (!(e is IOException || e is ArgumentException || e is InvalidOperationException || e is KeyNotFoundException || e is InvalidCastException || e is FormatException || e is UnauthorizedAccessException)) throw; }
            }
            return all.OrderBy(p => p.Time).ToList();
        }

        public static void Drop(string id)
        {
            foreach (string end in new[] { ".json", ".ytt" })
                try { string f = Path.Combine(Waiting, id + end); if (File.Exists(f)) File.Delete(f); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }

        // ---------------------------------------------------------------- Talking to the extension

        /// <summary>True when a browser started this program for the extension, and not a person.</summary>
        public static bool IsCall(string[] args) { return args.Any(a => a.TrimEnd('/') == "chrome-extension://" + ChromeId || a == FirefoxId); }

        public static void Talk() { using (Stream i = Console.OpenStandardInput(), o = Console.OpenStandardOutput()) Talk(i, o, 600); }

        /// <summary>Every message has its length in front, in four bytes. It goes on until the browser closes its end.</summary>
        public static void Talk(Stream from, Stream to, int every)
        {
            object one = new object();
            bool over = false, watching = false, titles = false;
            string told = null;
            Action<Dictionary<string, object>> say = m =>
            {
                byte[] b = Encoding.UTF8.GetBytes(Json.Serialize(m));
                lock (one) { to.Write(BitConverter.GetBytes(b.Length), 0, 4); to.Write(b, 0, b.Length); to.Flush(); }
            };
            Action<bool> tell = always =>
            {
                List<Parcel> now = List().Where(p => p.Kind == "" || titles).ToList();
                string what = string.Join(" ", now.Select(p => p.Id));
                if (!always && what == told) return;
                told = what;
                say(new Dictionary<string, object> { { "files", now.Select(p => new Dictionary<string, object> { { "id", p.Id }, { "name", p.Name }, { "language", p.Language }, { "kind", p.Kind }, { "size", p.Size } }).ToArray() } });
            };
            Thread look = new Thread(() =>
            {
                while (!over)
                {
                    Thread.Sleep(every);
                    if (watching && !over) try { tell(false); } catch (IOException) { return; } catch (ObjectDisposedException) { return; }
                }
            }) { IsBackground = true };
            look.Start();
            try
            {
                while (true)
                {
                    byte[] head = Read(from, 4);
                    if (head == null) break;
                    int n = BitConverter.ToInt32(head, 0);
                    // The extension only sends short questions.
                    if (n <= 0 || n > 65536) break;
                    byte[] body = Read(from, n);
                    if (body == null) break;
                    IDictionary<string, object> m = null;
                    try { m = Json.DeserializeObject(Encoding.UTF8.GetString(body)) as IDictionary<string, object>; } catch (ArgumentException) { } catch (InvalidOperationException) { }
                    if (m == null) continue;
                    string act = Word(m, "do"), id = Word(m, "id");
                    if (act == "hello")
                    {
                        Seen(Word(m, "version"));
                        titles = TitlesFrom(Word(m, "version"));
                        say(new Dictionary<string, object> { { "app", "ColorSubs" }, { "version", Setup.Version.ToString(3) } });
                        tell(true);
                        watching = true;
                    }
                    else if (act == "read") Give(id, say);
                    // Only something that really waits here can be dropped, so no other file can ever be meant.
                    else if ((act == "done" || act == "drop") && List().Any(p => p.Id == id)) Drop(id);
                }
            }
            catch (IOException) { }
            over = true;
        }

        private static string Word(IDictionary<string, object> m, string key) { object v; return m.TryGetValue(key, out v) ? v as string ?? "" : ""; }

        private static byte[] Read(Stream s, int n)
        {
            byte[] b = new byte[n];
            int at = 0, got;
            while (at < n && (got = s.Read(b, at, n - at)) > 0) at += got;
            return at == n ? b : null;
        }

        /// <summary>A browser takes at most one megabyte at a time, so a file goes over in parts.</summary>
        private static void Give(string id, Action<Dictionary<string, object>> say)
        {
            Parcel p = List().FirstOrDefault(x => x.Id == id);
            byte[] all = null;
            if (p != null) try { all = File.ReadAllBytes(Path.Combine(Waiting, p.Id + ".ytt")); } catch (IOException) { }
            if (all == null) { say(new Dictionary<string, object> { { "gone", id } }); return; }
            int parts = Math.Max(1, (all.Length + PartSize - 1) / PartSize);
            for (int i = 0; i < parts; i++)
                say(new Dictionary<string, object> { { "id", id }, { "part", i }, { "parts", parts }, { "data", Convert.ToBase64String(all, i * PartSize, Math.Min(PartSize, all.Length - i * PartSize)) } });
        }

        private static void Seen(string version)
        {
            try { Directory.CreateDirectory(Folder); File.WriteAllText(SeenFile, version); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        private static bool TitlesFrom(string version) { Version v; return Version.TryParse(version, out v) && v >= new Version(1, 2, 0); }
        /// <summary>True when the extension that talked to this app last can put titles on YouTube.</summary>
        public static bool KnowsTitles { get { try { return Met && TitlesFrom(File.ReadAllText(SeenFile).Trim()); } catch (IOException) { return true; } catch (UnauthorizedAccessException) { return true; } } }
        /// <summary>True when the extension has talked to this app before.</summary>
        public static bool Met { get { return File.Exists(SeenFile); } }

        // ---------------------------------------------------------------- Telling the browsers where this program is

        public static bool IsOn { get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyRoot + FirefoxKey + Name)) return k != null; } }

        public static void Set(bool on)
        {
            string chrome = Path.Combine(Folder, "chrome.json"), firefox = Path.Combine(Folder, "firefox.json");
            if (on)
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(chrome, Manifest(Setup.Self, false), new UTF8Encoding(false));
                File.WriteAllText(firefox, Manifest(Setup.Self, true), new UTF8Encoding(false));
                foreach (string key in ChromeKeys) using (RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyRoot + key + Name)) k.SetValue("", chrome);
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyRoot + FirefoxKey + Name)) k.SetValue("", firefox);
            }
            else
            {
                foreach (string key in ChromeKeys.Concat(new[] { FirefoxKey })) Registry.CurrentUser.DeleteSubKeyTree(KeyRoot + key + Name, false);
                foreach (string f in new[] { chrome, firefox }) if (File.Exists(f)) File.Delete(f);
            }
        }

        public static string Manifest(string program, bool firefox)
        {
            Dictionary<string, object> m = new Dictionary<string, object> { { "name", Name }, { "description", "Gives your subtitles from ColorSubs to the ColorSubs extension" }, { "path", program }, { "type", "stdio" } };
            if (firefox) m["allowed_extensions"] = new[] { FirefoxId }; else m["allowed_origins"] = new[] { "chrome-extension://" + ChromeId + "/" };
            return Json.Serialize(m);
        }

        /// <summary>The app may have been moved to another folder since then.</summary>
        public static void Refresh()
        {
            try { if (IsOn && (!File.Exists(Path.Combine(Folder, "firefox.json")) || File.ReadAllText(Path.Combine(Folder, "firefox.json")) != Manifest(Setup.Self, true))) Set(true); }
            catch (IOException e) { Log.Write("Browser: " + e.Message); }
            catch (UnauthorizedAccessException e) { Log.Write("Browser: " + e.Message); }
        }
    }
}
