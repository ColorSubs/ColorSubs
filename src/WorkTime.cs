using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace YTColorSubtitles
{
    /// <summary>
    /// Guesses how long a work still takes. At first it goes by how long the same kind of work took the last times, and the further it is,
    /// the more it goes by the work itself.
    /// </summary>
    public class WorkClock
    {
        private readonly double _expected;
        private double _percent;

        /// <param name="expected">How many seconds it should take, or 0 when nobody knows.</param>
        public WorkClock(double expected) { _expected = expected; }

        public void Report(double percent) { if (percent > _percent) _percent = Math.Min(100, percent); }

        /// <summary>The seconds that are left, or -1 when it is too early to say.</summary>
        public double Left(double elapsed)
        {
            double share = _percent / 100, byWork = _percent >= 8 ? elapsed * (1 - share) / share : -1, byPast = _expected > 0 ? Math.Max(_expected - elapsed, _expected * (1 - share) * 0.15) : -1;
            if (byPast < 0) return byWork;
            return byWork < 0 ? byPast : byPast * (1 - share) + byWork * share;
        }

        public static string Clock(double seconds)
        {
            TimeSpan t = TimeSpan.FromSeconds(Math.Max(0, Math.Floor(seconds)));
            return t.TotalHours >= 1 ? (int)t.TotalHours + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") : t.Minutes + ":" + t.Seconds.ToString("00");
        }

        /// <summary>Like "about 3 minutes left".</summary>
        public static string Words(double left)
        {
            if (left < 0) return "finding out how long it takes";
            if (left < 8) return "almost done";
            if (left < 95) return "about " + Math.Max(10, Math.Round(left / 10) * 10) + " seconds left";
            if (left < 5400) return "about " + Math.Round(left / 60) + " minutes left";
            return "about " + Math.Round(left / 3600, 1).ToString(Util.Inv) + " hours left";
        }
    }

    /// <summary>The line that says how long a work is going on and how long it still takes. It remembers the times for the next guess.</summary>
    public class WorkTime : TextBlock
    {
        private readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly Stopwatch _watch = new Stopwatch();
        private WorkClock _clock;
        private string _kind;
        private double _length;

        public WorkTime()
        {
            SetResourceReference(ForegroundProperty, "Dim");
            HorizontalAlignment = HorizontalAlignment.Right;
            _tick.Tick += delegate { Show(); };
            Unloaded += delegate { _tick.Stop(); };
        }

        public double Seconds { get { return _watch.Elapsed.TotalSeconds; } }

        /// <param name="kind">The kind of work, so that only the same kind is compared.</param>
        /// <param name="length">How much work it is, for example the seconds of the video, or 0 when nobody knows.</param>
        public void Start(string kind, double length)
        {
            _kind = kind;
            _length = length;
            _clock = new WorkClock(length > 0 ? Util.ParseNum(AppSettings.Get("time " + kind, "0"), 0) * length : 0);
            _watch.Restart();
            _tick.Start();
            Show();
        }

        public void Report(double percent) { if (_clock != null) _clock.Report(percent); }

        private void Show() { Text = WorkClock.Clock(Seconds) + ", " + WorkClock.Words(_clock.Left(Seconds)); }

        /// <param name="done">False when it was stopped or went wrong. That says nothing about the next time.</param>
        public void Stop(bool done)
        {
            _tick.Stop();
            _watch.Stop();
            Text = "";
            if (!done || _length <= 0 || _kind == null) return;
            double now = Seconds / _length, old = Util.ParseNum(AppSettings.Get("time " + _kind, "0"), 0);
            AppSettings.Set("time " + _kind, Util.Num(Math.Round(old > 0 ? old * 0.4 + now * 0.6 : now, 4)));
        }
    }

    /// <summary>Messages from Windows in the corner of the screen, for somebody who does something else meanwhile.</summary>
    public static class Corner
    {
        private static System.Windows.Forms.NotifyIcon _icon;
        /// <summary>For the tests, which must not disturb anybody.</summary>
        public static Action<string, string> Instead;

        /// <summary>Tells something, but only when no window of the app is in front.</summary>
        public static void Tell(string title, string text)
        {
            title = Lang.T(title);
            text = Lang.T(text);
            if (Instead != null) { Instead(title, text); return; }
            if (Application.Current == null || Application.Current.Windows.Cast<Window>().Any(w => w.IsActive)) return;
            try
            {
                Hide();
                using (Stream s = typeof(Corner).Assembly.GetManifestResourceStream("app.ico"))
                    _icon = new System.Windows.Forms.NotifyIcon { Icon = new Icon(s, 32, 32), Text = Setup.AppName, Visible = true };
                _icon.BalloonTipClicked += delegate { ComeForward(); };
                _icon.MouseClick += delegate { ComeForward(); };
                _icon.BalloonTipClosed += delegate { Hide(); };
                _icon.ShowBalloonTip(8000, title, text, System.Windows.Forms.ToolTipIcon.None);
            }
            // The app itself shows it too.
            catch (Exception ex) { Log.Write("The message in the corner", ex); }
        }

        private static void ComeForward()
        {
            Hide();
            Window w = Application.Current == null ? null : Application.Current.MainWindow;
            if (w == null) return;
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
        }

        public static void Hide()
        {
            if (_icon == null) return;
            _icon.Visible = false;
            _icon.Dispose();
            _icon = null;
        }
    }
}
