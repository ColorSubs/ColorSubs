using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace YTColorSubtitles
{
    // The sizes of the parts of the window: dragging the edges, full screen, and remembering all of it.
    public partial class MainWindow
    {
        private const double MostTimeline = 260, LeastVideo = 160;

        /// <summary>The height of the text editor: 0 when it is hidden, and NaN for as high as it needs to be.</summary>
        private double _editorHeight = double.NaN;
        /// <summary>How much higher than normal the timeline is.</summary>
        private double _timelineExtra;
        /// <summary>How high the editor has to be to show all of its buttons.</summary>
        private double _leastEditor;

        private RowDefinition Row(string name) { return Get<RowDefinition>(name); }
        private ColumnDefinition Column(string name) { return Get<ColumnDefinition>(name); }

        private void WireSizes()
        {
            Thumb editor = Get<Thumb>("EditorSize"), timeline = Get<Thumb>("TimelineSize");
            // The distance is measured from the bar itself, which moves along. So every step counts from the height of now.
            editor.DragStarted += delegate { MeasureEditor(); };
            editor.DragDelta += (o, e) => { SizeEditor(Row("EditorRow").ActualHeight - e.VerticalChange); _root.UpdateLayout(); };
            timeline.DragDelta += (o, e) => { SizeTimeline(_timelineExtra - e.VerticalChange); _root.UpdateLayout(); };
            foreach (Thumb t in new[] { editor, timeline }) t.DragCompleted += delegate { KeepSizes(); };
            Get<GridSplitter>("MainSplit").DragCompleted += delegate { KeepSizes(); };
            // Two clicks on an edge put it back.
            editor.MouseDoubleClick += delegate { SizeEditor(double.NaN); KeepSizes(); };
            Loaded += delegate { MeasureEditor(); };
            timeline.MouseDoubleClick += delegate { SizeTimeline(0); KeepSizes(); };
            Get<GridSplitter>("MainSplit").MouseDoubleClick += delegate { SizeList(NormalList); KeepSizes(); };
            Get<Button>("FullBtn").Click += delegate { FullScreen(!_full); };
            Preview.DoubleClicked += delegate { FullScreen(!_full); };
            Closing += (o, e) => { if (!e.Cancel) KeepWindow(); };

            string[] kept = AppSettings.Get("sizes", "").Split(' ');
            if (kept.Length != 3) return;
            _timelineExtra = Math.Max(0, Math.Min(MostTimeline, Util.ParseNum(kept[1], 0)));
            SizeList(Util.ParseNum(kept[2], NormalList));
            double height = kept[0] == "auto" ? double.NaN : Util.ParseNum(kept[0], double.NaN);
            Loaded += delegate { SizeEditor(height); };
            SetTimelineHeight();
        }

        // ---------------------------------------------------------------- The editor

        /// <summary>Only right while nobody has changed the height, because the text box remembers how big it was.</summary>
        private void MeasureEditor()
        {
            RowDefinition row = Row("EditorRow");
            if (row.Height.IsAuto && Editor.IsVisible && row.ActualHeight > 0) _leastEditor = row.ActualHeight;
        }

        /// <summary>Makes the editor higher or lower. Pulled down far enough it goes away, and all of its room is for the video.</summary>
        private void SizeEditor(double height)
        {
            MeasureEditor();
            double least = _leastEditor > 0 ? _leastEditor : 220;
            if (!double.IsNaN(height))
            {
                double most = Math.Max(least, _root.ActualHeight - Row("ToolRow").ActualHeight - Row("TimelineRow").ActualHeight - Row("StatusRow").ActualHeight - LeastVideo - 10);
                // Lower than it needs to be would cut its buttons in half.
                height = height < least * 0.6 ? 0 : height <= least + 2 ? double.NaN : Math.Min(height, most);
            }
            bool gone = height == 0;
            if (gone && _editorHeight != 0 && IsLoaded) Status("The text box is hidden. Pull the edge under the video up to get it back.");
            if (!gone && _editorHeight == 0) Status("");
            _editorHeight = height;
            if (_full) return;
            Get<Thumb>("TimelineSize").Visibility = gone ? Visibility.Collapsed : Visibility.Visible;
            Editor.Visibility = gone ? Visibility.Collapsed : Visibility.Visible;
            Row("EditorRow").Height = new GridLength(gone ? 6 : double.IsNaN(height) ? least : height);
            if (!double.IsNaN(height)) return;
            // The text box has to get small first. After that the row can follow what is in it again.
            _root.UpdateLayout();
            Row("EditorRow").Height = GridLength.Auto;
        }

        // ---------------------------------------------------------------- The timeline and the list

        private void SizeTimeline(double extra)
        {
            double room = _root.ActualHeight - Row("ToolRow").ActualHeight - Row("EditorRow").ActualHeight - Row("StatusRow").ActualHeight - LeastVideo - 10 - OverviewView.Size - (Timeline.Sound != null ? TimelineView.High : TimelineView.Low);
            _timelineExtra = Math.Max(0, Math.Min(Math.Min(MostTimeline, Math.Max(0, room)), extra));
            SetTimelineHeight();
        }

        private void SetTimelineHeight()
        {
            Row("TimelineRow").Height = new GridLength(_full ? 0 : (Timeline.Sound != null ? TimelineView.High : TimelineView.Low) + OverviewView.Size + _timelineExtra);
        }

        private const double NormalList = 0.512;

        /// <summary>How much of the width is for the list, from 0 to 1. The rest is for the video.</summary>
        private void SizeList(double part)
        {
            part = Math.Max(0.15, Math.Min(0.85, part));
            Column("ListColumn").Width = new GridLength(part, GridUnitType.Star);
            Column("VideoColumn").Width = new GridLength(1 - part, GridUnitType.Star);
        }

        // ---------------------------------------------------------------- Full screen

        private bool _full;
        private WindowState _wasState;
        private double _wasList;

        /// <summary>Only the video with its subtitles and buttons, on the whole screen.</summary>
        /// <param name="window">False only changes what is inside the window, for the tests.</param>
        public void FullScreen(bool on, bool window = true)
        {
            if (on == _full) return;
            if (on) _wasList = Column("ListColumn").ActualWidth / Math.Max(1, Column("ListColumn").ActualWidth + Column("VideoColumn").ActualWidth);
            _full = on;
            foreach (string part in new[] { "Toolbar", "ListCard", "MainSplit", "TimelineCard", "StatusBar", "EditorSize", "TimelineSize" })
                Get<FrameworkElement>(part).Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            Column("ListColumn").MinWidth = on ? 0 : 300;
            Column("SplitColumn").Width = new GridLength(on ? 0 : 8);
            Row("GapRow").Height = new GridLength(on ? 0 : 8);
            Get<Grid>("TopArea").Margin = on ? new Thickness(0) : new Thickness(10, 0, 10, 0);
            if (on)
            {
                Column("ListColumn").Width = new GridLength(0);
                Editor.Visibility = Visibility.Collapsed;
                Row("EditorRow").Height = new GridLength(0);
            }
            else
            {
                SizeList(_wasList);
                SizeEditor(_editorHeight);
            }
            SetTimelineHeight();
            NewColors();
            Button b = Get<Button>("FullBtn");
            b.Content = on ? "\uE73F" : "\uE740";
            b.ToolTip = on ? "Back to the editor (Esc)" : "Full screen (F11)";
            if (!window) return;
            if (on)
            {
                _wasState = WindowState;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                // A window that is already maximized would leave the taskbar in front.
                WindowState = WindowState.Normal;
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowStyle = WindowStyle.SingleBorderWindow;
                ResizeMode = ResizeMode.CanResize;
                WindowState = _wasState;
            }
        }

        // ---------------------------------------------------------------- For the next time

        private void KeepSizes()
        {
            if (_full) return;
            double list = Column("ListColumn").ActualWidth, video = Column("VideoColumn").ActualWidth;
            AppSettings.Set("sizes", (double.IsNaN(_editorHeight) ? "auto" : Util.Num(Math.Round(_editorHeight))) + " " + Util.Num(Math.Round(_timelineExtra)) + " " + Util.Num(Math.Round(list / Math.Max(1, list + video), 4)));
        }

        private void KeepWindow()
        {
            Rect r = RestoreBounds;
            if (r.IsEmpty || double.IsInfinity(r.Width)) return;
            bool max = (_full ? _wasState : WindowState) == WindowState.Maximized;
            AppSettings.Set("window", string.Join(" ", new[] { r.Left, r.Top, r.Width, r.Height }.Select(x => Util.Num(Math.Round(x)))) + (max ? " max" : ""));
        }

        /// <summary>Opens the window where it was the last time, unless that screen isn't there anymore.</summary>
        public void RestoreWindow()
        {
            string[] p = AppSettings.Get("window", "").Split(' ');
            if (p.Length < 4) return;
            double[] v = p.Take(4).Select(x => Util.ParseNum(x, double.NaN)).ToArray();
            if (v.Any(double.IsNaN)) return;
            Rect screens = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            Rect seen = Rect.Intersect(screens, new Rect(v[0], v[1], Math.Max(1, v[2]), Math.Max(1, v[3])));
            if (seen.IsEmpty || seen.Width < 200 || seen.Height < 120) return;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = v[0]; Top = v[1];
            Width = Math.Max(MinWidth, v[2]); Height = Math.Max(MinHeight, v[3]);
            if (p.Length > 4) WindowState = WindowState.Maximized;
        }
    }
}
