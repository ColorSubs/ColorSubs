using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using YTSubConverter.Shared;
using YLine = YTSubConverter.Shared.Line;
using YSection = YTSubConverter.Shared.Section;

namespace YTColorSubtitles
{
    public static class Ui
    {
        // The normal look. Look.cs changes them for another one.
        public static Color Bg = Hex("#222224"), Panel = Hex("#2C2C2F"), Raised = Hex("#3A3A3E"), Border = Hex("#38383C"),
                                     Text = Hex("#DCDCDC"), Dim = Hex("#A0A0A0"), Accent = Hex("#F03A45"), Field = Hex("#1D1D1F");
        private static readonly Dictionary<Color, SolidColorBrush> Brushes = new Dictionary<Color, SolidColorBrush>();
        private static readonly Dictionary<string, FontFamily> Families = new Dictionary<string, FontFamily>(StringComparer.OrdinalIgnoreCase);

        public static Color Hex(string s) { Color c; Util.TryHtml(s, out c); return c; }

        public static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }

        public static SolidColorBrush Brush(Color c)
        {
            SolidColorBrush b;
            if (!Brushes.TryGetValue(c, out b))
            {
                b = new SolidColorBrush(c);
                b.Freeze();
                if (Brushes.Count > 4000) Brushes.Clear();
                Brushes[c] = b;
            }
            return b;
        }

        /// <summary>One name per KaraokeMode, in the same order.</summary>
        public static readonly string[] WordEffects =
        {
            "No karaoke", "Word by word", "Karaoke fill", "Karaoke word", "Karaoke fade", "Karaoke glow", "Karaoke box", "Karaoke pop", "Karaoke glitch"
        };

        /// <summary>YouTube has seven caption fonts. These are the same lists its player falls back through.</summary>
        public static readonly string[] YouTubeFonts = { "Roboto", "Courier New", "Times New Roman", "Lucida Console", "Comic Sans MS", "Monotype Corsiva", "Carrois Gothic SC" };

        /// <summary>YouTube's fonts, and then the ones made of special letters.</summary>
        public static readonly string[] AllFonts = YouTubeFonts.Concat(FancyFonts.All.Select(f => f.Name)).ToArray();

        /// <summary>For text that can hold any kind of special letter.</summary>
        public static readonly FontFamily Symbols = new FontFamily("Segoe UI, Segoe UI Symbol, Yu Gothic UI, MS Gothic");

        public static string YouTubeFont(string name)
        {
            FancyFont fancy = FancyFonts.Find(name);
            if (fancy != null) return fancy.Name;
            switch ((name ?? "").ToLowerInvariant())
            {
                case "courier new": case "courier": case "nimbus mono l": case "cutive mono": return "Courier New";
                case "times new roman": case "times": case "georgia": case "cambria": case "pt serif caption": return "Times New Roman";
                case "lucida console": case "deja vu sans mono": case "dejavu sans mono": case "monaco": case "consolas": case "pt mono": return "Lucida Console";
                case "comic sans ms": case "impact": case "handlee": return "Comic Sans MS";
                case "monotype corsiva": case "urw chancery l": case "apple chancery": case "dancing script": return "Monotype Corsiva";
                case "carrois gothic sc": return "Carrois Gothic SC";
                default: return "Roboto";
            }
        }

