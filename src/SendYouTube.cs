using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace YTColorSubtitles
{
    // "Straight to YouTube": the subtitles go to the ColorSubs extension in the browser, and it puts them on the video.
    public partial class MainWindow
    {
        /// <summary>Opens a page in the browser. The tests only look at which one it would be.</summary>
        public static Action<string> Browse = page => { using (Process.Start(page)) { } };
        /// <summary>Opens a file in Firefox, wherever Windows has it.</summary>
        public static Action<string> InFirefox = file => { using (Process.Start(new ProcessStartInfo("firefox.exe", "\"" + file + "\"") { UseShellExecute = true })) { } };

        private void SendToYouTube() { if (AppSettings.Get("sendall", "0") == "1") SendMany(true); else Send(null); }

        /// <summary>Translates first, and then all languages go to YouTube together.</summary>
        private void SendMany(bool subtitles)
        {
            // Somebody who closes the window without a translation has changed their mind.
            TranslateAllWindow w = TranslateMany(true, subtitles);
            if (w.Ready.Count == 0) return;
            if (w.What.Subtitles) Send(w); else SendFiles(new List<Parcel>(), new List<string>(), "", w.Pages);
        }

        /// <param name="w">The translations that go along, or null.</param>
        private void Send(TranslateAllWindow w)
        {
            string note;
            if (CountUsable(out note) == 0) return;
            List<Parcel> all = new List<Parcel> { new Parcel { Name = DefaultName, Language = _doc.Language } };
            string file = Path.Combine(Path.GetTempPath(), "ColorSubs-" + Guid.NewGuid().ToString("N") + ".ytt");
            List<string> files = new List<string> { file };
            if (w != null) AddLanguages(w, all, files);
            try
            {
                if (!ExportTo(file)) return;
                SendFiles(all, files, note, w == null ? new Dictionary<string, VideoPage>() : w.Pages);
            }
            finally { try { File.Delete(file); } catch (IOException) { } }
        }

        /// <summary>The translations that are ready and have a file for YouTube.</summary>
        private void AddLanguages(TranslateAllWindow w, List<Parcel> all, List<string> files)
        {
            foreach (string l in w.Ready.ToList())
            {
                string f = Path.Combine(w.What.YouTubeFolder, w.What.FileOf(l) + ".ytt");
                if (!File.Exists(f)) continue;
                all.Add(new Parcel { Name = DefaultName, Language = l });
                files.Add(f);
            }
        }

        private void SendFiles(IList<Parcel> what, IList<string> files, string note, Dictionary<string, VideoPage> titles)
        {
            try
            {
                BrowserLink.Set(true);
                for (int i = 0; i < what.Count; i++) BrowserLink.Put(what[i].Name, what[i].Language, files[i]);
                if (titles.Count > 0) BrowserLink.PutTitles(DefaultName, VideoPage.ForBrowser(titles));
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)) throw;
                Dialog.Show(this, "That didn't work", ex.Message, "OK");
                return;
            }
            int many = Math.Max(what.Count, titles.Count);
            Status(many == 1 ? "Your subtitles wait for the browser" : many + " languages wait for the browser");
            if (!BrowserLink.Met && !ShowExtension()) return;
            // The old extension doesn't know what to do with titles.
            if (titles.Count > 0 && BrowserLink.Met && !BrowserLink.KnowsTitles && Dialog.Show(this, "Your extension needs its update", "The titles need the new version of the ColorSubs extension. You set it up the same way as the first time.", "Set up the extension", "Not now") == 0) ShowExtension();
            for (; ; )
            {
                int r = Dialog.Show(this, what.Count == 0 ? "Your titles are waiting in your browser" : "Your subtitles are waiting in your browser", "Open the Subtitles page of your video in YouTube Studio. The ColorSubs window there has them already." + note, "Open YouTube Studio", "Set up the extension", "Done");
                if (r == 0) Browse(StudioPage(TubeLink.IdOf(_link ?? "")));
                // Somebody with a new browser needs the extension once more.
                if (r != 1 || !ShowExtension()) return;
            }
        }

        public static string StudioPage(string video) { return "https://studio.youtube.com/" + (string.IsNullOrEmpty(video) ? "" : "video/" + video + "/translations"); }

        /// <summary>Somebody who doesn't have the extension yet gets it here. Returns false when they don't want to go on now.</summary>
        private bool ShowExtension()
        {
            int browser = Dialog.Show(this, "This needs the ColorSubs extension", "It is a small helper for your browser that puts your subtitles on YouTube. You only set it up once.\n\nWhich browser do you use?", "Firefox", "Chrome or Edge", "Not now");
            if (browser != 0 && browser != 1) return false;
            bool firefox = browser == 0;
            string ready;
            try { ready = firefox ? FirefoxExtension() : UnpackExtension(); }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)) throw;
                Dialog.Show(this, "That didn't work", ex.Message, "OK");
                return false;
            }
            string steps = firefox
                ? "1. Click the button. Firefox opens and asks if you want to add ColorSubs.\n2. Click Add.\n\nFirefox keeps it, so you only do this once."
                : "1. Type chrome://extensions or edge://extensions in the address bar.\n2. Switch on Developer mode.\n3. Click Load unpacked and choose the folder that opens now.";
            if (Dialog.Show(this, firefox ? "Put it into Firefox" : "Put it into Chrome or Edge", steps, firefox ? "Open Firefox" : "Show the folder", "Not now") != 0) return false;
            if (!firefox) { Browse(ready); return true; }
            try { InFirefox(ready); return true; }
            catch (System.ComponentModel.Win32Exception)
            {
                Dialog.Show(this, "Firefox isn't on this PC", "Get Firefox first, or take the extension for Chrome or Edge.", "OK");
                return false;
            }
        }

        /// <summary>The extension with Mozilla's signature. Firefox only keeps extensions that have one.</summary>
        public static string FirefoxExtension()
        {
            string file = Path.Combine(BrowserLink.Folder, "ColorSubs for Firefox.xpi");
            Directory.CreateDirectory(BrowserLink.Folder);
            using (Stream s = typeof(MainWindow).Assembly.GetManifestResourceStream("extension-firefox.xpi"))
            using (FileStream f = File.Create(file)) s.CopyTo(f);
            return file;
        }

        /// <summary>The extension is inside of this program. It goes into a folder, because Chrome and Edge want to read it from one.</summary>
        public static string UnpackExtension()
        {
            string to = Path.Combine(BrowserLink.Folder, "extension for Chrome and Edge");
            Directory.CreateDirectory(to);
            using (Stream s = typeof(MainWindow).Assembly.GetManifestResourceStream("extension-chrome.zip"))
            using (ZipArchive z = new ZipArchive(s))
                foreach (ZipArchiveEntry e in z.Entries.Where(x => x.Name.Length > 0))
                {
                    string f = Path.GetFullPath(Path.Combine(to, e.FullName));
                    if (!f.StartsWith(to + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(f));
                    e.ExtractToFile(f, true);
                }
            return to;
        }
    }
}
