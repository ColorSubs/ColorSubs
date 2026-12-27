using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace YTColorSubtitles
{
    /// <summary>
    /// What a PC needs before the app can listen: a Python of its own with WhisperX, and three files of Visual C++ that a fresh Windows doesn't have.
    /// Everything goes into the folder of the app. Nobody has to install anything, no admin is needed, and other programs never notice it.
    /// </summary>
    public static class NewPc
    {
        // uv gets Python and the packages (https://github.com/astral-sh/uv, Apache 2.0 or MIT).
        public const string UvUrl = "https://github.com/astral-sh/uv/releases/download/0.14.0/uv-x86_64-pc-windows-msvc.zip";
        public const long UvBytes = 15809813;
        public const string UvSha256 = "4599e5fcab7f4eb1c1524c2ead0a95f825971b5d32015cdc22477193b4b7e27f";
        public static readonly string Uv = Path.Combine(SpeechTools.Root, "tools", "uv-0.14.0.exe");
        public static readonly string Pythons = Path.Combine(SpeechTools.Root, "python");
        private static readonly string OwnCache = Path.Combine(SpeechTools.Root, "tools", "cache");
        // Not a constant: the tests take what is on the PC already.
        public static string Cache = OwnCache;
        public static bool KeepsCache { get { return !string.Equals(Cache, OwnCache, StringComparison.OrdinalIgnoreCase); } }

        /// <summary>The Python that everything was tested with.</summary>
        public const string PythonVersion = "3.12.16";
        /// <summary>How much there is to download, and how much room it needs while it is installed.</summary>
        public const long Download = 515000000, Room = 4500000000;
        public static string Name { get { return "WhisperX with its own Python (" + SpeechTools.Size(Download) + ")"; } }

        /// <summary>The settings for uv. It must not look at a Python or a setting of somebody else.</summary>
        internal static Dictionary<string, string> Settings()
        {
            return new Dictionary<string, string>
            {
                { "UV_PYTHON_INSTALL_DIR", Pythons }, { "UV_CACHE_DIR", Cache }, { "UV_PYTHON_PREFERENCE", "only-managed" }, { "UV_PYTHON_DOWNLOADS", "automatic" },
                { "UV_PYTHON_INSTALL_BIN", "0" }, { "UV_PYTHON_INSTALL_REGISTRY", "0" }, { "UV_NO_CONFIG", "1" }, { "UV_NO_PROGRESS", "1" },
                // On the same drive the files don't have to be there twice.
                { "UV_LINK_MODE", KeepsCache ? "copy" : "hardlink" }, { "VIRTUAL_ENV", "" }, { "PYTHONHOME", "" }, { "PYTHONPATH", "" }
            };
        }

        /// <summary>The folder of the Python that really runs, from the small file that every venv has.</summary>
        public static string HomeOf(string venv)
        {
            try
            {
                string line = File.ReadAllLines(Path.Combine(venv, "pyvenv.cfg")).FirstOrDefault(l => Regex.IsMatch(l, @"^home\s*="));
                return line == null ? null : line.Substring(line.IndexOf('=') + 1).Trim();
            }
            catch (IOException) { return null; }
        }

        private static readonly Regex Runtime = new Regex(@"^(msvcp140(_\w+)?|vcruntime140(_\w+)?|vcomp140|concrt140)\.dll$", RegexOptions.IgnoreCase);

        /// <summary>
        /// Puts the files of Visual C++ next to a program. Windows looks there first. They come from the package msvc-runtime, which is only a
        /// parcel with these files of Microsoft. Only for the own Python: one that somebody installed is left alone.
        /// </summary>
        public static int BringRuntime(string to)
        {
            int n = 0;
            if (to == null || !Directory.Exists(to) || !Directory.Exists(SpeechTools.WhisperXDir)) return 0;
            foreach (string from in Directory.GetFiles(SpeechTools.WhisperXDir, "*140*.dll").Where(f => Runtime.IsMatch(Path.GetFileName(f))))
            {
                string there = Path.Combine(to, Path.GetFileName(from));
                try { if (!File.Exists(there)) { File.Copy(from, there); n++; } }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return n;
        }

        public static bool IsOwn(string folder) { return folder != null && Path.GetFullPath(folder).StartsWith(Pythons + "\\", StringComparison.OrdinalIgnoreCase); }

        /// <summary>Follows what uv says, to show it in simple words.</summary>
        public class Follower
        {
            private readonly Dictionary<string, double> _open = new Dictionary<string, double>();
            private double _done;
            public double Percent { get; private set; }
            public string Text { get; private set; }

            private static double Megabytes(string number, string unit)
            {
                double v = Util.ParseNum(number, 0);
                return unit == "KiB" ? v / 1024 : unit == "GiB" ? v * 1024 : v;
            }

            /// <summary>Returns true when there is something new to show.</summary>
            public bool Read(string line)
            {
                Match m = Regex.Match(line, @"^\s*Downloading (\S+) \((?:download\) \()?([\d.]+)\s?([KMG]iB)\)");
                if (m.Success) { _open[m.Groups[1].Value] = Megabytes(m.Groups[2].Value, m.Groups[3].Value); return Show(); }
                m = Regex.Match(line, @"^\s*Downloaded (\S+)");
                double size;
                if (m.Success && _open.TryGetValue(m.Groups[1].Value, out size)) { _open.Remove(m.Groups[1].Value); _done += size; return Show(); }
                if (Regex.IsMatch(line, @"^\s*Prepared \d+ packages?")) { Percent = 92; Text = "Putting everything in its place"; return true; }
                return false;
            }

            private bool Show()
            {
                double all = Math.Max(Download / 1048576.0, _done + _open.Values.Sum());
                Percent = Math.Max(Percent, Math.Min(90, 90 * _done / all));
                Text = _open.Count == 0 ? "Getting the last parts" : "Getting " + string.Join(", ", _open.OrderByDescending(p => p.Value).Take(2).Select(p => p.Key)) + (_open.Count > 2 ? " and more" : "") + ", " + Math.Round(_done) + " of about " + Math.Round(all) + " MB";
                return true;
            }
        }
    }

    public partial class SpeechJob
    {
        /// <summary>Only gets the PC ready, without listening to anything.</summary>
        public bool SetUp()
        {
            _work = Path.Combine(WorkFolder, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_work);
            try { EnsureWhisperX(); return true; }
            finally
            {
                try { Directory.Delete(_work, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>The own uv. One that is installed can be of any age, so it is not used.</summary>
        private string GetUv()
        {
            if (File.Exists(NewPc.Uv)) return NewPc.Uv;
            string zip = Path.Combine(_work, "uv.zip"), part = NewPc.Uv + ".part";
            Download(NewPc.UvUrl, zip, NewPc.UvBytes, NewPc.UvSha256, "Getting a tool that installs the rest");
            Directory.CreateDirectory(Path.GetDirectoryName(NewPc.Uv));
            using (ZipArchive a = ZipFile.OpenRead(zip))
            {
                ZipArchiveEntry e = a.Entries.FirstOrDefault(x => x.Name.Equals("uv.exe", StringComparison.OrdinalIgnoreCase));
                if (e == null) throw new SpeechException("The download was damaged. Try again.");
                e.ExtractToFile(part, true);
            }
            File.Move(part, NewPc.Uv);
            return NewPc.Uv;
        }

        private void InstallWhisperX()
        {
            const string Title = "Setting up, only this once. ";
            DriveInfo drive = new DriveInfo(Path.GetPathRoot(SpeechTools.Root));
            if (drive.AvailableFreeSpace < NewPc.Room) throw new SpeechException("There isn't enough free space on drive " + drive.Name + ". Setting up needs " + SpeechTools.Size(NewPc.Room) + ", and there are " + SpeechTools.Size(drive.AvailableFreeSpace) + " left.");
            string uv = GetUv(), list = Path.Combine(_work, "requirements.txt");
            using (Stream s = typeof(SpeechJob).Assembly.GetManifestResourceStream("requirements.txt"))
            using (FileStream f = File.Create(list)) s.CopyTo(f);
            List<string> tail = new List<string>();
            Dictionary<string, string> settings = NewPc.Settings();
            _top = 0;
            Say(-1, Title + "Getting Python");
            int code = Start(uv, "venv --clear --python " + NewPc.PythonVersion + " " + Quote(SpeechTools.WhisperXDir), null, tail, settings, null);
            Stop();
            if (code != 0) throw new SpeechException(WhatWentWrong(tail, "Python couldn't be installed."));
            Say(1, Title + "Getting WhisperX");
            NewPc.Follower follow = new NewPc.Follower();
            // Every file has to be exactly the one that was tested, or it isn't installed.
            code = Start(uv, "pip install --python " + Quote(SpeechTools.Python) + " --require-hashes --no-deps -r " + Quote(list), null, tail, settings, l => { if (follow.Read(l)) Say(Math.Max(1, follow.Percent), Title + follow.Text); });
            Stop();
            if (code != 0) throw new SpeechException(WhatWentWrong(tail, "WhisperX couldn't be installed."));
            string home = NewPc.HomeOf(SpeechTools.WhisperXDir);
            if (NewPc.IsOwn(home)) NewPc.BringRuntime(home);
            Say(96, Title + "Trying it out");
            if (!WhisperXWorks()) throw new SpeechException("WhisperX is installed, but it doesn't start on this PC. Press \"Report a bug\" in the settings, under About, and the report says why.");
            if (NewPc.KeepsCache) return;
            // Two gigabytes that nobody needs anymore.
            try { if (Directory.Exists(NewPc.Cache)) Directory.Delete(NewPc.Cache, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Says in simple words why something couldn't be installed. All of it goes into the log.</summary>
        private static string WhatWentWrong(List<string> tail, string what)
        {
            string all;
            lock (tail) all = string.Join("\n", tail);
            SetupProblem(what + "\n" + all);
            return what + " " + Reason(all);
        }

        /// <summary>For the log. The tests of the core have none.</summary>
        internal static Action<string> SetupProblem = delegate { };

        internal static string Reason(string all)
        {
            if (Regex.IsMatch(all, "dns|failed to lookup|error sending request|connect|timed out|network", RegexOptions.IgnoreCase)) return "Check your internet connection and try again. It goes on where it stopped.";
            if (Regex.IsMatch(all, "no space|not enough space|os error 112", RegexOptions.IgnoreCase)) return "The drive is full.";
            if (Regex.IsMatch(all, "access is denied|os error 5\\b|being used by another|os error 32", RegexOptions.IgnoreCase)) return "Another program was in the way, often a virus scanner. Wait a moment and try again.";
            if (Regex.IsMatch(all, "hash mismatch", RegexOptions.IgnoreCase)) return "A download was damaged or has changed, so it was thrown away. Try again.";
            string last = all.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
            return last ?? "";
        }
    }
}