        public static FontFamily Family(string name)
        {
            FontFamily f;
            string y = YouTubeFont(name);
            if (!Families.TryGetValue(y, out f))
            {
                FancyFont fancy = FancyFonts.Find(y);
                // The name at the end isn't a real font. It lets the text box tell these fonts apart.
                if (fancy != null) return Families[y] = new FontFamily(fancy.Look + ", Arial, " + fancy.Name);
                string fallback = y == "Courier New" ? "" : y == "Times New Roman" ? ", Georgia" : y == "Lucida Console" ? ", Consolas" :
                                  y == "Monotype Corsiva" ? ", Segoe Script" : ", Arial, Segoe UI";
                fallback += ", Segoe UI Symbol, Yu Gothic UI";
                Families[y] = f = new FontFamily(y + fallback);
            }
            return f;
        }
    }

    /// <summary>
    /// Draws the captions YTSubConverter produced, using the edge effects of YouTube's web player.
    /// The view covers exactly the video picture.
    /// </summary>
    public class PreviewView : FrameworkElement
    {
        private readonly VisualCollection _visuals;
        private readonly Dictionary<long, List<YLine>> _buckets = new Dictionary<long, List<YLine>>();
        private readonly List<Rect> _blocks = new List<Rect>();
        private System.Drawing.Size _size = new System.Drawing.Size(1280, 720);
        private double _time;
        private HashSet<YLine> _free = new HashSet<YLine>();
        private string _drawn;
        private bool _dragging;
        private Point _dragStart;

        public bool ShowGuides;
        public Func<bool> CanDrag;
        public event Action<Vector> DragStep;
        public event Action DragDone;
        public event Action Clicked;
        public event Action DoubleClicked;
        /// <summary>While this is on, a click doesn't play the video or move a subtitle. It only says where it was, as a part of the picture.</summary>
        public bool Picks { get { return _picks; } set { _picks = value; Cursor = value ? Cursors.Cross : null; } }
        private bool _picks;
        public event Action<Point> Picked;
        /// <summary>Raised when the color of what is on screen changes. Null when there is nothing.</summary>
        public event Action<Color?> Mood;
        private Color? _mood;

        /// <summary>The color that stands out most: of the text, or of the glow or box when the text has none.</summary>
        private static Color? MoodOf(List<YLine> active)
        {
            Color? any = null;
            foreach (YSection s in active.SelectMany(l => l.Sections).Where(x => (x.Text ?? "").Trim('\u200B', ' ', '\n').Length > 0))
                foreach (Color c in new[] { ToWpf(s.ForeColor) }.Concat(s.ShadowColors.Values.Select(ToWpf)).Concat(new[] { ToWpf(s.BackColor) }))
                {
                    double hue, colorful, bright;
                    Util.ToHsv(c, out hue, out colorful, out bright);
                    if (c.A > 60 && colorful > 0.25 && bright > 0.25) return Util.Solid(c);
                    any = Color.FromRgb(96, 104, 122);
                }
            return any;
        }

        public PreviewView()
        {
            _visuals = new VisualCollection(this);
            ClipToBounds = true;
        }

        protected override int VisualChildrenCount { get { return _visuals.Count; } }
        protected override Visual GetVisualChild(int index) { return _visuals[index]; }
        protected override HitTestResult HitTestCore(PointHitTestParameters p) { return new PointHitTestResult(this, p.HitPoint); }
        public int BlockCount { get { return _blocks.Count; } }

        public double Time
        {
            get { return _time; }
            set { _time = value; Redraw(false); }
        }

        public void SetLines(YouTubeConverter.Result result)
        {
            _buckets.Clear();
            if (result != null)
            {
                _size = result.Size;
                _free = result.Free;
                foreach (YLine l in result.Lines)
                {
                    long a = (long)(l.Start - YTSubConverter.Shared.Formats.SubtitleDocument.TimeBase).TotalSeconds;
                    long b = (long)(l.End - YTSubConverter.Shared.Formats.SubtitleDocument.TimeBase).TotalSeconds;
                    for (long s = a; s <= b; s++)
                    {
                        List<YLine> list;
                        if (!_buckets.TryGetValue(s, out list)) _buckets[s] = list = new List<YLine>();
                        list.Add(l);
                    }
                }
            }
            Redraw(true);
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            Redraw(true);
        }

        public void Redraw(bool force)
        {
            DateTime now = YTSubConverter.Shared.Formats.SubtitleDocument.TimeBase.AddMilliseconds(_time);
            List<YLine> bucket;
            List<YLine> active = _buckets.TryGetValue((long)(_time / 1000), out bucket)
                ? bucket.Where(l => l.Start <= now && now < l.End).ToList() : new List<YLine>();
            string key = string.Join(";", active.Select(l => l.GetHashCode() + ":" + l.Sections.Count(s => l.Start + s.StartOffset <= now)));
            if (!force && key == _drawn)
                return;
            _drawn = key;
            if (Mood != null)
            {
                Color? now2 = MoodOf(active);
                if (now2 != _mood) Mood(_mood = now2);
            }
            _visuals.Clear();
            _blocks.Clear();
            if (ActualWidth < 10 || ActualHeight < 10)
                return;
            foreach (YLine l in active)
                DrawLine(l, now);
            if (ShowGuides) DrawGuides();
        }

        private void DrawGuides()
        {
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext dc = v.RenderOpen())
            {
                Pen p = new Pen(Ui.Brush(Color.FromArgb(150, 255, 255, 255)), 1) { DashStyle = DashStyles.Dash };
                dc.DrawLine(p, new Point(ActualWidth / 2, 0), new Point(ActualWidth / 2, ActualHeight));
                dc.DrawLine(p, new Point(0, ActualHeight / 2), new Point(ActualWidth, ActualHeight / 2));
                foreach (Rect r in _blocks) dc.DrawRectangle(null, p, r);
            }
            _visuals.Add(v);
        }

        private class Piece
        {
            public string T;
            public YSection S;
            public bool Visible;
            public FormattedText F;
            public double X, Y, W;
        }

        private static Color ToWpf(System.Drawing.Color c) { return Color.FromArgb(c.A, c.R, c.G, c.B); }

        private Piece Measure(string text, YSection s, bool visible)
        {
            // YouTube shows captions at 32 px on a 720 px high player and never goes below 75% of that.
            double px = 32 * Math.Max(0.75, s.Scale) * ActualHeight / 720.0;
            Typeface face = new Typeface(Ui.Family(s.Font), s.Italic ? FontStyles.Italic : FontStyles.Normal, s.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            FormattedText f = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, Math.Max(1, px), Ui.Brush(ToWpf(s.ForeColor)), 1.0);
            if (s.Underline) f.SetTextDecorations(TextDecorations.Underline);
            return new Piece { T = text, S = s, Visible = visible, F = f, W = f.WidthIncludingTrailingWhitespace };
        }

        private void DrawLine(YLine line, DateTime now)
        {
            List<List<Piece>> rows = new List<List<Piece>> { new List<Piece>() };
            foreach (YSection s in line.Sections)
            {
                string[] parts = (s.Text ?? "").Replace("\r\n", "\n").Replace("\u200B", "").Split('\n');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i > 0) rows.Add(new List<Piece>());
                    if (parts[i].Length > 0) rows[rows.Count - 1].Add(Measure(parts[i], s, line.Start + s.StartOffset <= now));
                }
            }
            double max = ActualWidth * 0.96;
            rows = rows.SelectMany(r => Wrap(r, max)).ToList();
            if (rows.All(r => r.Count == 0))
                return;

            double fallback = 32 * ActualHeight / 720.0 * 1.17;
            double width = rows.Max(r => r.Sum(p => p.W)), height = rows.Sum(r => r.Count == 0 ? fallback : r.Max(p => p.F.Height));
            System.Drawing.PointF pos = line.Position ?? DefaultPosition(line.AnchorPoint);
            bool free = _free.Contains(line);
            double ax = (free ? pos.X / _size.Width : Snap(pos.X / _size.Width)) * ActualWidth, ay = (free ? pos.Y / _size.Height : Snap(pos.Y / _size.Height)) * ActualHeight;
            int col = (int)line.AnchorPoint % 3, rowPos = (int)line.AnchorPoint / 3;
            double left = ax - width * col / 2.0, top = ay - height * rowPos / 2.0;

            double y = top;
            foreach (List<Piece> row in rows)
            {
                double w = row.Sum(p => p.W), h = row.Count == 0 ? fallback : row.Max(p => p.F.Height);
                double x = left + (width - w) * col / 2.0, baseline = row.Count == 0 ? 0 : row.Max(p => p.F.Baseline);
                foreach (Piece p in row)
                {
                    p.X = x;
                    p.Y = y + baseline - p.F.Baseline;
                    x += p.W;
                }
                y += h;
            }
            List<Piece> shown = rows.SelectMany(r => r).Where(p => p.Visible).ToList();
            if (shown.Any(p => p.S.ForeColor.A > 0 || p.S.BackColor.A > 0))
                _blocks.Add(new Rect(left, top, width, height));

            DrawingVisual boxes = new DrawingVisual();
            using (DrawingContext dc = boxes.RenderOpen())
            {
                foreach (List<Piece> row in rows)
                {
                    // Neighbors with the same box color are drawn as one rectangle so no seams show.
                    for (int i = 0; i < row.Count; i++)
                    {
                        if (!row[i].Visible || row[i].S.BackColor.A == 0) continue;
                        int j = i;
                        while (j + 1 < row.Count && row[j + 1].Visible && row[j + 1].S.BackColor == row[i].S.BackColor && Math.Abs(row[j + 1].F.Height - row[i].F.Height) < 0.5) j++;
                        dc.DrawRectangle(Ui.Brush(ToWpf(row[i].S.BackColor)), null,
                            new Rect(new Point(Math.Round(row[i].X), Math.Round(row[i].Y)), new Point(Math.Round(row[j].X + row[j].W), Math.Round(row[i].Y + row[i].F.Height))));
                        i = j;
                    }
                }
            }
            _visuals.Add(boxes);

            foreach (ShadowType type in new[] { ShadowType.SoftShadow, ShadowType.HardShadow, ShadowType.Bevel, ShadowType.Glow })
            {
                ShadowType t = type;
                List<Piece> with = shown.Where(p => p.S.ShadowColors.ContainsKey(t) && p.S.ShadowColors[t].A > 0).ToList();
                if (with.Count == 0) continue;
                double u = Math.Max(0.7, ActualHeight / 720.0);
                switch (t)
                {
                    case ShadowType.Glow:
                        foreach (double blur in new[] { 2.0, 2.0, 3.0, 4.0 }) Shadow(with, t, 0, 0, blur * u);
                        break;
                    case ShadowType.SoftShadow:
                        foreach (double blur in new[] { 3.0, 4.0, 5.0 }) Shadow(with, t, 2 * u, 2 * u, blur * u);
                        break;
                    case ShadowType.HardShadow:
                        foreach (double o in new[] { 3.0, 2.0, 1.0 }) Shadow(with, t, o * u, o * u, 0);
                        break;
                    case ShadowType.Bevel:
                        Shadow(with, t, u, u, 0, true);
                        Shadow(with, t, -u, -u, 0);
                        break;
                }
            }

            DrawingVisual text = new DrawingVisual();
            using (DrawingContext dc = text.RenderOpen())
                foreach (Piece p in shown)
                    if (p.S.ForeColor.A > 0) dc.DrawText(p.F, new Point(p.X, p.Y));
            _visuals.Add(text);
        }

        private void Shadow(List<Piece> pieces, ShadowType type, double dx, double dy, double cssBlur, bool bevelLight = false)
        {
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext dc = v.RenderOpen())
            {
                foreach (Piece p in pieces)
                {
                    System.Drawing.Color c = p.S.ShadowColors[type];
                    // The player's default bevel is dark on one side and light gray on the other.
                    Color color = bevelLight && c.R == 0x22 && c.G == 0x22 && c.B == 0x22 ? Color.FromArgb(c.A, 0xCC, 0xCC, 0xCC) : ToWpf(c);
                    p.F.SetForegroundBrush(Ui.Brush(color));
                    dc.DrawText(p.F, new Point(p.X + dx, p.Y + dy));
                    p.F.SetForegroundBrush(Ui.Brush(ToWpf(p.S.ForeColor)));
                }
            }
            if (cssBlur > 0) v.Effect = new BlurEffect { Radius = cssBlur * 1.5, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality };
            _visuals.Add(v);
        }

        private IEnumerable<List<Piece>> Wrap(List<Piece> row, double max)
        {
            if (row.Sum(p => p.W) <= max)
                return new[] { row };
            List<List<Piece>> result = new List<List<Piece>> { new List<Piece>() };
            double x = 0;
            foreach (Piece p in row)
            {
                foreach (Match m in Regex.Matches(p.T, @"\S+\s*|\s+"))
                {
                    Piece w = Measure(m.Value, p.S, p.Visible);
                    if (x > 0 && x + w.F.Width > max && m.Value.Trim().Length > 0)
                    {
                        result.Add(new List<Piece>());
                        x = 0;
                    }
                    result[result.Count - 1].Add(w);
                    x += w.W;
                }
            }
            return result;
        }

        private System.Drawing.PointF DefaultPosition(AnchorPoint a)
        {
            float[] f = { 0.02f, 0.5f, 0.98f };
            return new System.Drawing.PointF(_size.Width * f[(int)a % 3], _size.Height * f[(int)a / 3]);
        }

        /// <summary>YouTube files store positions as whole percentages inside a 2% margin. Drawing them that way keeps the preview honest.</summary>
        private static double Snap(double fraction)
        {
            double p = Math.Round((fraction * 100 - 2) / 0.96);
            return (2 + Math.Max(0, Math.Min(100, p)) * 0.96) / 100;
        }

        private bool OverText(Point p)
        {
            return _blocks.Any(b => { Rect r = b; r.Inflate(8, 8); return r.Contains(p); });
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Point p = e.GetPosition(this);
            if (_picks)
            {
                e.Handled = true;
                if (Picked != null) Picked(new Point(p.X / ActualWidth, p.Y / ActualHeight));
                return;
            }
            if (OverText(p) && (CanDrag == null || CanDrag()))
            {
                _dragging = true;
                _dragStart = p;
                CaptureMouse();
            }
            else if (!OverText(p))
            {
                if (Clicked != null) Clicked();
                // The first of the two clicks started the video, and the second one stops it again.
                if (e.ClickCount == 2 && DoubleClicked != null) DoubleClicked();
            }
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Point p = e.GetPosition(this);
            if (_picks) return;
            if (!_dragging)
            {
                Cursor = OverText(p) ? Cursors.SizeAll : Cursors.Hand;
                return;
            }
            Vector d = p - _dragStart;
            if (!ShowGuides && d.Length < 4) return;
            ShowGuides = true;
            if (DragStep != null) DragStep(new Vector(d.X / ActualWidth, d.Y / ActualHeight));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            bool moved = ShowGuides;
            ShowGuides = false;
            if (moved && DragDone != null) DragDone();
            Redraw(true);
        }
    }

    /// <summary>Subtitle blocks on a time ruler: click to seek, drag to move, drag an edge to resize, wheel to zoom.</summary>
    public class TimelineView : FrameworkElement
    {
        private const double RulerH = 20, NormalSound = 46;
        /// <summary>How high the timeline is without the sound, and with it.</summary>
        public const double Low = 122, High = Low + NormalSound;
        /// <summary>How many subtitles at the same time have a row of their own, like the three rows of people on the video.</summary>
        public const int Rows = 3;
        /// <summary>In a higher timeline a good part of the new room is for the sound.</summary>
        private double SoundH { get { return NormalSound + Math.Max(0, ActualHeight + 2 - High) * 0.55; } }
        private double _pxPerMs = 0.08, _offset, _position;
        private SubLine _drag;
        private int _dragMode;
        private long _grabMs, _origStart, _origEnd;
        private bool _seeking, _changed;

        public SubDoc Doc;
        public Func<SubLine, bool> IsSelected;
        public double Length = 30000;
        public event Action<double> Seek;
        public event Action<SubLine> Picked;
        public event Action<SubLine> Changing;
        public event Action<SubLine> ChangeDone;
        public event Action<double> AddAt;
        /// <summary>Ctrl and a click adds a subtitle to the selection, or takes it out.</summary>
        public event Action<SubLine> Toggled;
        /// <summary>Several subtitles were moved together.</summary>
        public event Action GroupMoved;
        public event Action ViewChanged, PositionChanged;

        // ---------------------------------------------------------------- Zoom and scrolling

        public double ViewStart { get { return _offset; } }
        public double ViewLength { get { return Math.Max(1, ActualWidth / _pxPerMs); } }

        /// <summary>Shows this part of the video.</summary>
        public void SetView(double start, double length)
        {
            if (ActualWidth < 10) return;
            length = Math.Max(500, Math.Min(Math.Max(10000, Length * 1.03), length));
            _pxPerMs = ActualWidth / length;
            _offset = Math.Max(0, Math.Min(Math.Max(0, Length * 1.03 - length), start));
            InvalidateVisual();
        }

        public void ShowAll() { SetView(0, Length * 1.03); }

        /// <summary>Makes everything bigger or smaller around the playhead, or around the middle when that is somewhere else.</summary>
        public void Zoom(double times)
        {
            double at = _position >= _offset && _position <= _offset + ViewLength ? _position : _offset + ViewLength / 2, part = (at - _offset) / ViewLength, length = ViewLength / times;
            SetView(at - part * Math.Max(500, length), length);
        }

        private double _toldStart = -1, _toldLength;

        private void TellView()
        {
            if (_toldStart == _offset && _toldLength == ViewLength) return;
            _toldStart = _offset;
            _toldLength = ViewLength;
            if (ViewChanged != null) ViewChanged();
        }

        // ---------------------------------------------------------------- The mouse

        // A thin line with the time at the mouse, and the line an edge has snapped to.
        private readonly DrawingVisual _ghost = new DrawingVisual();
        private long _snap = -1;
        private List<KeyValuePair<SubLine, long>> _group;

        private void DrawGhost(double x)
        {
            using (DrawingContext dc = _ghost.RenderOpen())
            {
                double h = ActualHeight;
                if (_snap >= 0)
                {
                    double at = Math.Round(X(_snap)) + 0.5;
                    dc.DrawLine(new Pen(Ui.Brush(Look.IsLight ? Colors.Black : Colors.White), 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) }, new Point(at, RulerH), new Point(at, h));
                }
                if (x < 0 || Doc == null || h < 30) return;
                x = Math.Round(x) + 0.5;
                dc.DrawLine(new Pen(Ui.Brush(Color.FromArgb(70, Ui.Text.R, Ui.Text.G, Ui.Text.B)), 1), new Point(x, RulerH), new Point(x, h));
                FormattedText t = Label(Util.Time(Ms(x)), Ui.Text, 11);
                double left = Math.Max(2, Math.Min(ActualWidth - t.Width - 12, x - t.Width / 2 - 5));
                dc.DrawRoundedRectangle(Ui.Brush(Ui.Raised), new Pen(Ui.Brush(Ui.Border), 1), new Rect(left, 1.5, t.Width + 10, 17), 4, 4);
                dc.DrawText(t, new Point(left + 5, 2.5));
            }
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            ToolTip = null;
            DrawGhost(-1);
        }

        private SoundWave _sound;
        /// <summary>The sound of the video, drawn above the subtitles. Null for none.</summary>
        private List<Point> _voice;
        /// <summary>Where somebody talked over the video: from X to Y, in milliseconds. Shown as a red line.</summary>
        public List<Point> Voice { set { _voice = value; InvalidateVisual(); } }

        public SoundWave Sound
        {
            get { return _sound; }
            set { _sound = value; _columns = null; InvalidateVisual(); }
        }

        /// <summary>For new colors: the brushes that were kept have the old ones in them.</summary>
        public void NewColors()
        {
            Shades.Clear();
            Waves.Clear();
            InvalidateVisual();
        }

        // Round shapes look better with some light from above. The brushes are kept, because the timeline is drawn very often.
        private static readonly Dictionary<Color, Brush> Shades = new Dictionary<Color, Brush>(), Waves = new Dictionary<Color, Brush>();

        private static Brush Kept(Dictionary<Color, Brush> all, Color c, Func<Color, Brush> make)
        {
            if (!FancyLook.On) return Ui.Brush(c);
            Brush b;
            if (all.TryGetValue(c, out b)) return b;
            if (all.Count > 1000) all.Clear();
            b = make(c);
            b.Freeze();
            return all[c] = b;
        }

        private static Brush Shade(Color c) { return Kept(Shades, c, x => new LinearGradientBrush(Ui.Mix(x, Colors.White, 0.13), Ui.Mix(x, Colors.Black, 0.12), 90)); }

        private static Brush WaveBrush(Color c)
        {
            return Kept(Waves, c, x =>
            {
                LinearGradientBrush b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                Color edge = Ui.Mix(x, Ui.Field, 0.35), middle = Ui.Mix(x, Colors.White, Look.IsLight ? 0 : 0.12);
                b.GradientStops.Add(new GradientStop(edge, 0)); b.GradientStops.Add(new GradientStop(middle, 0.5)); b.GradientStops.Add(new GradientStop(edge, 1));
                return b;
            });
        }

        private double Top { get { return RulerH + (_sound != null ? SoundH : 0); } }

        // The playhead is a picture of its own on top. While the video plays only that one moves, and the timeline stays as it is.
        private readonly DrawingVisual _head = new DrawingVisual();

        public TimelineView()
        {
            ClipToBounds = true;
            Focusable = false;
            AddVisualChild(_ghost);
            AddVisualChild(_head);
        }

        protected override int VisualChildrenCount { get { return 2; } }
        protected override Visual GetVisualChild(int index) { return index == 0 ? _ghost : _head; }

        private void PlaceHead() { _head.Offset = new Vector(Math.Round(X(_position)) + 0.5, 0); }

        private void DrawHead(double h)
        {
            using (DrawingContext dc = _head.RenderOpen())
            {
                if (Doc == null) return;
                foreach (double wide in FancyLook.On ? new[] { 11.0, 7, 4 } : new[] { 4.0 })
                    dc.DrawRectangle(Ui.Brush(Color.FromArgb((byte)(FancyLook.On ? 22 : 38), Ui.Accent.R, Ui.Accent.G, Ui.Accent.B)), null, new Rect(-wide, 0, wide * 2, h));
                dc.DrawLine(new Pen(Ui.Brush(Ui.Accent), 2), new Point(0, 0), new Point(0, h));
                dc.DrawEllipse(Ui.Brush(Colors.White), null, new Point(0, 6), 5.5, 5.5);
                dc.DrawEllipse(Ui.Brush(Ui.Accent), null, new Point(0, 6), 4, 4);
            }
            PlaceHead();
        }

        public double Position { get { return _position; } }

        public void SetPosition(double ms, bool follow)
        {
            if (Math.Abs(ms - _position) < 0.01) return;
            _position = ms;
            if (PositionChanged != null) PositionChanged();
            double x = X(ms);
            if (follow && _drag == null && !_seeking && ActualWidth > 0 && (x < 0 || x > ActualWidth * 0.92))
            {
                _offset = Math.Max(0, ms - ActualWidth * 0.1 / _pxPerMs);
                InvalidateVisual();
            }
            PlaceHead();
        }

        private double X(double ms) { return (ms - _offset) * _pxPerMs; }
        private long Ms(double x) { return (long)Math.Max(0, x / _pxPerMs + _offset); }

        private Rect BlockRect(SubLine l, int lane)
        {
            double laneH = (ActualHeight - Top - 8) / Rows;
            return new Rect(X(l.Start), Top + 4 + lane * laneH, Math.Max(3, l.Duration * _pxPerMs), Math.Max(0, laneH - 3));
        }

        private IEnumerable<KeyValuePair<SubLine, int>> Lanes()
        {
            long[] ends = Enumerable.Repeat(-1L, Rows).ToArray();
            foreach (SubLine l in Doc.Lines.OrderBy(x => x.Start))
            {
                // The first free row, or the one that is free the soonest.
                int lane = Array.FindIndex(ends, e => l.Start >= e);
                if (lane < 0) lane = Array.IndexOf(ends, ends.Min());
                ends[lane] = Math.Max(ends[lane], l.End);
                yield return new KeyValuePair<SubLine, int>(l, lane);
            }
        }

        // ---------------------------------------------------------------- The sound

        // The wave for every pixel of the width, and what it was made for. While the video plays, only the playhead moves.
        private double[] _columns, _inner;
        private double _madeOffset, _madeScale;

        private void MeasureColumns(int n)
        {
            if (_columns != null && _columns.Length == n && _madeOffset == _offset && _madeScale == _pxPerMs) return;
            _columns = new double[n];
            _inner = new double[n];
            _madeOffset = _offset;
            _madeScale = _pxPerMs;
            for (int i = 0; i < n; i++) _sound.Read(_offset + (i - 0.5) / _pxPerMs, _offset + (i + 0.5) / _pxPerMs, out _columns[i], out _inner[i]);
        }

        /// <summary>The wave between two places, mirrored around the middle of its band.</summary>
        private static Geometry Wave(double[] height, double from, double to, double middle, double half)
        {
            int a = (int)Math.Ceiling(from), b = (int)Math.Floor(to);
            Func<double, double> at = x => { int i = Math.Max(0, Math.Min(height.Length - 1, (int)x)), j = Math.Min(height.Length - 1, i + 1); return Math.Max(0.5, half * (height[i] + (height[j] - height[i]) * (x - Math.Floor(x)))); };
            List<Point> up = new List<Point>();
            if (a > from) up.Add(new Point(from, at(from)));
            for (int i = Math.Max(0, a); i <= Math.Min(height.Length - 1, b); i++) up.Add(new Point(i, Math.Max(0.5, half * height[i])));
            if (b < to) up.Add(new Point(to, at(to)));
            StreamGeometry g = new StreamGeometry();
            if (up.Count > 1)
                using (StreamGeometryContext c = g.Open())
                {
                    c.BeginFigure(new Point(up[0].X, middle - up[0].Y), true, true);
                    c.PolyLineTo(up.Skip(1).Select(p => new Point(p.X, middle - p.Y)).Concat(up.AsEnumerable().Reverse().Select(p => new Point(p.X, middle + p.Y))).ToList(), false, false);
                }
            g.Freeze();
            return g;
        }

        private void DrawSound(DrawingContext dc, double w)
        {
            double Middle = RulerH + SoundH / 2, Half = SoundH / 2 - 2;
            MeasureColumns((int)Math.Ceiling(w) + 1);
            dc.DrawGeometry(WaveBrush(Ui.Mix(Ui.Field, Ui.Text, 0.25)), null, Wave(_columns, 0, w, Middle, Half));
            dc.DrawGeometry(WaveBrush(Ui.Mix(Ui.Field, Ui.Text, 0.5)), null, Wave(_inner, 0, w, Middle, Half));
            // Where somebody talks under a subtitle, the wave has the color of that subtitle. What stays gray has none yet.
            foreach (SubLine l in Doc.Lines)
            {
                double a = Math.Max(0, X(l.Start)), b = Math.Min(w, X(l.End));
                if (b - a < 1.5 || l.IsComment) continue;
                bool sel = IsSelected != null && IsSelected(l);
                Color c = Visible(l);
                dc.DrawRectangle(Ui.Brush(Ui.Mix(Ui.Field, c, sel ? 0.2 : 0.1)), null, new Rect(a, RulerH, b - a, SoundH));
                dc.DrawGeometry(WaveBrush(Ui.Mix(Ui.Field, c, sel ? 0.62 : 0.48)), null, Wave(_columns, a, b, Middle, Half));
                dc.DrawGeometry(WaveBrush(Ui.Mix(Ui.Field, c, sel ? 1 : 0.85)), null, Wave(_inner, a, b, Middle, Half));
            }
        }

        /// <summary>The color of a line, so that it can be seen on the timeline. White text on a light look, and black text on a dark one, would not be.</summary>
        public static Color Visible(SubLine l)
        {
            Color c = LineColor(l);
            double hue, colorful, bright;
            Util.ToHsv(c, out hue, out colorful, out bright);
            return Math.Abs(Util.Luma(c) - Util.Luma(Ui.Field)) < 0.3 ? colorful < 0.2 ? Ui.Text : Ui.Mix(c, Ui.Text, 0.4) : c;
        }

        private static Color LineColor(SubLine l)
        {
            RunFmt first = RichLine.Parse(l.Text, l.StyleObject, l.Duration).Runs.FirstOrDefault(x => x.T.Trim().Length > 0);
            return Util.Solid(first != null && first.Text != null ? first.Text.Value : l.StyleObject.Primary);
        }

        private static FormattedText Label(string s, Color c, double size)
        {
            return new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Ui.Symbols, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, Ui.Brush(c), 1.0);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            TellView();
            // Round corners, to fit the frame around it.
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h + 10), 11, 11));
            dc.DrawRectangle(Ui.Brush(Ui.Field), null, new Rect(0, 0, w, h));
            DrawHead(h);
            if (Doc == null || w < 10 || h < Top + 20) { dc.Pop(); return; }

            double[] steps = { 100, 200, 500, 1000, 2000, 5000, 10000, 30000, 60000, 300000, 600000 };
            double step = steps.FirstOrDefault(s => s * _pxPerMs >= 70);
            if (step == 0) step = 1800000;
            Pen tick = new Pen(Ui.Brush(Ui.Border), 1);
            for (double t = Math.Floor(_offset / step) * step; X(t) < w; t += step)
            {
                double x = Math.Round(X(t)) + 0.5;
                dc.DrawLine(tick, new Point(x, 0), new Point(x, h));
                string s = Util.Time((long)t);
                dc.DrawText(Label(step < 1000 ? s : s.Substring(0, s.Length - 3), Ui.Dim, 11), new Point(x + 4, 2));
            }

            if (_sound != null) DrawSound(dc, w);
            if (_voice != null)
                foreach (Point p in _voice)
                {
                    double a = Math.Max(-9, X(p.X)), b = Math.Min(w + 9, X(p.Y));
                    if (b > a) dc.DrawRoundedRectangle(Ui.Brush(VoicePanel.Red), null, new Rect(a, Top - 6, Math.Max(3, b - a), 4), 2, 2);
                }

            foreach (KeyValuePair<SubLine, int> kv in Lanes())
            {
                Rect r = BlockRect(kv.Key, kv.Value);
                if (r.Right < 0 || r.Left > w) continue;
                bool sel = IsSelected != null && IsSelected(kv.Key);
                Color c = LineColor(kv.Key);
                // A block has a hint of its text color, so it is easy to see who talks when.
                // White and gray have no hue to show, and would only make the block pale.
                double hue, colorful, bright;
                Util.ToHsv(c, out hue, out colorful, out bright);
                double hint = (sel ? 0.26 : 0.17) * Math.Min(1, 0.2 + colorful * 1.6);
                Color fill = Ui.Mix(sel ? Ui.Mix(Ui.Raised, Ui.Text, 0.11) : Ui.Mix(Ui.Panel, Ui.Raised, 0.65), c, hint);
                if (sel && FancyLook.On)
                    foreach (double wide in new[] { 5.0, 3.5, 2.0 })
                        dc.DrawRoundedRectangle(Ui.Brush(Color.FromArgb(38, c.R, c.G, c.B)), null, Rect.Inflate(r, wide, wide), 5 + wide, 5 + wide);
                dc.DrawRoundedRectangle(Shade(fill), new Pen(Ui.Brush(sel ? Look.IsLight ? Ui.Text : Colors.White : Ui.Mix(fill, c, 0.1 + hint)), sel ? 1.5 : 1), r, 5, 5);
                if (r.Width > 9) dc.DrawRoundedRectangle(Ui.Brush(c), null, new Rect(r.X + 3.5, r.Y + 5, 3, Math.Max(1, r.Height - 10)), 1.5, 1.5);
                if (r.Width > 26)
                {
                    FormattedText f = Label(Util.StripTags(FancyFonts.Convert(kv.Key.Text, kv.Key.StyleObject.Font)).Replace('\n', ' '), Ui.Text, 12);
                    f.MaxTextWidth = Math.Max(1, Math.Min(3000000, r.Width - 15));
                    f.MaxLineCount = 1;
                    f.Trimming = TextTrimming.CharacterEllipsis;
                    dc.DrawText(f, new Point(r.X + 11, r.Y + (r.Height - f.Height) / 2));
                }
            }

            dc.Pop();
        }

        private SubLine Hit(Point p, out int mode)
        {
            mode = 0;
            SubLine found = null;
            foreach (KeyValuePair<SubLine, int> kv in Lanes())
            {
                Rect r = BlockRect(kv.Key, kv.Value);
                if (p.Y < r.Top || p.Y > r.Bottom || p.X < r.Left - 3 || p.X > r.Right + 3) continue;
                double grip = Math.Min(7, r.Width / 3);
                int m = p.X < r.Left + grip ? 1 : p.X > r.Right - grip ? 2 : 3;
                // On a border shared by two blocks, the selected block wins so its edge can always be grabbed.
                if (found == null || (IsSelected != null && IsSelected(kv.Key))) { found = kv.Key; mode = m; }
            }
            return found;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (Doc == null) return;
            e.Handled = true;
            if (Press(e.GetPosition(this), Keyboard.Modifiers, e.ClickCount)) CaptureMouse();
        }

        /// <summary>The mouse button goes down. Returns true when something is dragged from now on.</summary>
        public bool Press(Point p, ModifierKeys keys, int clicks)
        {
            int mode;
            SubLine l = p.Y > RulerH ? Hit(p, out mode) : NoHit(out mode);
            if (l == null)
            {
                if (clicks == 2 && p.Y > RulerH) { if (AddAt != null) AddAt(Ms(p.X)); return false; }
                _seeking = true;
                if (Seek != null) Seek(Ms(p.X));
            }
            else
            {
                if ((keys & ModifierKeys.Control) != 0) { if (Toggled != null) Toggled(l); return false; }
                _drag = l; _dragMode = mode; _grabMs = Ms(p.X); _origStart = l.Start; _origEnd = l.End; _changed = false;
                // When this one belongs to several selected ones, all of them move along.
                List<SubLine> all = IsSelected == null || mode != 3 ? new List<SubLine>() : Doc.Lines.Where(IsSelected).ToList();
                _group = all.Count > 1 && all.Contains(l) ? all.Select(x => new KeyValuePair<SubLine, long>(x, x.Start)).ToList() : null;
                if (Picked != null && _group == null) Picked(l);
            }
            return true;
        }

        private static SubLine NoHit(out int mode) { mode = 0; return null; }

        /// <summary>
        /// Close to another subtitle, the playhead or a place where the sound starts or stops, an edge jumps there.
        /// Holding Alt switches that off.
        /// </summary>
        private long SnapTime(long t, SubLine self)
        {
            if (_free) return t;
            double best = 7 / _pxPerMs;
            long result = t;
            HashSet<SubLine> own = new HashSet<SubLine>(_group == null ? new[] { self } : _group.Select(g => g.Key));
            foreach (long c in Doc.Lines.Where(l => !own.Contains(l)).SelectMany(l => new[] { l.Start, l.End }).Concat(new[] { (long)_position }))
            {
                double d = Math.Abs(c - t);
                if (d < best) { best = d; result = c; }
            }
            if (result == t && _sound != null)
            {
                List<long> edges = _sound.Edges;
                int i = edges.BinarySearch(t);
                if (i < 0) i = ~i;
                for (int j = Math.Max(0, i - 1); j <= Math.Min(edges.Count - 1, i); j++)
                {
                    double d = Math.Abs(edges[j] - t);
                    if (d < best) { best = d; result = edges[j]; }
                }
            }
            if (result != t) _snap = result;
            return result;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            MoveTo(e.GetPosition(this), Keyboard.Modifiers);
        }

        private bool _free;

        public void MoveTo(Point p, ModifierKeys keys)
        {
            _free = (keys & ModifierKeys.Alt) != 0;
            if (_seeking) { if (Seek != null) Seek(Ms(Math.Max(0, Math.Min(ActualWidth, p.X)))); return; }
            if (_drag == null)
            {
                int mode;
                SubLine l = Doc != null && p.Y > RulerH ? Hit(p, out mode) : NoHit(out mode);
                Cursor = l == null ? Cursors.Arrow : mode == 3 ? Cursors.Hand : Cursors.SizeWE;
                string text = l == null ? null : Util.StripTags(l.Text).Trim();
                if (!Equals(ToolTip, text)) ToolTip = string.IsNullOrEmpty(text) ? null : text;
                DrawGhost(p.X);
                return;
            }
            long d = Ms(p.X) - _grabMs;
            if (!_changed && Math.Abs(d * _pxPerMs) < 3) return;
            _changed = true;
            _snap = -1;
            ToolTip = null;
            if (_group != null)
            {
                long most = _group.Min(g => g.Value), len = _origEnd - _origStart, a = Math.Max(_origStart - most, SnapTime(_origStart + d, _drag)), b = SnapTime(_origStart + d + len, _drag);
                if (a == _origStart + d && b != a + len) a = Math.Max(_origStart - most, b - len);
                long by = Round(a) - _origStart;
                foreach (KeyValuePair<SubLine, long> g in _group) { long own = g.Key.Duration; g.Key.Start = g.Value + by; g.Key.End = g.Key.Start + own; }
            }
            else if (_dragMode == 1) _drag.Start = Round(Math.Max(0, Math.Min(_origEnd - 100, SnapTime(_origStart + d, _drag))));
            else if (_dragMode == 2) _drag.End = Round(Math.Max(_origStart + 100, SnapTime(_origEnd + d, _drag)));
            else
            {
                long len = _origEnd - _origStart, start = Math.Max(0, _origStart + d), a = SnapTime(start, _drag), b = SnapTime(start + len, _drag);
                if (a != start) start = a; else if (b != start + len) start = Math.Max(0, b - len);
                _drag.Start = Round(start);
                _drag.End = _drag.Start + len;
            }
            if (Changing != null) Changing(_drag);
            InvalidateVisual();
            DrawGhost(-1);
        }

        private static long Round(long ms) { return (ms + 5) / 10 * 10; }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); }

        protected override void OnLostMouseCapture(MouseEventArgs e) { Release(); }

        public void Release()
        {
            SubLine l = _drag;
            _drag = null;
            _seeking = false;
            List<KeyValuePair<SubLine, long>> group = _group;
            _group = null;
            _snap = -1;
            DrawGhost(-1);
            if (group != null && _changed) { if (GroupMoved != null) GroupMoved(); }
            // A click on one of several selected subtitles selects only that one.
            else if (group != null && l != null) { if (Picked != null) Picked(l); }
            else if (l != null && _changed && ChangeDone != null) ChangeDone(l);
            _changed = false;
            InvalidateVisual();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
                _offset = Math.Max(0, _offset - e.Delta * 0.6 / _pxPerMs);
            else
            {
                double x = e.GetPosition(this).X, at = x / _pxPerMs + _offset;
                _pxPerMs = Math.Max(0.0005, Math.Min(1, _pxPerMs * Math.Pow(1.25, e.Delta / 120.0)));
                _offset = Math.Max(0, at - x / _pxPerMs);
            }
            InvalidateVisual();
            e.Handled = true;
        }

        public void Reveal(SubLine l)
        {
            if (ActualWidth > 0 && (X(l.Start) < 0 || X(l.Start) > ActualWidth * 0.9))
                _offset = Math.Max(0, l.Start - ActualWidth * 0.15 / _pxPerMs);
            InvalidateVisual();
        }
    }

    /// <summary>Shows a subtitle in its real colors inside a list row.</summary>
    public static class ColoredText
    {
        /// <summary>The words that somebody is looking for. They light up in the list. Null for none.</summary>
        public static Finder Mark;

        public static readonly DependencyProperty LineProperty = DependencyProperty.RegisterAttached("Line", typeof(SubLine), typeof(ColoredText), new PropertyMetadata(null, Changed));
        public static SubLine GetLine(DependencyObject o) { return (SubLine)o.GetValue(LineProperty); }
        public static void SetLine(DependencyObject o, SubLine v) { o.SetValue(LineProperty, v); }

        public static readonly DependencyProperty VersionProperty = DependencyProperty.RegisterAttached("Version", typeof(string), typeof(ColoredText), new PropertyMetadata(null, Changed));
        public static string GetVersion(DependencyObject o) { return (string)o.GetValue(VersionProperty); }
        public static void SetVersion(DependencyObject o, string v) { o.SetValue(VersionProperty, v); }

        private static void Changed(DependencyObject o, DependencyPropertyChangedEventArgs e)
        {
            System.Windows.Controls.TextBlock tb = o as System.Windows.Controls.TextBlock;
            SubLine l = GetLine(o);
            if (tb == null) return;
            tb.Inlines.Clear();
            if (l == null) return;
            SubStyle st = l.StyleObject;
            RichLine rich = RichLine.Parse(l.Text, st, l.Duration);
            List<RunFmt> marked = new List<RunFmt>();
            // The runs are cut where a found word starts and ends.
            if (Mark != null) foreach (Hit h in Mark.All(new[] { l })) marked.AddRange(rich.Slice(h.At, h.At + h.Length));
            foreach (RunFmt r in rich.Runs)
            {
                Color c = Util.Solid(r.Text ?? st.Primary);
                // Dark text would vanish on the dark list, so lift it just enough to be read.
                if (!Look.IsLight && Util.Luma(c) < 0.38) c = Ui.Mix(c, Colors.White, 0.5);
                // And light text on a light list gets darker.
                else if (Look.IsLight && Util.Luma(c) > 0.5)
                {
                    // White text is simply normal text there. Real colors stay recognizable.
                    double hue, colorful, bright;
                    Util.ToHsv(c, out hue, out colorful, out bright);
                    c = colorful < 0.2 ? Ui.Text : Ui.Mix(c, Colors.Black, 0.5);
                }
                Run run = new Run(FancyFonts.Write(r.T, FancyFonts.Find(r.Font ?? st.Font)).Replace('\n', ' ')) { Foreground = Ui.Brush(c) };
                if (r.B ?? st.Bold) run.FontWeight = FontWeights.SemiBold;
                if (r.I ?? st.Italic) run.FontStyle = FontStyles.Italic;
                if (r.U ?? st.Underline) run.TextDecorations = TextDecorations.Underline;
                if (marked.Contains(r)) { run.Background = Ui.Brush(Look.Accent); run.Foreground = Ui.Brush(Look.On(Look.Accent)); }
                tb.Inlines.Add(run);
            }
            tb.Opacity = l.IsComment ? 0.5 : 1;
        }
    }
}
