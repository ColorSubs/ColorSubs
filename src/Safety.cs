using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace YTColorSubtitles
{
    /// <summary>Writes down what went wrong, so it can be repaired. It has no subtitles in it and stays on this PC.</summary>
    public static class Log
    {
        // Not a constant, so the tests have one of their own.
        public static string FileName = Path.Combine(SpeechTools.Root, "log.txt");
        private const int Most = 200000;
        private static readonly object Gate = new object();

        public static void Write(string what, Exception ex) { Write(what + ": " + ex); }

        public static void Write(string text)
        {
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                    // Only the newest part is kept.
                    if (File.Exists(FileName) && new FileInfo(FileName).Length > Most) File.WriteAllText(FileName, new string(File.ReadAllText(FileName).Skip(Most / 2).ToArray()), Encoding.UTF8);
                    File.AppendAllText(FileName, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Util.Inv) + " v" + Setup.Version + " " + text + "\r\n", Encoding.UTF8);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>
    /// Keeps the app alive. A mistake in one button doesn't close it, the same mistake many times a second doesn't open many messages,
    /// and when the window doesn't answer anymore, the work is put in a safe place.
    /// </summary>
    public class Guard
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegisterApplicationRestart(string arguments, int flags);

        private readonly Application _app;
        private readonly MainWindow _window;
        private readonly Dictionary<string, DateTime> _seen = new Dictionary<string, DateTime>();
        private bool _asking;
        private long _alive = DateTime.UtcNow.Ticks;
        private volatile bool _stop;

        public Guard(Application app, MainWindow window)
        {
            _app = app;
            _window = window;
        }

        public void Start()
        {
            _app.DispatcherUnhandledException += (o, e) => { e.Handled = true; Problem(e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += (o, e) =>
            {
                _window.KeepCopy(true);
                Log.Write("The app had to close: " + e.ExceptionObject);
            };
            // Work in the background that nobody waited for.
            TaskScheduler.UnobservedTaskException += (o, e) => { Log.Write("In the background", e.Exception); e.SetObserved(); };
            // After a crash Windows opens the app again, but not after an update or when the PC starts.
            try { RegisterApplicationRestart("", 4 | 8); }
            catch (EntryPointNotFoundException) { }
            DispatcherTimer pulse = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromSeconds(1) };
            pulse.Tick += delegate { Interlocked.Exchange(ref _alive, DateTime.UtcNow.Ticks); };
            pulse.Start();
            _window.Closed += delegate { _stop = true; pulse.Stop(); };
            new Thread(Watch) { IsBackground = true, Name = "Watches the window", Priority = ThreadPriority.AboveNormal }.Start();
        }

        /// <summary>Tells about a mistake, but not again and again.</summary>
        public void Problem(Exception ex)
        {
            Exception real = ex.GetBaseException();
            string key = real.GetType().Name + real.Message + (real.StackTrace ?? "").Split('\n').FirstOrDefault();
            DateTime last;
            bool known = _seen.TryGetValue(key, out last) && (DateTime.UtcNow - last).TotalSeconds < 20;
            _seen[key] = DateTime.UtcNow;
            if (known) return;
            Log.Write("Something went wrong", ex);
            bool safe = _window.KeepCopy(true);
            if (_asking) return;
            _asking = true;
            try { if (Dialog.Show(_window.IsVisible ? _window : null, "Something went wrong", "The last action didn't finish." + (safe ? " Your work is safe." : " Save your work now.") + " You can go on, and Ctrl+Z takes back what looks odd.\n\n" + real.Message, "OK", "Report a bug") == 1) _window.ReportBug(); }
            finally { _asking = false; }
        }

        private void Watch()
        {
            bool told = false;
            while (!_stop)
            {
                Thread.Sleep(1000);
                double quiet = (DateTime.UtcNow - new DateTime(Interlocked.Read(ref _alive), DateTimeKind.Utc)).TotalSeconds;
                if (quiet < 8) { told = false; continue; }
                // A PC that was asleep also looks like this, and then the next second is normal again.
                if (told || quiet > 3600) continue;
                told = true;
                bool safe = false;
                try { safe = _window.KeepCopy(true); }
                catch (InvalidOperationException) { }
                Log.Write("The window didn't answer for " + (int)quiet + " seconds. Work kept: " + safe);
            }
        }
    }
}
