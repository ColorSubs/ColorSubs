using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace YTColorSubtitles
{
    /// <summary>Work that wasn't saved yet, with everything that is needed to go on with it.</summary>
    public class SafetyCopy
    {
        /// <summary>The file it belongs to, or null when it was never saved.</summary>
        public string Path;
        public string Name, Key, Media, Text;
        public double At;
        public int Lines;
        /// <summary>When it was made, in UTC.</summary>
        public DateTime Time;
        internal string File;
    }

    /// <summary>
    /// Keeps a safety copy of the open file while it has changes that aren't saved. It goes away when they are saved or thrown away,
    /// so a copy that is still there at the next start comes from a crash or a power cut.
    /// Every window has its own copy, and holds a lock on it: a copy with a lock belongs to a window that is still open.
    /// </summary>
    public class Rescue
    {
        // Not a constant, so the tests have a folder of their own.
        public static string Folder = Path.Combine(SpeechTools.Root, "rescue");
        private readonly object _gate = new object();
        private readonly string _file = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".json");
        private FileStream _lock;
        private int _turn;
        private volatile string _kept;

        private static string LockOf(string file) { return Path.ChangeExtension(file, ".lock"); }

        /// <summary>True when this text is in the copy already.</summary>
        public bool Has(string text) { return _kept == text; }

        /// <summary>Writes the copy in the background, unless something newer comes first.</summary>
        public void KeepSoon(SafetyCopy c)
        {
            int turn = Interlocked.Increment(ref _turn);
            ThreadPool.QueueUserWorkItem(delegate { lock (_gate) if (turn == _turn) Write(c); });
        }

        /// <summary>Writes the copy right now. Returns false when that didn't work.</summary>
        public bool KeepNow(SafetyCopy c)
        {
            lock (_gate) { Interlocked.Increment(ref _turn); return Write(c); }
        }

        private bool Write(SafetyCopy c)
        {
            string part = _file + ".tmp";
            try
            {
                Directory.CreateDirectory(Folder);
                if (_lock == null) _lock = new FileStream(LockOf(_file), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                byte[] data = new UTF8Encoding(false).GetBytes(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(new Dictionary<string, object>
                {
                    { "path", c.Path }, { "name", c.Name }, { "key", c.Key }, { "media", c.Media }, { "at", c.At }, { "lines", c.Lines }, { "time", c.Time.Ticks }, { "text", c.Text }
                }));
                // The old copy stays until the new one is really on the disk.
                using (FileStream s = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None)) { s.Write(data, 0, data.Length); s.Flush(true); }
                if (System.IO.File.Exists(_file)) System.IO.File.Replace(part, _file, null);
                else System.IO.File.Move(part, _file);
                _kept = c.Text;
                return true;
            }
            // It tries again in a few seconds.
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>The work is saved, or nobody wants it anymore.</summary>
        public void Drop()
        {
            lock (_gate)
            {
                // Also stops a copy that is waiting to be written.
                Interlocked.Increment(ref _turn);
                if (_lock == null) return;
                Remove(_file);
                _kept = null;
                _lock.Dispose();
                _lock = null;
            }
        }

        /// <summary>Lets go of the copy without deleting it, so the next start finds it.</summary>
        public void Leave()
        {
            lock (_gate)
            {
                Interlocked.Increment(ref _turn);
                if (_lock != null) _lock.Dispose();
                _lock = null;
                _kept = null;
            }
        }

        private static void Remove(string file)
        {
            try { System.IO.File.Delete(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static void Delete(SafetyCopy c) { Remove(c.File); }

        /// <summary>The copies that no open window owns, the newest first.</summary>
        public static List<SafetyCopy> Find()
        {
            List<SafetyCopy> all = new List<SafetyCopy>();
            string[] files;
            try { files = Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.json") : new string[0]; }
            catch (IOException) { return all; }
            catch (UnauthorizedAccessException) { return all; }
            foreach (string f in files)
            {
                try
                {
                    // After a power cut the lock is still there, but nobody holds it.
                    if (System.IO.File.Exists(LockOf(f)))
                        using (new FileStream(LockOf(f), FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                    Dictionary<string, object> d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(System.IO.File.ReadAllText(f));
                    if (d == null || !(d["text"] is string)) continue;
                    all.Add(new SafetyCopy
                    {
                        File = f, Path = d["path"] as string, Name = d["name"] as string, Key = d["key"] as string, Media = d["media"] as string, Text = (string)d["text"],
                        At = Convert.ToDouble(d["at"], Util.Inv), Lines = Convert.ToInt32(d["lines"], Util.Inv), Time = new DateTime(Convert.ToInt64(d["time"], Util.Inv), DateTimeKind.Utc)
                    });
                }
                // In use by another window, or damaged.
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                catch (KeyNotFoundException) { }
                catch (FormatException) { }
            }
            return all.OrderByDescending(c => c.Time).ToList();
        }
    }

    public partial class MainWindow
    {
        private readonly Rescue _rescue = new Rescue();
        private readonly DispatcherTimer _keep = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        /// <summary>True when Windows is shutting down. There is no time for questions then.</summary>
        private bool _ending;

        private void WireRescue()
        {
            _keep.Tick += delegate { KeepCopy(false); };
            _keep.Start();
            // A PC that turns off while the question about saving is open doesn't lose anything either.
            Closing += delegate { KeepCopy(true); };
            Closed += delegate
            {
                _keep.Stop();
                if (_ending && _last != _saved) _rescue.Leave(); else _rescue.Drop();
            };
        }

        /// <summary>Makes a safety copy when there is something that isn't saved. Returns true when it is safe.</summary>
        public bool KeepCopy(bool now)
        {
            string text = _last;
            if (text == _saved) { _rescue.Drop(); return true; }
            // Somebody who deletes everything can still get back what was there before.
            if (_rescue.Has(text) || OnlySampleLine) return true;
            SafetyCopy c = new SafetyCopy { Path = _path, Name = DefaultName, Key = _fileKey, Media = _mediaPath ?? _link, At = _pos, Lines = _doc.Lines.Count, Time = DateTime.UtcNow, Text = text };
            if (now) return _rescue.KeepNow(c);
            _rescue.KeepSoon(c);
            return true;
        }

        /// <summary>Windows is shutting down: the work is kept, and the app asks about it at the next start.</summary>
        public void ShuttingDown() { _ending = KeepCopy(true); }

        /// <summary>Asks about work that was lost, when the app starts.</summary>
        public void AskRescue()
        {
            foreach (SafetyCopy c in Rescue.Find())
            {
                DateTime at = c.Time.ToLocalTime();
                string day = at.Date == DateTime.Today ? "today" : at.Date == DateTime.Today.AddDays(-1) ? "yesterday" : "on " + at.ToString("d MMMM", Util.Inv);
                int r = Dialog.Show(this, "Want your work back?", "The app was closed before \"" + c.Name + "\" was saved. There is a safety copy from " + day + " at " + at.ToString("HH:mm", Util.Inv)
                    + ", with " + c.Lines + (c.Lines == 1 ? " subtitle." : " subtitles."), "Get it back", "Throw it away", "Not now");
                if (r == 0) { TakeBack(c); return; }
                if (r != 1) return;
                Rescue.Delete(c);
            }
        }

        public void TakeBack(SafetyCopy c)
        {
            SubDoc d = SubDoc.ParseAss(c.Text);
            bool there = c.Path != null && Directory.Exists(Path.GetDirectoryName(c.Path));
            // The file was saved again after that. The copy must not take its place without asking.
            bool newer = there && File.Exists(c.Path) && File.GetLastWriteTimeUtc(c.Path) > c.Time;
            bool video = c.Media != null && (File.Exists(c.Media) || TubeLink.IdOf(c.Media) != null);
            if (there && !newer)
            {
                string key = c.Key ?? c.Path;
                if (video) VideoMemory.Set(key, c.Media, c.At);
                LoadDoc(d, c.Path, c.Name, key);
            }
            else
            {
                LoadDoc(d, null, c.Name + (newer ? " (safety copy)" : ""));
                if (video) { LoadVideo(c.Media); _resumeAt = c.At; }
            }
            // It still isn't saved.
            _saved = null;
            Refresh();
            // This window has its own copy now, so the old one can go.
            if (KeepCopy(true)) Rescue.Delete(c);
            Status("Your work is back. Press Save to keep it." + (newer ? " It is a new file, because the other one was saved after that." : ""));
        }
    }
}
