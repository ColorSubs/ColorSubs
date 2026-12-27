using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace YTColorSubtitles
{
    /// <summary>One stop of the tutorial: something in the window, and what to say about it.</summary>
    public class TourStep
    {
        public string Title, Text;
        /// <summary>The things that are lit up, all together in one frame. Empty for the whole window.</summary>
        public FrameworkElement[] Targets;
    }

    /// <summary>Makes everything dark except for one place, with a glowing frame around it.</summary>
    public class TourShade : FrameworkElement
    {
        public static readonly DependencyProperty HoleProperty = DependencyProperty.Register("Hole", typeof(Rect), typeof(TourShade), new FrameworkPropertyMetadata(new Rect(), FrameworkPropertyMetadataOptions.AffectsRender));
        public Rect Hole { get { return (Rect)GetValue(HoleProperty); } set { SetValue(HoleProperty, value); } }

        protected override void OnRender(DrawingContext dc)
        {
            Rect all = new Rect(0, 0, ActualWidth, ActualHeight), r = Hole;
            Brush dark = Ui.Brush(Color.FromArgb(178, 0, 0, 0));
            if (r.Width < 2) { dc.DrawRectangle(dark, null, all); return; }
            dc.DrawGeometry(dark, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(r, 10, 10)));
            foreach (double wide in new[] { 9.0, 6, 3 })
                dc.DrawRoundedRectangle(null, new Pen(Ui.Brush(Color.FromArgb(46, Ui.Accent.R, Ui.Accent.G, Ui.Accent.B)), wide), r, 10, 10);
            dc.DrawRoundedRectangle(null, new Pen(Ui.Brush(Ui.Accent), 2), r, 10, 10);
        }
    }

    /// <summary>The tutorial. It lies over the window and shows one thing after another.</summary>
    public class TourView : Grid
    {
        private readonly List<TourStep> _steps;
        private readonly TourShade _shade = new TourShade();
        private readonly Border _bubble = new Border { Width = 360, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 15, 18, 14) };
        private readonly TextBlock _title = new TextBlock { FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }, _text = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 7, 0, 14) };
        private readonly StackPanel _dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _next = new Button { MinWidth = 84 }, _back = new Button { Content = "Back", Margin = new Thickness(0, 0, 6, 0) }, _skip = new Button { Content = "Skip", Margin = new Thickness(0, 0, 6, 0) };
        private int _at;

        public event Action Closed;
        public int At { get { return _at; } }
        public int Count { get { return _steps.Count; } }

        public TourView(List<TourStep> steps)
        {
            _steps = steps;
            Focusable = true;
            FocusVisualStyle = null;
            Canvas canvas = new Canvas();
            _bubble.SetResourceReference(Border.BackgroundProperty, "Panel");
            _bubble.SetResourceReference(Border.BorderBrushProperty, "Line");
            _text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            _next.SetResourceReference(StyleProperty, "Primary");
            _skip.SetResourceReference(StyleProperty, "Flat");
            for (int i = 0; i < steps.Count; i++) _dots.Children.Add(new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 4, 0) });
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(_skip); buttons.Children.Add(_back); buttons.Children.Add(_next);
            DockPanel bottom = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Right);
            bottom.Children.Add(buttons);
            bottom.Children.Add(_dots);
            StackPanel all = new StackPanel();
            all.Children.Add(_title); all.Children.Add(_text); all.Children.Add(bottom);
            _bubble.Child = all;
            canvas.Children.Add(_bubble);
            Children.Add(_shade);
            Children.Add(canvas);
            _next.Click += delegate { Go(1); };
            _back.Click += delegate { Go(-1); };
            _skip.Click += delegate { End(); };
            PreviewKeyDown += (o, e) =>
            {
                if (e.Key == Key.Escape) End();
                else if (e.Key == Key.Right || e.Key == Key.Enter) Go(1);
                else if (e.Key == Key.Left) Go(-1);
                // Nothing behind the tutorial should react.
                e.Handled = true;
            };
            SizeChanged += delegate { Place(false); };
            Loaded += delegate { Place(false); Focus(); };
        }

        public void End() { if (Closed != null) Closed(); }

        public void Go(int by)
        {
            if (_at + by >= _steps.Count) { End(); return; }
            _at = Math.Max(0, _at + by);
            Place(true);
        }

        private Rect Around(FrameworkElement[] targets)
        {
            Rect all = Rect.Empty;
            foreach (FrameworkElement t in targets.Where(x => x != null && x.IsVisible && x.ActualWidth > 0))
                all.Union(new Rect(t.TranslatePoint(new Point(), this), new Size(t.ActualWidth, t.ActualHeight)));
            if (all.IsEmpty) return new Rect();
            all.Inflate(6, 6);
            all.Intersect(new Rect(3, 3, Math.Max(1, ActualWidth - 6), Math.Max(1, ActualHeight - 6)));
            return all.IsEmpty ? new Rect() : all;
        }

        private void Place(bool glide)
        {
            if (ActualWidth < 50) return;
            TourStep s = _steps[_at];
            _title.Text = s.Title;
            _text.Text = s.Text;
            _next.Content = _at == _steps.Count - 1 ? "Done" : _at == 0 ? "Start" : "Next";
            _back.Visibility = _at > 0 ? Visibility.Visible : Visibility.Collapsed;
            _skip.Visibility = _at < _steps.Count - 1 ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < _dots.Children.Count; i++) ((Border)_dots.Children[i]).SetResourceReference(Border.BackgroundProperty, i == _at ? "Accent" : "Hover");
            AutomationProperties.SetName(_bubble, s.Title + ". " + s.Text);

            Rect hole = Around(s.Targets ?? new FrameworkElement[0]);
            _bubble.Measure(new Size(_bubble.Width, double.PositiveInfinity));
            Point p = PlaceBubble(hole, _bubble.DesiredSize);
            bool moves = glide && FancyLook.Motion && _shade.Hole.Width > 2 && hole.Width > 2;
            _shade.BeginAnimation(TourShade.HoleProperty, null);
            if (moves) _shade.BeginAnimation(TourShade.HoleProperty, new RectAnimation(_shade.Hole, hole, TimeSpan.FromMilliseconds(280)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }, FillBehavior = FillBehavior.Stop });
            _shade.Hole = hole;
            Canvas.SetLeft(_bubble, p.X);
            Canvas.SetTop(_bubble, p.Y);
            // With new words it can get higher than it was measured. Then it needs another place.
            Size before = _bubble.DesiredSize;
            UpdateLayout();
            if (Math.Abs(_bubble.DesiredSize.Height - before.Height) > 1) { p = PlaceBubble(hole, _bubble.DesiredSize); Canvas.SetLeft(_bubble, p.X); Canvas.SetTop(_bubble, p.Y); }
            _next.Focus();
        }

        /// <summary>Next to the lit place, on the side with enough room, and never outside the window.</summary>
        private Point PlaceBubble(Rect hole, Size size)
        {
            double w = ActualWidth, h = ActualHeight, gap = 16;
            if (hole.Width < 2) return new Point((w - size.Width) / 2, (h - size.Height) / 2);
            Func<double, double, double, double> inside = (v, most, own) => Math.Max(12, Math.Min(most - own - 12, v));
            double cx = inside(hole.Left + hole.Width / 2 - size.Width / 2, w, size.Width), cy = inside(hole.Top + hole.Height / 2 - size.Height / 2, h, size.Height);
            if (hole.Bottom + gap + size.Height < h - 8) return new Point(cx, hole.Bottom + gap);
            if (hole.Top - gap - size.Height > 8) return new Point(cx, hole.Top - gap - size.Height);
            if (hole.Right + gap + size.Width < w - 8) return new Point(hole.Right + gap, cy);
            if (hole.Left - gap - size.Width > 8) return new Point(hole.Left - gap - size.Width, cy);
            return new Point((w - size.Width) / 2, (h - size.Height) / 2);
        }

        /// <summary>For the tests: where the text is, and what is lit up.</summary>
        public Rect Bubble { get { return new Rect(Canvas.GetLeft(_bubble), Canvas.GetTop(_bubble), _bubble.DesiredSize.Width, _bubble.DesiredSize.Height); } }
        public Rect Lit { get { return _shade.Hole; } }
    }

    public partial class MainWindow
    {
        private TourView _tour;

        /// <summary>Shows how to make the first subtitles, on the real buttons.</summary>
        public void StartTour()
        {
            if (_tour != null) return;
            Pause();
            // Everything it talks about has to be on screen.
            FullScreen(false);
            // The web player lies over everything else, also over the tutorial.
            if (_tubeFrame != null) { Pause(); _tubeFrame.Visibility = Visibility.Hidden; }
            if (IsFinding) ShowFind(false, false);
            ShowPresets(false);
            if (_editorHeight == 0) SizeEditor(double.NaN);
            _root.UpdateLayout();
            Func<string, FrameworkElement> at = n => Get<FrameworkElement>(n);
            _tour = new TourView(new List<TourStep>
            {
                new TourStep { Title = "Hi! Let's make some subtitles", Text = "This shows you how to make colored subtitles for YouTube. It takes about two minutes.\n\nYou can look at it again any time with the ? at the top." },
                new TourStep { Title = "1. Load your video", Text = "Click Load video, or drop the file on the window. The video plays here with your subtitles on it, so you see how they will look on YouTube. You can also play a YouTube link: click YouTube (or the chain) under the video.", Targets = new[] { at("VideoBtn") } },
                new TourStep { Title = "2. Press the magic button", Text = "It makes finished subtitles by itself: the words, a color for each person, songs with \u266A, screaming in ALL CAPS, and sounds like [door slams]. It works for one video or a whole folder. The first time it downloads what it needs.\n\nAfterwards it asks you about the words it wasn't sure of.", Targets = new[] { at("MagicBtn") } },
                new TourStep { Title = "Or choose more yourself", Text = "Speech to text has all the choices for listening to a video. For a music video, click Song: it lights up each word when it is sung.\n\nDid it hear something wrong? Click the subtitle with the right mouse button and choose Listen again.", Targets = new[] { at("SpeechBtn"), at("SongBtn") } },
                new TourStep { Title = "Or write them yourself", Text = "+ Add line makes a new subtitle where the video is now. All your subtitles are in this list. Click one to change it.", Targets = new[] { at("ListCard") } },
                new TourStep { Title = "3. Change the text", Text = "Here you write what the selected subtitle says. Select a word and click a color, and only that word gets it. Without a selection, the whole subtitle does.", Targets = new[] { at("Rich"), at("Palette"), at("FormatBar") } },
                new TourStep { Title = "4. Give it a look", Text = "Presets are ready-made looks with effects. You can save your own there too. The colored dots are for videos where many people talk: one color for each person.", Targets = new[] { at("PresetsBtn"), at("CrewBar") } },
                new TourStep { Title = "5. Check the times", Text = "Every block is a subtitle. Drag it to move it, and drag its ends to make it longer or shorter. The waves show where somebody talks. The strip at the bottom is the whole video.", Targets = new[] { at("TimelineCard") } },
                new TourStep { Title = "Let the app fix it", Text = "Fix finds everything that is wrong, like subtitles that overlap, blink away or are empty, and repairs it with one click. Sound words writes things like [door slams], and can find them in your video by itself.", Targets = new[] { at("SoundsBtn"), at("FixBtn") } },
                new TourStep { Title = "Who is talking, and is it right?", Text = "Names gives each person a look. Write \"Blitz: Hello\", or tell it who talks in your video, and it knows the voice next time. Spelling finds wrong words.", Targets = new[] { at("NamesBtn"), at("SpellBtn") } },
                new TourStep { Title = "6. Watch it", Text = "Press play and look. You can also drag a subtitle on the video to put it somewhere else. The arrows on the right show the video on the whole screen.", Targets = new[] { at("VideoCard") } },
                new TourStep { Title = "Other languages", Text = "Translate puts your subtitles into another language, with their colors and times. It can also make all languages at once and put them in a folder.", Targets = new[] { at("TranslateBtn") } },
                new TourStep { Title = "Talk over your video", Text = "Voiceover records your own voice while the video plays. Your subtitles show you what to say and when. Then you save the video with your voice in it, or only your voice.", Targets = new[] { at("VoiceBtn") } },
                new TourStep { Title = "7. Save your work", Text = "Save keeps everything, so you can go on tomorrow. The video comes back by itself when you open the file again.\n\nIf the app ever closes before you saved, it asks if you want your work back.", Targets = new[] { at("SaveBtn") } },
                new TourStep { Title = "8. Put it on YouTube", Text = "Click Export and then For YouTube. In YouTube Studio, open Subtitles, choose your video, click Add and Upload file, and pick With timing. The colors show on the video itself, not in Studio.", Targets = new[] { at("ExportBtn") } },
                new TourStep { Title = "That's all!", Text = "Ctrl+Z takes back anything you do, so just try things out.\n\nThere is more to find: Find, music notes, the mini player, and new looks for the app behind the gear, like liquid glass. Have fun!" }
            });
            Grid.SetRowSpan(_tour, 99);
            Panel.SetZIndex(_tour, 1000);
            ((Grid)_root).Children.Add(_tour);
            _tour.Closed += delegate
            {
                ((Grid)_root).Children.Remove(_tour);
                _tour = null;
                if (_tubeFrame != null) _tubeFrame.Visibility = Visibility.Visible;
                AppSettings.Set("tour", "1");
            };
        }
    }
}
