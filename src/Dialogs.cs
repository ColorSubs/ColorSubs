using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace YTColorSubtitles
{
    public class DarkWindow : Window
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        static DarkWindow()
        {
            TitleProperty.OverrideMetadata(typeof(DarkWindow), new FrameworkPropertyMetadata(string.Empty, null, (d, v) => Lang.T((string)v)));
        }

        public DarkWindow()
        {
            SetResourceReference(BackgroundProperty, "Bg");
            SetResourceReference(ForegroundProperty, "Text");
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Action paint = delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                int on = Look.IsLight ? 0 : 1, caption = Ui.Bg.B << 16 | Ui.Bg.G << 8 | Ui.Bg.R;
                try
                {
                    DwmSetWindowAttribute(h, 20, ref on, 4);
                    DwmSetWindowAttribute(h, 35, ref caption, 4);
                }
                catch (DllNotFoundException) { }
            };
            // The bar with the title belongs to Windows and has to be told about a new color.
            SourceInitialized += delegate { paint(); };
            Look.Changed += paint;
            Closed += delegate { Look.Changed -= paint; };
            Backdrop.Follow(this);
            Loaded += delegate
            {
                // Windows open with a short fade, unless animations are switched off.
                UIElement all = Content as UIElement;
                if (all != null && FancyLook.Motion)
                    all.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
            };
        }
    }

    public static class Dialog
    {
        /// <summary>Shows a message with buttons and returns the index of the one that was pressed, or -1 when it was closed.</summary>
        public static int Show(Window owner, string title, string text, params string[] buttons)
        {
            int result = -1;
            DarkWindow w = new DarkWindow { Title = title, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false };
            if (owner != null && owner.IsVisible) { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            StackPanel p = new StackPanel { Margin = new Thickness(22, 18, 22, 18), MaxWidth = 460 };
            p.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap });
            p.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 20 });
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
            for (int i = 0; i < buttons.Length; i++)
            {
                int n = i;
                Button b = new Button { Content = buttons[i], MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsDefault = i == 0, IsCancel = i == buttons.Length - 1 };
                if (i == 0) b.SetResourceReference(FrameworkElement.StyleProperty, "Primary");
                b.Click += delegate { result = n; w.Close(); };
                row.Children.Add(b);
            }
            p.Children.Add(row);
            w.Content = p;
            w.ShowDialog();
            return result;
        }
    }

    public static class Question
    {
        /// <summary>Asks for a short text. Returns null when it was cancelled. "problem" says why an answer can't be used, or null.</summary>
        public static string Ask(Window owner, string title, string text, string first, string button, Func<string, string> problem)
        {
            string result = null;
            DarkWindow w = new DarkWindow { Title = title, SizeToContent = SizeToContent.Height, Width = 400, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            StackPanel p = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            p.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
            p.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 20 });
            TextBox box = new TextBox { Text = first, MaxLength = 28, Margin = new Thickness(0, 12, 0, 0), FontSize = 14 };
            AutomationProperties.SetName(box, title);
            p.Children.Add(box);
            TextBlock why = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 0), MinHeight = 18 };
            why.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            p.Children.Add(why);
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            Button ok = new Button { Content = button, MinWidth = 84, IsDefault = true }, cancel = new Button { Content = "Cancel", MinWidth = 84, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
            ok.SetResourceReference(FrameworkElement.StyleProperty, "Primary");
            ok.Click += delegate
            {
                string bad = problem(box.Text);
                if (bad != null) { why.Text = bad; box.Focus(); return; }
                result = box.Text;
                w.Close();
            };
            cancel.Click += delegate { w.Close(); };
            box.TextChanged += delegate { why.Text = ""; };
            row.Children.Add(ok);
            row.Children.Add(cancel);
            p.Children.Add(row);
            w.Content = p;
            w.Loaded += delegate { box.Focus(); box.SelectAll(); };
            w.ShowDialog();
            return result;
        }
    }

    /// <summary>A small color chooser: quick colors, a shade square, a hue strip, a hex box and optional opacity.</summary>
    public class ColorPopup
    {
        public static readonly string[] Quick =
        {
            "#FFFFFF", "#FFE600", "#FF9F1C", "#FF3B3B", "#FF2D95", "#C653FF", "#7C5CFF", "#1E7BFF",
            "#00E5FF", "#00FFAA", "#5CFF5C", "#B6FF00", "#A0A0A0", "#000000"
        };

        private readonly Popup _popup;
        private readonly Border _square, _hueStrip, _now;
        private readonly Canvas _squareCanvas, _hueCanvas;
        private readonly Ellipse _dot;
        private readonly Rectangle _hueMark;
        private readonly TextBox _hex;
        private readonly Slider _opacity;
        private readonly FrameworkElement _opacityRow;
        private readonly Button _reset;
        private readonly TextBlock _opacityText;
        private double _h, _s, _v;
        private byte _a = 255;
        private bool _updating;
        private Action<Color> _changed;
        private Action _resetAction;

        public ColorPopup()
        {
            StackPanel root = new StackPanel { Width = 236 };
            UniformGrid quick = new UniformGrid { Columns = 7, Height = 58, Margin = new Thickness(0, 0, -4, 6) };
            foreach (string q in Quick)
            {
                Color c = Ui.Hex(q);
                Button b = new Button { Background = Ui.Brush(c), Margin = new Thickness(0, 0, 4, 4) };
                b.SetResourceReference(FrameworkElement.StyleProperty, "Swatch");
                AutomationProperties.SetName(b, q);
                b.Click += delegate { Set(Color.FromArgb(_a, c.R, c.G, c.B), true); };
                quick.Children.Add(b);
            }
            root.Children.Add(quick);

            _dot = new Ellipse { Width = 14, Height = 14, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
            _squareCanvas = new Canvas { ClipToBounds = true };
            _squareCanvas.Children.Add(_dot);
            Grid layers = new Grid();
            layers.Children.Add(new Rectangle { Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) });
            layers.Children.Add(new Rectangle { Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) });
            layers.Children.Add(_squareCanvas);
            _square = new Border { Height = 130, Child = layers, Cursor = Cursors.Cross };
            Track(_square, p => { _s = p.X; _v = 1 - p.Y; Emit(); });
            root.Children.Add(_square);

            _hueMark = new Rectangle { Width = 5, Height = 18, Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1, IsHitTestVisible = false };
            _hueCanvas = new Canvas();
            _hueCanvas.Children.Add(_hueMark);
            GradientStopCollection stops = new GradientStopCollection();
            for (int i = 0; i <= 6; i++) stops.Add(new GradientStop(Util.FromHsv(i == 6 ? 0 : i * 60, 1, 1), i / 6.0));
            _hueStrip = new Border { Height = 18, Margin = new Thickness(0, 8, 0, 0), Background = new LinearGradientBrush(stops, 0), Child = _hueCanvas, Cursor = Cursors.SizeWE };
            Track(_hueStrip, p => { _h = Math.Min(359.9, p.X * 360); if (_s < 0.02) _s = 1; if (_v < 0.02) _v = 1; Emit(); });
            root.Children.Add(_hueStrip);

            DockPanel op = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            op.Children.Add(new TextBlock { Text = "Opacity", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            _opacityText = new TextBlock { Width = 38, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(_opacityText, Dock.Right);
            op.Children.Add(_opacityText);
            _opacity = new Slider { Minimum = 0, Maximum = 100 };
            AutomationProperties.SetName(_opacity, "Opacity");
            _opacity.ValueChanged += delegate { if (!_updating) { _a = (byte)Math.Round(_opacity.Value * 2.55); Emit(); } };
            op.Children.Add(_opacity);
            _opacityRow = op;
            root.Children.Add(op);

            DockPanel bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            _now = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(4), BorderBrush = Ui.Brush(Ui.Hex("#777777")), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 6, 0) };
            bottom.Children.Add(_now);
            _reset = new Button { Content = "Style color", ToolTip = "Go back to the color of the style" };
            DockPanel.SetDock(_reset, Dock.Right);
            _reset.Click += delegate { if (_resetAction != null) _resetAction(); _popup.IsOpen = false; };
            bottom.Children.Add(_reset);
            _hex = new TextBox { Margin = new Thickness(0, 0, 6, 0), MaxLength = 7 };
            AutomationProperties.SetName(_hex, "Hex color");
            _hex.TextChanged += delegate
            {
                Color c;
                if (!_updating && _hex.Text.Trim('#', ' ').Length == 6 && Util.TryHtml(_hex.Text, out c)) Set(Color.FromArgb(_a, c.R, c.G, c.B), true);
            };
            _hex.KeyDown += (o, e) => { if (e.Key == Key.Enter) { _popup.IsOpen = false; e.Handled = true; } };
            bottom.Children.Add(_hex);
            root.Children.Add(bottom);

            Border frame = new Border { Child = root, Padding = new Thickness(12), CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), };
            frame.SetResourceReference(Border.BorderBrushProperty, "Line");
            frame.SetResourceReference(Border.BackgroundProperty, "Panel");
            frame.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            _popup = new Popup { Child = frame, AllowsTransparency = true, StaysOpen = false, Placement = PlacementMode.Bottom, VerticalOffset = 4 };
            frame.PreviewKeyDown += (o, e) => { if (e.Key == Key.Escape) { _popup.IsOpen = false; e.Handled = true; } };
            _square.SizeChanged += delegate { PlaceMarks(); };
        }

        private static void Track(FrameworkElement el, Action<Point> act)
        {
            Action<MouseEventArgs> go = e =>
            {
                Point p = e.GetPosition(el);
                act(new Point(Math.Max(0, Math.Min(1, p.X / el.ActualWidth)), Math.Max(0, Math.Min(1, p.Y / el.ActualHeight))));
            };
            el.MouseLeftButtonDown += (o, e) => { el.CaptureMouse(); go(e); e.Handled = true; };
            el.MouseMove += (o, e) => { if (el.IsMouseCaptured) go(e); };
            el.MouseLeftButtonUp += (o, e) => { el.ReleaseMouseCapture(); };
        }

        public void Open(UIElement target, Color current, bool opacity, Action<Color> changed, string resetLabel, Action reset)
        {
            _popup.IsOpen = false;
            _changed = null;
            _a = opacity ? current.A : (byte)255;
            _opacityRow.Visibility = opacity ? Visibility.Visible : Visibility.Collapsed;
            _reset.Visibility = reset != null ? Visibility.Visible : Visibility.Collapsed;
            _reset.Content = resetLabel ?? "Style color";
            _resetAction = reset;
            Set(current, false);
            _changed = changed;
            _popup.PlacementTarget = target;
            _popup.IsOpen = true;
        }

        private Color Current { get { Color c = Util.FromHsv(_h, _s, _v); return Color.FromArgb(_a, c.R, c.G, c.B); } }

        private void Set(Color c, bool emit)
        {
            double h;
            Util.ToHsv(c, out h, out _s, out _v);
            if (_s > 0 && _v > 0) _h = h;
            Refresh(c);
            if (emit && _changed != null) _changed(Color.FromArgb(_a, c.R, c.G, c.B));
        }

        private void Emit()
        {
            Color c = Current;
            Refresh(c);
            if (_changed != null) _changed(c);
        }

        private void Refresh(Color c)
        {
            _updating = true;
            _square.Background = Ui.Brush(Util.FromHsv(_h, 1, 1));
            _now.Background = Ui.Brush(Util.Solid(c));
            if (!_hex.IsKeyboardFocused) _hex.Text = Util.Html(c);
            _opacity.Value = _a / 2.55;
            _opacityText.Text = Math.Round(_a / 2.55).ToString(Util.Inv) + "%";
            PlaceMarks();
            _updating = false;
        }

        private void PlaceMarks()
        {
            double w = _square.ActualWidth > 0 ? _square.ActualWidth : 236;
            Canvas.SetLeft(_dot, _s * w - 7);
            Canvas.SetTop(_dot, (1 - _v) * 130 - 7);
            Canvas.SetLeft(_hueMark, _h / 360 * w - 2.5);
        }
    }

    /// <summary>Creates, changes and deletes styles, with the same converter-backed preview as the main window.</summary>
    public class StyleWindow : DarkWindow
    {
        private readonly SubDoc _doc;
        private readonly SubDoc _demo = new SubDoc();
        private readonly Dictionary<SubStyle, string> _original = new Dictionary<SubStyle, string>();
        private readonly SubStyle _base;
        private readonly ListBox _list = new ListBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        private readonly TextBox _name = new TextBox();
        private readonly ComboBox _font = new ComboBox(), _size = new ComboBox();
        private readonly ToggleButton _b = new ToggleButton { Content = "B", FontWeight = FontWeights.Bold }, _i = new ToggleButton { Content = "I", FontStyle = FontStyles.Italic },
                                      _u = new ToggleButton { Content = new TextBlock { Text = "U", TextDecorations = TextDecorations.Underline } };
        private readonly Button _text = new Button(), _edge = new Button(), _box = new Button(), _delete = new Button { Content = "Delete" };
        private readonly CheckBox _boxOn = new CheckBox { Content = "Show a box" };
        private readonly Dictionary<EdgeType, CheckBox> _edges = new Dictionary<EdgeType, CheckBox>();
        private readonly Dictionary<int, ToggleButton> _align;
        private readonly PreviewView _preview = new PreviewView { IsHitTestVisible = false };
        private readonly ColorPopup _picker = new ColorPopup();
        private bool _loading;

        /// <summary>The edited styles, and for each one the name it had before (null for new styles).</summary>
        public List<SubStyle> Result { get { return _demo.Styles; } }
        public Dictionary<SubStyle, string> OriginalNames { get { return _original; } }

        public StyleWindow(SubDoc doc, string selected)
        {
            _doc = doc;
            Title = "Styles";
            Width = 860; Height = 640; MinWidth = 760; MinHeight = 560;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _demo.ResX = doc.ResX; _demo.ResY = doc.ResY;
            foreach (SubStyle s in doc.Styles)
            {
                SubStyle c = s.Clone();
                _demo.Styles.Add(c);
                _original[c] = s.Name;
            }
            _base = _demo.BaseStyle;

            Grid root = new Grid { Margin = new Thickness(12) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            root.ColumnDefinitions.Add(new ColumnDefinition());

            DockPanel left = new DockPanel { Background = Ui.Brush(Ui.Panel) };
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
            Button add = new Button { Content = "+ New style" };
            add.Click += delegate { AddStyle(); };
            _delete.Margin = new Thickness(6, 0, 0, 0);
            _delete.Click += delegate { DeleteStyle(); };
            buttons.Children.Add(add);
            buttons.Children.Add(_delete);
            DockPanel.SetDock(buttons, Dock.Bottom);
            left.Children.Add(buttons);
            AutomationProperties.SetName(_list, "Styles");
            left.Children.Add(_list);
            root.Children.Add(left);

            DockPanel right = new DockPanel();
            Grid.SetColumn(right, 2);
            StackPanel ok = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            Button save = new Button { Content = "Save styles", IsDefault = true };
            save.SetResourceReference(StyleProperty, "Primary");
            save.Click += delegate { DialogResult = true; };
            ok.Children.Add(save);
            ok.Children.Add(new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(8, 0, 0, 0) });
            DockPanel.SetDock(ok, Dock.Bottom);
            right.Children.Add(ok);

            Grid stage = new Grid { Height = 170, Margin = new Thickness(0, 0, 0, 12), ClipToBounds = true, Background = new LinearGradientBrush(Ui.Hex("#6D7F90"), Ui.Hex("#2A3038"), 45) };
            // The caption is drawn as if the video were much taller than this strip, which makes it large and keeps it centered.
            _preview.Margin = new Thickness(0, -220, 0, -220);
            stage.Children.Add(_preview);
            DockPanel.SetDock(stage, Dock.Top);
            right.Children.Add(stage);

            Grid form = new Grid();
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            form.ColumnDefinitions.Add(new ColumnDefinition());
            int row = 0;
            Action<string, FrameworkElement> addRow = (label, el) =>
            {
                form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock t = new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 0) };
                Grid.SetRow(t, row);
                form.Children.Add(t);
                el.Margin = new Thickness(0, 0, 0, 10);
                Grid.SetRow(el, row++);
                Grid.SetColumn(el, 1);
                form.Children.Add(el);
            };
            AutomationProperties.SetName(_name, "Style name");
            AutomationProperties.SetName(_font, "Font");
            AutomationProperties.SetName(_size, "Text size");
            addRow("Name", _name);
            foreach (string f in Ui.AllFonts) _font.Items.Add(f);
            _font.Width = 170; _size.Width = 86;
            addRow("Text", Row(_text, _b, _i, _u, _font, _size));
            foreach (KeyValuePair<EdgeType, string> kv in new[]
            {
                new KeyValuePair<EdgeType, string>(EdgeType.Glow, "Outline glow"), new KeyValuePair<EdgeType, string>(EdgeType.Soft, "Soft shadow"),
                new KeyValuePair<EdgeType, string>(EdgeType.Hard, "Hard shadow"), new KeyValuePair<EdgeType, string>(EdgeType.Bevel, "Bevel")
            })
            {
                CheckBox c = new CheckBox { Content = kv.Value, Margin = new Thickness(0, 0, 8, 0) };
                c.Click += delegate { ApplyLook(); };
                _edges[kv.Key] = c;
            }
            addRow("Edge", Row(_edge, _edges[EdgeType.Glow], _edges[EdgeType.Soft], _edges[EdgeType.Hard], _edges[EdgeType.Bevel]));
            addRow("Box", Row(_box, _boxOn));
            UniformGrid align;
            _align = MakeAlignGrid(out align, n => { if (Cur != null) { Cur.Alignment = n; Changed(); } });
            align.HorizontalAlignment = HorizontalAlignment.Left;
            addRow("Position", align);
            right.Children.Add(new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            root.Children.Add(right);
            Content = root;

            _list.SelectionChanged += delegate { LoadForm(); };
            _name.LostFocus += delegate { Rename(); };
            _font.SelectionChanged += delegate { if (!_loading && Cur != null) { Cur.Font = (string)_font.SelectedItem; Changed(); } };
            _size.SelectionChanged += delegate { if (!_loading && Cur != null) { Cur.Size = Math.Round(_base.Size * Util.ParseNum(((string)_size.SelectedItem).TrimEnd('%'), 100) / 100, 2); Changed(); } };
            _b.Click += delegate { if (Cur != null) { Cur.Bold = _b.IsChecked == true; Changed(); } };
            _i.Click += delegate { if (Cur != null) { Cur.Italic = _i.IsChecked == true; Changed(); } };
            _u.Click += delegate { if (Cur != null) { Cur.Underline = _u.IsChecked == true; Changed(); } };
            _boxOn.Click += delegate { ApplyLook(); };
            _text.Click += delegate { if (Cur != null) _picker.Open(_text, Cur.Primary, true, c => { Cur.Primary = c; Changed(); }, null, null); };
            _edge.Click += delegate
            {
                if (Cur == null) return;
                _picker.Open(_edge, Cur.EdgeColor, false, c =>
                {
                    Cur.SetLook(Cur.Edge == EdgeType.None ? EdgeType.Glow : Cur.Edge, c, Cur.HasBox, Cur.BoxColor);
                    Changed();
                }, null, null);
            };
            _box.Click += delegate { if (Cur != null) _picker.Open(_box, Cur.BoxColor, true, c => { Cur.SetLook(Cur.Edge, Cur.EdgeColor, true, c); Changed(); }, null, null); };
            _preview.SizeChanged += delegate { ShowPreview(); };
            Fill(_demo.Styles.FirstOrDefault(s => s.Name == selected) ?? _demo.Styles[0]);
        }

        private static FrameworkElement Row(params FrameworkElement[] items)
        {
            WrapPanel p = new WrapPanel();
            foreach (FrameworkElement e in items)
            {
                e.Margin = new Thickness(0, 0, 6, 4);
                p.Children.Add(e);
            }
            return p;
        }

        public static Dictionary<int, ToggleButton> MakeAlignGrid(out UniformGrid grid, Action<int> picked)
        {
            grid = new UniformGrid { Rows = 3, Columns = 3, Width = 96, Height = 78 };
            return FillAlignGrid(grid, picked);
        }

        public static Dictionary<int, ToggleButton> FillAlignGrid(UniformGrid grid, Action<int> picked)
        {
            string[] names = { "Bottom left", "Bottom center", "Bottom right", "Middle left", "Center", "Middle right", "Top left", "Top center", "Top right" };
            Dictionary<int, ToggleButton> map = new Dictionary<int, ToggleButton>();
            foreach (int n in new[] { 7, 8, 9, 4, 5, 6, 1, 2, 3 })
            {
                int k = n;
                ToggleButton t = new ToggleButton { MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(1), ToolTip = names[n - 1], Content = new Ellipse { Width = 6, Height = 6, Fill = Ui.Brush(Ui.Hex("#9A9A9A")) } };
                AutomationProperties.SetName(t, names[n - 1]);
                t.Click += delegate { picked(k); foreach (KeyValuePair<int, ToggleButton> kv in map) kv.Value.IsChecked = kv.Key == k; };
                map[n] = t;
                grid.Children.Add(t);
            }
            return map;
        }

        private SubStyle Cur { get { ListBoxItem i = _list.SelectedItem as ListBoxItem; return i == null ? null : (SubStyle)i.Tag; } }

        public static TextBlock Sample(SubStyle s)
        {
            Color c = Util.Solid(s.Primary);
            if (Look.IsLight ? Util.Luma(c) > 0.55 : Util.Luma(c) < 0.38) c = Ui.Text;
            return new TextBlock { Text = s.Name, Foreground = Ui.Brush(c), FontWeight = s.Bold ? FontWeights.SemiBold : FontWeights.Normal, FontStyle = s.Italic ? FontStyles.Italic : FontStyles.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        }

        private void Fill(SubStyle select)
        {
            _loading = true;
            _list.Items.Clear();
            foreach (SubStyle s in _demo.Styles)
            {
                ListBoxItem i = new ListBoxItem { Content = Sample(s), Tag = s };
                _list.Items.Add(i);
                if (s == select) _list.SelectedItem = i;
            }
            _loading = false;
            LoadForm();
        }

        private static StackPanel SwatchLabel(Color c, string text)
        {
            StackPanel p = new StackPanel { Orientation = Orientation.Horizontal };
            p.Children.Add(new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(3), Background = Ui.Brush(c), BorderBrush = Ui.Brush(Ui.Hex("#8A8A8A")), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 6, 0) });
            p.Children.Add(new TextBlock { Text = text });
            return p;
        }

        private void LoadForm()
        {
            SubStyle s = Cur;
            if (_loading || s == null) return;
            _loading = true;
            bool isBase = s == _base;
            _name.Text = s.Name;
            _name.IsEnabled = !isBase;
            _delete.IsEnabled = !isBase;
            _size.IsEnabled = !isBase;
            _size.ToolTip = isBase ? "This style sets YouTube's normal text size, so it is always 100%." : "Size compared with the " + _base.Name + " style";
            ToolTipService.SetShowOnDisabled(_size, true);
            _font.SelectedItem = Ui.YouTubeFont(s.Font);
            SetSize(_size, s.Size / _base.Size * 100);
            _b.IsChecked = s.Bold; _i.IsChecked = s.Italic; _u.IsChecked = s.Underline;
            foreach (KeyValuePair<EdgeType, CheckBox> kv in _edges) kv.Value.IsChecked = (s.Edge & kv.Key) != 0;
            _boxOn.IsChecked = s.HasBox;
            foreach (KeyValuePair<int, ToggleButton> kv in _align) kv.Value.IsChecked = kv.Key == s.Alignment;
            _loading = false;
            Changed();
        }

        public static void SetSize(ComboBox box, double percent)
        {
            string text = Math.Round(percent).ToString(Util.Inv) + "%";
            List<string> items = new List<string> { "75%", "100%", "125%", "150%", "175%", "200%", "250%", "300%" };
            if (!items.Contains(text)) items.Add(text);
            box.Items.Clear();
            foreach (string i in items.OrderBy(x => Util.ParseNum(x.TrimEnd('%'), 0))) box.Items.Add(i);
            box.SelectedItem = text;
        }

        private void ApplyLook()
        {
            if (Cur == null) return;
            EdgeType e = EdgeType.None;
            foreach (KeyValuePair<EdgeType, CheckBox> kv in _edges) if (kv.Value.IsChecked == true) e |= kv.Key;
            Cur.SetLook(e, Cur.EdgeColor, _boxOn.IsChecked == true, Cur.BoxColor);
            Changed();
        }

        private void Changed()
        {
            SubStyle s = Cur;
            if (s == null) return;
            _text.Content = SwatchLabel(s.Primary, "Text");
            _edge.Content = SwatchLabel(s.EdgeColor, "Edge");
            _box.Content = SwatchLabel(s.BoxColor, "Box");
            foreach (KeyValuePair<EdgeType, CheckBox> kv in _edges) kv.Value.IsChecked = (s.Edge & kv.Key) != 0;
            _boxOn.IsChecked = s.HasBox;
            ((ListBoxItem)_list.SelectedItem).Content = Sample(s);
            ShowPreview();
        }

        private void ShowPreview()
        {
            if (Cur == null) return;
            _demo.Lines.Clear();
            _demo.Add(0, 5000, Cur.Name, "{\\an5\\pos(" + Util.Num(_demo.ResX / 2.0) + "," + Util.Num(_demo.ResY / 2.0) + ")}Your subtitle\\Nlooks like this");
            try { _preview.SetLines(YouTubeConverter.Preview(YouTubeConverter.Prepare(_demo, _demo.Lines))); }
            catch (Exception) { _preview.SetLines(null); }
            _preview.Time = 1000;
        }

        private void Rename()
        {
            SubStyle s = Cur;
            if (s == null || s == _base || _name.Text.Trim() == s.Name) return;
            string old = s.Name;
            s.Name = "";
            s.Name = string.IsNullOrWhiteSpace(_name.Text) ? old : _demo.UniqueStyleName(_name.Text);
            _name.Text = s.Name;
            Changed();
        }

        private void AddStyle()
        {
            SubStyle s = (Cur ?? _base).Clone();
            s.Name = _demo.UniqueStyleName("New style");
            _demo.Styles.Add(s);
            _original[s] = null;
            Fill(s);
            _name.Focus();
            _name.SelectAll();
        }

        private void DeleteStyle()
        {
            SubStyle s = Cur;
            if (s == null || s == _base) return;
            int uses = _original[s] == null ? 0 : _doc.Lines.Count(l => l.Style == _original[s]);
            if (uses > 0 && Dialog.Show(this, "Delete \"" + s.Name + "\"?", uses + (uses == 1 ? " line uses" : " lines use") + " this style and will switch to " + _base.Name + ".", "Delete", "Cancel") != 0) return;
            int at = _demo.Styles.IndexOf(s);
            _demo.Styles.Remove(s);
            _original.Remove(s);
            Fill(_demo.Styles[Math.Min(at, _demo.Styles.Count - 1)]);
        }
    }
}
