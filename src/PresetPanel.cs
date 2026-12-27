using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace YTColorSubtitles
{
    /// <summary>
    /// The gallery of presets. Every tile is a small piece of a real preview, so it looks like it will on YouTube,
    /// and it plays its effect while the mouse is on it.
    /// </summary>
    public class PresetPanel : DockPanel
    {
        private const double TileW = 144, TileH = 46;
        private const long Length = 4400;

        private class Tile
        {
            public Preset Preset;
            public Button Button;
            public Border Frame;
            public PreviewView View;
            /// <summary>The moment that shows this preset best while nothing moves.</summary>
            public double Still;
            public bool Drawn;
        }

        private readonly List<Tile> _tiles = new List<Tile>();
        private readonly TextBlock _hint = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly DispatcherTimer _play = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(30) };
        private readonly Stopwatch _clock = new Stopwatch();
        private Tile _playing;
        // The presets of the user come first.
        private readonly WrapPanel _mine = new WrapPanel();
        private readonly ScrollViewer _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        private readonly TextBlock _mineHint = new TextBlock { Text = "Give a subtitle the look you want, and save it here for all your videos.", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 4), TextWrapping = TextWrapping.Wrap, Width = 260 };

        public event Action<Preset> Picked;
        public event Action Closed;
        /// <summary>The look of the selected subtitle has to be saved.</summary>
        public event Action Save;
        public event Action<Preset> Remove;

        public PresetPanel()
        {
            _hint.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            Button close = new Button { Content = "\uE711", FontSize = 11, Width = 30, Padding = new Thickness(0), ToolTip = "Back to the list" };
            close.SetResourceReference(StyleProperty, "Flat");
            close.SetResourceReference(Control.FontFamilyProperty, "Icons");
            AutomationProperties.SetName(close, "Close presets");
            close.Click += delegate { if (Closed != null) Closed(); };
            DockPanel head = new DockPanel { Margin = new Thickness(12, 8, 8, 4) };
            SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.Children.Add(new TextBlock { Text = "Presets", FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(_hint);
            SetDock(head, Dock.Top);
            Children.Add(head);

            StackPanel all = new StackPanel { Margin = new Thickness(12, 0, 4, 8) };
            _mineHint.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            all.Children.Add(Title(Presets.MyGroup));
            all.Children.Add(_mine);
            ReadMine();
            foreach (IGrouping<string, Preset> g in Presets.All.GroupBy(p => p.Group))
            {
                all.Children.Add(Title(g.Key));
                WrapPanel row = new WrapPanel();
                foreach (Preset p in g) row.Children.Add(MakeTile(p));
                all.Children.Add(row);
            }
            _scroll.Content = all;
            Children.Add(_scroll);

            _play.Tick += delegate { if (_playing != null) _playing.View.Time = _clock.ElapsedMilliseconds % (Length + 300); };
            IsVisibleChanged += delegate { if (!IsVisible) Still(); };
        }

        private static TextBlock Title(string text)
        {
            TextBlock title = new TextBlock { Text = text, Margin = new Thickness(1, 8, 0, 5) };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            return title;
        }

        /// <summary>Makes the row with the user's own presets again, after one was saved or deleted.</summary>
        public void ReadMine()
        {
            Still();
            _scroll.ScrollToTop();
            _tiles.RemoveAll(t => t.Preset.Group == Presets.MyGroup);
            _mine.Children.Clear();
            System.Windows.Shapes.Rectangle frame = new System.Windows.Shapes.Rectangle { RadiusX = 8, RadiusY = 8, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 3 } };
            frame.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Dim");
            Grid inside = new Grid { Width = TileW + 4, Height = TileH + 4 };
            inside.Children.Add(frame);
            inside.Children.Add(new TextBlock { Text = "+ Save this look", FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            Button save = new Button { Content = inside, BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 4, 4), ToolTip = "Save the look of the selected subtitle as a preset" };
            save.SetResourceReference(StyleProperty, "Flat");
            save.Padding = new Thickness(0);
            AutomationProperties.SetName(save, "Save this look");
            save.Click += delegate { if (Save != null) Save(); };
            _mine.Children.Add(save);
            foreach (Preset own in Presets.Mine)
            {
                Preset p = own;
                Button gone = new Button { Content = "\uE711", FontSize = 9, Width = 22, Height = 22, MinHeight = 0, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 7, 0), Opacity = 0, ToolTip = "Delete this preset" };
                gone.SetResourceReference(Control.FontFamilyProperty, "Icons");
                AutomationProperties.SetName(gone, "Delete preset " + p.Name);
                gone.Click += delegate { if (Remove != null) Remove(p); };
                Grid both = new Grid { Background = Brushes.Transparent };
                both.Children.Add(MakeTile(p));
                both.Children.Add(gone);
                both.MouseEnter += delegate { gone.Opacity = 1; };
                both.MouseLeave += delegate { gone.Opacity = 0; };
                gone.GotKeyboardFocus += delegate { gone.Opacity = 1; };
                gone.LostKeyboardFocus += delegate { gone.Opacity = 0; };
                _mine.Children.Add(both);
            }
            if (Presets.Mine.Count == 0) _mine.Children.Add(_mineHint);
        }

        private Button MakeTile(Preset p)
        {
            // The size of the text follows the size of the picture. Long names that also grow need a smaller one to fit.
            double height = p.Grow && p.Name.Length > 9 ? 280 : 360;
            if (p.Group == Presets.MyGroup) height = Math.Max(140, Math.Min(360, 360 * 12 / (p.Name.Length * Math.Max(0.75, p.Size) * (p.Grow ? 1.35 : 1))));
            double width = height * 16 / 9;
            PreviewView view = new PreviewView { Width = width, Height = height, IsHitTestVisible = false };
            // Only the middle of the picture fits in the tile, and that is where the text is.
            Canvas.SetLeft(view, (TileW - width) / 2);
            Canvas.SetTop(view, (TileH - height) / 2);
            Canvas canvas = new Canvas { Width = TileW, Height = TileH, ClipToBounds = true, Clip = new RectangleGeometry(new Rect(0, 0, TileW, TileH), 6, 6) };
            LinearGradientBrush video = new LinearGradientBrush(Ui.Hex("#566173"), Ui.Hex("#3D3A4B"), 35);
            video.Freeze();
            canvas.Background = video;
            canvas.Children.Add(view);
            Border frame = new Border { Child = canvas, BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, CornerRadius = new CornerRadius(8) };
            Button b = new Button { Content = frame, Padding = new Thickness(0), BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 4, 4) };
            b.SetResourceReference(StyleProperty, "Flat");
            b.Padding = new Thickness(0);
            AutomationProperties.SetName(b, "Preset " + p.Name);
            b.ToolTip = p.Effects;
            Tile t = new Tile { Preset = p, Button = b, Frame = frame, View = view, Still = StillOf(p) };
            view.Time = t.Still;
            b.Click += delegate { if (Picked != null) Picked(p); };
            b.MouseEnter += delegate { Play(t); };
            b.MouseLeave += delegate { Still(); };
            _tiles.Add(t);
            return b;
        }

        private static double StillOf(Preset p)
        {
            if (p.Chroma && p.Blend == null) return 205;
            // Halfway through, one word is lit and the others show the normal colors. A name of one word shows those after it was said.
            if (p.Words != KaraokeMode.None) return p.Name.Contains(" ") || p.Words == KaraokeMode.GlowWord ? Length / 2 : p.Words == KaraokeMode.SmoothFade ? Length - p.FadeOut - 20 : Length * 0.87;
            return p.ShiftTo != null ? Length * 0.4 : 1100;
        }

        private void Play(Tile t)
        {
            Still();
            _playing = t;
            _clock.Restart();
            _play.Start();
            if (!t.Preset.Equals(_active)) t.Frame.SetResourceReference(Border.BorderBrushProperty, "Glow");
        }

        private void Still()
        {
            _play.Stop();
            if (_playing == null) return;
            _playing.View.Time = _playing.Still;
            Tile t = _playing;
            _playing = null;
            Mark(t);
        }

        private Preset _active;

        private void Mark(Tile t)
        {
            if (t.Preset == _active) t.Frame.SetResourceReference(Border.BorderBrushProperty, "Accent");
            else t.Frame.BorderBrush = Brushes.Transparent;
        }

        /// <summary>Says where a preset will go, and marks the one that is used there now.</summary>
        public void Show(int selected, Preset active)
        {
            _hint.Text = selected == 0 ? "Select a subtitle first" : "Point at one to see its effect, click to use it" + (selected == 1 ? "" : " on " + selected + " subtitles");
            _active = active;
            foreach (Tile t in _tiles) if (t != _playing) Mark(t);
            // All of them go through the converter once, in the background.
            foreach (Tile tile in _tiles.Where(x => !x.Drawn))
            {
                Tile t = tile;
                t.Drawn = true;
                Task.Factory.StartNew(() =>
                {
                    SubDoc d = Presets.Sample(t.Preset, Length);
                    return YouTubeConverter.Preview(YouTubeConverter.Prepare(d, d.Lines));
                }).ContinueWith(r => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (r.Exception == null) t.View.SetLines(r.Result); })));
            }
        }

        /// <summary>For the tests: true when every tile has something on it.</summary>
        public bool AllDrawn { get { return _tiles.All(t => t.View.BlockCount > 0); } }
    }
}
