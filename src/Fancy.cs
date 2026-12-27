using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace YTColorSubtitles
{
    /// <summary>
    /// The colored light behind the panels. It stands still, except while a video plays: then it moves and gets brighter with the sound.
    /// Only the colors of its brushes change, so nothing has to be laid out or drawn again.
    /// </summary>
    public class LightView : FrameworkElement
    {
        private readonly RadialGradientBrush[] _spots = new RadialGradientBrush[4];
        private static readonly double[] X = { 0.06, 0.95, 0.62, 0.3 }, Y = { 0.02, 0.12, 1.02, 0.7 }, Size = { 0.42, 0.4, 0.5, 0.34 }, Strength = { 1, 0.85, 0.8, 0.5 };

        public static readonly DependencyProperty EnergyProperty = DependencyProperty.Register("Energy", typeof(double), typeof(LightView), new PropertyMetadata(0.0, (o, e) => ((LightView)o).Update()));
        /// <summary>0 is calm, 1 is the loudest sound.</summary>
        public double Energy { get { return (double)GetValue(EnergyProperty); } set { SetValue(EnergyProperty, value); } }
        /// <summary>Moves the lights around their places, in seconds of the video.</summary>
        public double Time;

        public LightView() { IsHitTestVisible = false; }

        public void SetColors(Color accent, Color second, bool light, double strength)
        {
            double h, s, v;
            Util.ToHsv(accent, out h, out s, out v);
            Color[] colors = { accent, second, Util.FromHsv((h + 215) % 360, Math.Min(1, s * 0.8), Math.Max(0.6, v * 0.85)), Util.FromHsv((h + 300) % 360, s * 0.8, v) };
            for (int i = 0; i < _spots.Length; i++)
            {
                byte a = (byte)Math.Min(255, (light ? 70 : 74) * Strength[i] * strength);
                RadialGradientBrush b = new RadialGradientBrush { RadiusX = Size[i], RadiusY = Size[i] * 1.25 };
                // Several steps, because a plain fade from color to nothing has a visible edge.
                foreach (double[] step in new[] { new[] { 0, 1.0 }, new[] { 0.35, 0.62 }, new[] { 0.65, 0.22 }, new[] { 1, 0.0 } })
                    b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(a * step[1]), colors[i].R, colors[i].G, colors[i].B), step[0]));
                _spots[i] = b;
            }
            Update();
            InvalidateVisual();
        }

        public void Update()
        {
            for (int i = 0; i < _spots.Length; i++)
            {
                if (_spots[i] == null) continue;
                double turn = Time * (0.35 + 0.08 * i) + i * 1.7, wide = 0.05 * Math.Min(1, Time);
                _spots[i].Center = _spots[i].GradientOrigin = new Point(X[i] + Math.Sin(turn) * wide, Y[i] + Math.Cos(turn * 0.8) * wide);
                _spots[i].Opacity = 0.62 + 0.38 * Energy;
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            foreach (RadialGradientBrush b in _spots) if (b != null) dc.DrawRectangle(b, null, new Rect(0, 0, ActualWidth, ActualHeight));
        }
    }

    /// <summary>The glow and motion of the main window. All of it can be switched off in the settings.</summary>
    public class FancyLook
    {
        /// <summary>The choice from the settings.</summary>
        public static bool On
        {
            // Asked for every picture of a video, so the file is only read once.
            get { return !Surface.Now.Quiet && (_on ?? (_on = AppSettings.Get("fancy", "1") == "1")).Value; }
            set
            {
                _on = value;
                AppSettings.Set("fancy", value ? "1" : "0");
                // Somebody who switches the glow on wants to see it.
                if (value && Surface.Now.Quiet) Surface.Now = Surface.All.First(s => s.Name == "Normal"); else Look.Apply(Look.Background, Look.Accent);
            }
        }
        private static bool? _on;

        public const double Weakest = 0.2, Strongest = 1.8;
        private static double? _strength;
        /// <summary>How strong the glow is. 1 is normal, and 0 means that it is switched off.</summary>
        public static double Strength
        {
            get
            {
                if (!On) return 0;
                if (_strength == null) _strength = Math.Max(Weakest, Math.Min(Strongest, Util.ParseNum(AppSettings.Get("glow", "100"), 100) / 100));
                return _strength.Value;
            }
            set { _strength = Math.Max(Weakest, Math.Min(Strongest, value)); AppSettings.Set("glow", Math.Round(_strength.Value * 100).ToString(Util.Inv)); }
        }

        private static bool _colorRead;
        private static Color? _color;
        /// <summary>A color of its own for the light, or null for the color of the buttons.</summary>
        public static Color? OwnColor
        {
            get
            {
                Color c;
                if (!_colorRead) { _color = Util.TryHtml(AppSettings.Get("glowcolor", ""), out c) ? c : (Color?)null; _colorRead = true; }
                return _color;
            }
            set { _color = value; _colorRead = true; AppSettings.Set("glowcolor", value == null ? "" : Look.Text(value.Value)); }
        }

        public static Color LightColor { get { return OwnColor ?? Look.Accent; } }

        // The three things the light does, each with a switch. They are kept here, because the player asks for them all the time.
        private static readonly Dictionary<string, bool> Parts = new Dictionary<string, bool>();
        private static bool Part(string name)
        {
            bool on;
            if (!Parts.TryGetValue(name, out on)) Parts[name] = on = AppSettings.Get(name, "1") == "1";
            return on;
        }
        private static void SetPart(string name, bool on) { Parts[name] = on; AppSettings.Set(name, on ? "1" : "0"); Look.Apply(Look.Background, Look.Accent); }

        public static void Reset()
        {
            Strength = 1;
            OwnColor = null;
            foreach (string part in new[] { "glowsound", "glowvideo", "glowmouse" }) { Parts[part] = true; AppSettings.Set(part, "1"); }
            On = true;
        }

        public static bool WithSound { get { return Part("glowsound"); } set { SetPart("glowsound", value); } }
        public static bool AroundVideo { get { return Part("glowvideo"); } set { SetPart("glowvideo", value); } }
        public static bool AtMouse { get { return Part("glowmouse"); } set { SetPart("glowmouse", value); } }
        private static bool Moves { get { return On && Motion; } }

        private static string _motion;
        /// <summary>Whether panels slide in and colors change softly. Like in Windows, until somebody chooses it for this app.</summary>
        public static bool Motion
        {
            get
            {
                if (_motion == null) _motion = AppSettings.Get("motion", "");
                return _motion.Length > 0 ? _motion == "1" : SystemParameters.ClientAreaAnimation;
            }
            set
            {
                _motion = value ? "1" : "0";
                AppSettings.Set("motion", _motion);
                if (value && SwitchedOn != null) SwitchedOn();
            }
        }
        /// <summary>Raised when the motion is switched on, to show right away what it does.</summary>
        public static event Action SwitchedOn;

        private readonly Grid _root;
        private readonly Rectangle _line;
        private readonly Panel _video;
        private readonly LightView _light = new LightView();
        private readonly Rectangle _glow = new Rectangle { Height = 7, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 10, 0), IsHitTestVisible = false, Effect = new BlurEffect { Radius = 9 } };
        private readonly List<Border> _cards = new List<Border>();
        private readonly List<RadialGradientBrush> _rims = new List<RadialGradientBrush>();
        private readonly TranslateTransform _flow = new TranslateTransform();
        private readonly RadialGradientBrush _around = new RadialGradientBrush { RadiusX = 0.8, RadiusY = 0.8 };
        private readonly Color _dark = Ui.Hex("#161618");
        private double _energy, _last;
        private Color? _shown;

        /// <param name="line">The line with the colors of the people, under the toolbar.</param>
        /// <param name="video">The area around the video picture.</param>
        public FancyLook(Grid root, Rectangle line, Panel video)
        {
            _root = root;
            _line = line;
            _video = video;
            Grid.SetRowSpan(_light, 99);
            root.Children.Insert(0, _light);
            root.Children.Insert(root.Children.IndexOf(line), _glow);
            _around.GradientStops.Add(new GradientStop(_dark, 0.35));
            _around.GradientStops.Add(new GradientStop(_dark, 1));
            root.PreviewMouseMove += (o, e) => { if (On && AtMouse) Follow(e); };
            root.MouseLeave += delegate { Follow(null); };
        }

        /// <summary>Paints everything in the colors of the theme.</summary>
        public void NewColors()
        {
            bool on = On;
            _light.Visibility = _glow.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            Color mine = LightColor;
            Surface made = Surface.Now;
            _light.SetColors(mine, OwnColor == null ? Look.Second(mine) : Look.Next(mine), Look.IsLight, Strength * made.Light);
            if (made.Light == 0) _light.Visibility = Visibility.Collapsed;
            if (_cards.Count == 0) Find(_root);
            _rims.Clear();
            foreach (Border c in _cards)
            {
                if (!on || made.OwnEdges) { c.ClearValue(Border.BorderBrushProperty); continue; }
                RadialGradientBrush rim = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, RadiusX = 300, RadiusY = 300, Center = new Point(-900, -900), GradientOrigin = new Point(-900, -900) };
                if (made.WhiteEdges)
                {
                    // Glass shines white where the light of the mouse falls on its edge.
                    double k = made.Card > 16 ? 1 : 0.6;
                    foreach (double[] stop in new[] { new[] { 0, 0.9 }, new[] { 0.3, 0.46 }, new[] { 1, 0.24 } })
                        rim.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * Math.Min(1, stop[1] * k + (Look.IsLight ? 0.25 : 0))), 255, 255, 255), stop[0]));
                    c.BorderBrush = rim;
                    _rims.Add(rim);
                    continue;
                }
                rim.GradientStops.Add(new GradientStop(Ui.Mix(Ui.Border, Ui.Mix(mine, Look.IsLight ? Colors.Black : Colors.White, 0.25), Math.Min(1, 0.3 + 0.7 * Strength)), 0));
                rim.GradientStops.Add(new GradientStop(Ui.Mix(Ui.Border, mine, Math.Min(0.8, 0.45 * Strength)), 0.4));
                rim.GradientStops.Add(new GradientStop(Ui.Mix(Ui.Border, mine, Math.Min(0.3, 0.08 * Strength)), 1));
                c.BorderBrush = rim;
                _rims.Add(rim);
            }
            if (on)
            {
                // The same colors as the line has in the theme, but without an end, so they can go around.
                LinearGradientBrush flow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0), SpreadMethod = GradientSpreadMethod.Repeat, RelativeTransform = _flow };
                string[] colors = { "#E0402F", "#FF7A1F", "#99FF33", "#33B5FF", "#FF5FA2", "#E0402F" };
                for (int i = 0; i < colors.Length; i++) flow.GradientStops.Add(new GradientStop(Ui.Hex(colors[i]), i / (double)(colors.Length - 1)));
                LinearGradientBrush ends = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
                ends.GradientStops.Add(new GradientStop(Colors.Transparent, 0)); ends.GradientStops.Add(new GradientStop(Colors.White, 0.12));
                ends.GradientStops.Add(new GradientStop(Colors.White, 0.88)); ends.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
                _line.Fill = _glow.Fill = flow;
                _line.OpacityMask = _glow.OpacityMask = ends;
                _video.Background = _around;
            }
            else
            {
                _line.SetResourceReference(Shape.FillProperty, made.Quiet ? "Line" : "People");
                _line.OpacityMask = null;
                _video.Background = Ui.Brush(_dark);
            }
            _glow.Opacity = Math.Min(1, 0.3 * Strength);
            Around(_shown);
            if (!Look.ShowLine) _glow.Visibility = Visibility.Collapsed;
        }

        public void HideLine() { _glow.Visibility = Visibility.Collapsed; }

        private void Find(DependencyObject from)
        {
            object card = _root.TryFindResource("Card");
            foreach (DependencyObject c in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
            {
                Border b = c as Border;
                if (b != null && b.Style != null && b.Style == card) _cards.Add(b);
                else Find(c);
            }
        }

        public int Cards { get { return _cards.Count; } }

        /// <summary>The borders of the panels light up near the mouse.</summary>
        private void Follow(MouseEventArgs e)
        {
            for (int i = 0; i < _rims.Count; i++) _rims[i].Center = _rims[i].GradientOrigin = e == null ? new Point(-900, -900) : e.GetPosition(_cards[i]);
        }

        /// <summary>For every picture while the video plays.</summary>
        public void Play(double ms, SoundWave sound)
        {
            if (!On || !WithSound) return;
            // Slow light doesn't need every picture.
            if (ms > _last && ms < _last + 32) return;
            _last = ms;
            double peak = 0, loud = 0;
            if (sound != null) sound.Read(ms - 30, ms + 50, out peak, out loud);
            // Quick to light up, slow to go dark, like a real lamp.
            double want = Math.Min(1, loud * 1.5);
            _energy += (want - _energy) * (want > _energy ? 0.55 : 0.13);
            _light.BeginAnimation(LightView.EnergyProperty, null);
            _light.Time = ms / 1000;
            if (Math.Abs(_light.Energy - _energy) < 0.0001) _light.Update(); else _light.Energy = _energy;
            _flow.X = -(ms / 7000) % 1;
            _glow.Opacity = Math.Min(1, (0.3 + 0.7 * _energy) * Strength);
        }

        public void Stop()
        {
            if (!On || _energy <= 0) return;
            _energy = 0;
            if (Moves) _light.BeginAnimation(LightView.EnergyProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(700)) { EasingFunction = new QuadraticEase() });
            else _light.Energy = 0;
            _glow.Opacity = Math.Min(1, 0.3 * Strength);
        }

        /// <summary>The light around the video takes the color of the subtitle that is on screen. Null is for none.</summary>
        public void Around(Color? color)
        {
            _shown = color;
            if (!On) return;
            if (!AroundVideo) color = null;
            Color near = color == null ? _dark : Ui.Mix(_dark, color.Value, Math.Min(0.75, 0.36 * Strength)), far = color == null ? _dark : Ui.Mix(_dark, color.Value, Math.Min(0.3, 0.1 * Strength));
            for (int i = 0; i < 2; i++)
            {
                Color to = i == 0 ? near : far;
                if (Moves) _around.GradientStops[i].BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(260)));
                else _around.GradientStops[i].Color = to;
            }
        }

        /// <summary>When the window opens, the panels come up one after another.</summary>
        public void Open()
        {
            if (!Moves) return;
            int n = 0;
            foreach (Border c in _cards)
            {
                Border card = c;
                TranslateTransform up = new TranslateTransform();
                card.RenderTransform = up;
                TimeSpan wait = TimeSpan.FromMilliseconds(55 * n++), time = TimeSpan.FromMilliseconds(420);
                DoubleAnimationUsingKeyFrames fade = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop }, move = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
                fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(wait)));
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(wait + time)));
                move.KeyFrames.Add(new DiscreteDoubleKeyFrame(18, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                move.KeyFrames.Add(new LinearDoubleKeyFrame(18, KeyTime.FromTimeSpan(wait)));
                move.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(wait + time), new CubicEase { EasingMode = EasingMode.EaseOut }));
                // Afterwards nothing is left of it, so the panels are as sharp and fast as without.
                move.Completed += delegate { card.RenderTransform = null; };
                card.BeginAnimation(UIElement.OpacityProperty, fade);
                up.BeginAnimation(TranslateTransform.YProperty, move);
            }
        }
    }
}
