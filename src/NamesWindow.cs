using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace YTColorSubtitles
{
    /// <summary>Who is who: a look for every name.</summary>
    public class NamesWindow : DarkWindow
    {
        private const string None = "No look";
        private readonly List<KeyValuePair<string, int>> _found;
        private readonly StackPanel _rows = new StackPanel();
        private readonly CheckBox _out = new CheckBox { Content = "Take the names out of the text", Margin = new Thickness(0, 6, 0, 2) };
        private readonly CheckBox _typing = new CheckBox { Content = "Also while I type, like \"Blitz: Hello\"", Margin = new Thickness(0, 6, 0, 2) };
        private readonly CheckBox _goOn = new CheckBox { Content = "Lines without a name belong to the name before them", Margin = new Thickness(0, 6, 0, 2) };
        private readonly TextBlock _hint = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 0, 0, 10) };
        private readonly Button _use = new Button { MinWidth = 96, IsDefault = true };

        public bool TakeOut { get { return _out.IsChecked == true; } }
        public bool GoOn { get { return _goOn.IsChecked == true; } }
        /// <summary>True when the looks have to be used in the file now.</summary>
        public bool Use { get; private set; }

        /// <summary>The new names of the people whose voices were heard in this video, by their old ones.</summary>
        public Dictionary<string, string> NewNames
        {
            get
            {
                return Rows.Where(r => r.Children.OfType<TextBox>().Any()).ToDictionary(r => (string)r.Tag, r =>
                {
                    string s = r.Children.OfType<TextBox>().First().Text.Trim().TrimEnd(':').Trim();
                    return s.Length == 0 ? (string)r.Tag : s;
                });
            }
        }

        private static string NameIn(DockPanel row)
        {
            TextBox t = row.Children.OfType<TextBox>().FirstOrDefault();
            string s = t == null ? "" : t.Text.Trim().TrimEnd(':').Trim();
            return s.Length > 0 ? s : (string)row.Tag;
        }

        private readonly SubDoc _doc;
        private readonly Action<HeardPerson, int> _play;

        /// <param name="play">Plays one of the places where somebody can be heard well.</param>
        public NamesWindow(SubDoc doc, Action<HeardPerson, int> play)
        {
            List<KeyValuePair<string, int>> found = Names.In(doc.Lines);
            _doc = doc;
            _play = play;
            _found = found;
            Title = "Names";
            Width = 480; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            MaxHeight = SystemParameters.WorkArea.Height;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _hint.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            _hint.Text = found.Any(f => doc.People.ContainsKey(f.Key)) ? "These people talk in your video. Play somebody, write the name, and choose the look. The app remembers the voices and knows them again in your next videos."
                : found.Count > 0 ? "These names are in front of your subtitles. Choose how each person looks. The app remembers it for all your videos."
                : "Write a name in front of a subtitle, like \"Blitz: Hello\", and it gets the look of that person. Add the people here, and the app remembers them for all your videos.";

            // Everybody who is new gets a color of their own to start with.
            int next = 0;
            foreach (KeyValuePair<string, int> n in found.Take(40))
            {
                NamedLook known = Names.Find(n.Key);
                string now = LookNow(n.Key);
                AddRow(n.Key, n.Value, known != null ? known.Look : now ?? (n.Value > 1 || found.Count < 8 ? CrewPreset.Auto(next++).StyleName : None));
            }
            foreach (NamedLook n in Names.All.Where(x => !found.Any(f => Names.Same(f.Key, x.Name)))) AddRow(n.Name, 0, n.Look);

            DockPanel more = new DockPanel { Margin = new Thickness(0, 6, 0, 8) };
            TextBox name = new TextBox { MaxLength = 24, ToolTip = "The name of another person" };
            AutomationProperties.SetName(name, "New name");
            Button add = new Button { Content = "+ Add a name", Margin = new Thickness(6, 0, 0, 0) };
            Action go = () =>
            {
                string s = name.Text.Trim().TrimEnd(':').Trim();
                if (s.Length == 0 || Rows.Any(r => Names.Same((string)r.Tag, s))) return;
                AddRow(s, 0, CrewPreset.Auto(_rows.Children.Count).StyleName);
                name.Text = "";
                Refresh();
            };
            add.Click += delegate { go(); };
            name.KeyDown += (o, e) => { if (e.Key == Key.Enter) { go(); e.Handled = true; } };
            DockPanel.SetDock(add, Dock.Right);
            more.Children.Add(add);
            more.Children.Add(name);

            _out.IsChecked = AppSettings.Get("namesout", "1") == "1";
            _typing.IsChecked = Typing;
            _goOn.IsChecked = AppSettings.Get("namesgoon", "0") == "1";
            _goOn.Visibility = found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Button close = new Button { Content = "Close", MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            _use.SetResourceReference(StyleProperty, "Primary");
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            buttons.Children.Add(_use);
            buttons.Children.Add(close);
            StackPanel root = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
            root.Children.Add(_hint);
            root.Children.Add(new ScrollViewer { Content = _rows, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            foreach (UIElement e in new UIElement[] { more, _out, _typing, _goOn, buttons }) root.Children.Add(e);
            Content = root;
            _use.Click += delegate { Use = _found.Count > 0; Close(); };
            close.Click += delegate { Close(); };
            Closing += delegate { Keep(); };
            Refresh();
        }

        /// <summary>Whether a known name works right when it is typed.</summary>
        public static bool Typing { get { return AppSettings.Get("namestyping", "1") == "1"; } }

        private IEnumerable<DockPanel> Rows { get { return _rows.Children.OfType<DockPanel>(); } }
        private static ComboBox Choice(DockPanel row) { return row.Children.OfType<ComboBox>().First(); }
        private static string LookOf(DockPanel row) { return (string)((ComboBoxItem)Choice(row).SelectedItem).Tag; }

        /// <summary>The look that most lines of somebody have in the file, when it is one of the looks to choose from.</summary>
        private string LookNow(string name)
        {
            IGrouping<string, string> most = _doc.Lines.Where(l => !l.IsComment && Names.Same(Names.Of(l) ?? "", name)).Select(l => l.Style).GroupBy(x => x).OrderByDescending(g => g.Count()).FirstOrDefault();
            return most != null && Names.Looks.Contains(most.Key) ? most.Key : null;
        }

        private void AddRow(string name, int count, string look)
        {
            DockPanel row = new DockPanel { Tag = name, Margin = new Thickness(0, 0, 6, 6) };
            ComboBox box = new ComboBox { Width = 190, MaxDropDownHeight = 420 };
            AutomationProperties.SetName(box, "Look of " + name);
            box.Items.Add(new ComboBoxItem { Content = None, Tag = None });
            foreach (string l in Names.Looks) box.Items.Add(new ComboBoxItem { Content = Sample(l), Tag = l });
            box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == look) ?? box.Items[0];
            box.SelectionChanged += delegate { Refresh(); };
            DockPanel.SetDock(box, Dock.Right);
            row.Children.Add(box);
            TextBlock many = new TextBlock { Text = count == 0 ? "" : count == 1 ? "1 line" : count + " lines", Width = 70, TextAlignment = TextAlignment.Right, Margin = new Thickness(6, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            many.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            DockPanel.SetDock(many, Dock.Right);
            row.Children.Add(many);
            HeardPerson heard;
            if (_doc.People.TryGetValue(name, out heard))
            {
                // Somebody who was heard in this video: listen, and write who it is.
                Button play = new Button { Content = "\uE768", Width = 34, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 0), ToolTip = "Play a part where this person talks" };
                play.SetResourceReference(FontFamilyProperty, "Icons");
                AutomationProperties.SetName(play, "Play " + name);
                int n = 0;
                play.Click += delegate { if (_play != null && heard.Best.Count > 0) _play(heard, n++ % heard.Best.Count); };
                play.IsEnabled = _play != null && heard.Best.Count > 0;
                DockPanel.SetDock(play, Dock.Left);
                row.Children.Add(play);
                TextBox text = new TextBox { Text = name, MaxLength = 24, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, ToolTip = Voices.Knows(name) ? "The app knows this voice" : "Who is this?" };
                AutomationProperties.SetName(text, "Name of " + name);
                text.GotKeyboardFocus += delegate { if (MainWindow.IsUnknown(text.Text)) text.SelectAll(); };
                text.TextChanged += delegate
                {
                    // A name with a look brings it along.
                    NamedLook k = Names.Find(text.Text.Trim());
                    if (k != null) box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == k.Look) ?? box.SelectedItem;
                };
                row.Children.Add(text);
            }
            else row.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            _rows.Children.Add(row);
        }

        /// <summary>The name of a look in its own color.</summary>
        internal static TextBlock Sample(string look)
        {
            CrewPerson who = CrewPreset.People.FirstOrDefault(p => p.StyleName == look);
            Preset preset = Presets.Mine.Concat(Presets.All).FirstOrDefault(p => p.Name == look);
            Color c = who != null ? who.Color : preset != null ? Ui.Hex(preset.Text) : Ui.Text;
            if (Look.Contrast(c, Ui.Panel) < 3) c = Ui.Mix(c, Ui.Text, 0.6);
            return new TextBlock { Text = look, Foreground = Ui.Brush(c), FontWeight = FontWeights.SemiBold };
        }

        /// <summary>The chosen look of everybody, by name.</summary>
        public Dictionary<string, string> Looks { get { return Rows.Where(r => LookOf(r) != None).GroupBy(NameIn, StringComparer.CurrentCultureIgnoreCase).ToDictionary(g => g.Key, g => LookOf(g.First()), StringComparer.CurrentCultureIgnoreCase); } }

        private void Refresh()
        {
            int lines = _found.Where(f => Rows.Any(r => Names.Same((string)r.Tag, f.Key) && LookOf(r) != None)).Sum(f => f.Value);
            _use.Content = _found.Count == 0 ? "Save" : "Use on " + lines + (lines == 1 ? " line" : " lines");
            _use.IsEnabled = _found.Count == 0 || lines > 0;
        }

        private void Keep()
        {
            // Closing the window without using it only keeps people who were known or added by hand.
            foreach (DockPanel row in Rows)
            {
                string name = NameIn(row), look = LookOf(row);
                // Nobody is called "Person 1", so that is nothing to remember.
                if (MainWindow.IsUnknown(name)) continue;
                NamedLook known = Names.Find(name);
                if (!Use && known == null && _found.Any(f => Names.Same(f.Key, name))) continue;
                if (known == null ? look != None : known.Look != look) Names.Set(name, look == None ? null : look);
                // Somebody without lines here who loses the look is forgotten, and the voice too.
                if (look == None && known != null && !_found.Any(f => Names.Same(f.Key, name))) Voices.Forget(name);
            }
            AppSettings.Set("namesout", TakeOut ? "1" : "0");
            AppSettings.Set("namestyping", _typing.IsChecked == true ? "1" : "0");
            AppSettings.Set("namesgoon", GoOn ? "1" : "0");
        }
    }

    public partial class MainWindow
    {
        /// <summary>After undo, a name that was typed stays, until another subtitle is selected.</summary>
        private bool _leaveNames;

        private void ShowNames()
        {
            Pause();
            NamesWindow w = new NamesWindow(_doc, _hasVideo || _tube != null ? (h, n) => PlayPart(h.Best[n][0], h.Best[n][1]) : (Action<HeardPerson, int>)null) { Owner = this };
            w.ShowDialog();
            Pause();
            if (!w.Use) return;
            Dictionary<string, string> looks = w.Looks;
            RenamePeople(w.NewNames);
            UseNames(w.TakeOut, w.GoOn, looks);
        }

        /// <param name="looks">The looks of people without a real name, like "Person 1", which are only used in this file.</param>
        public void UseNames(bool takeOut, bool goOn, Dictionary<string, string> looks = null)
        {
            int n = Names.GiveAll(_doc, _doc.Lines, takeOut, goOn);
            if (looks != null)
                foreach (SubLine l in _doc.Lines.Where(l => !l.IsComment && IsUnknown(l.Actor) && !string.IsNullOrWhiteSpace(l.Actor)).ToList())
                {
                    string look;
                    if (looks.TryGetValue(l.Actor.Trim(), out look) && look != l.Style && Names.Give(_doc, l, l.Actor.Trim(), look, false)) n++;
                }
            _doc.DropUnusedVariants();
            LoadEditor();
            Commit(null);
            if (Current != null) ShowLine(Current);
            Status(n + (n == 1 ? " subtitle has" : " subtitles have") + " the look of their person now." + (takeOut ? " The names are out of the text, and the file still knows them." : ""));
        }

        /// <summary>A known name was typed in front of the text: the line gets that look, and the name goes away.</summary>
        private bool TypedName(SubLine l)
        {
            if (_leaveNames || !NamesWindow.Typing || Selected.Count != 1 || !IsRichShown) return false;
            int at, length;
            string name = Names.InFront(_rich.Plain, out at, out length);
            NamedLook known = Names.Find(name);
            if (known == null) return false;
            int caret = OffsetOf(Rich.CaretPosition);
            if (!Names.Give(_doc, l, known.Name, known.Look, true)) return false;
            _doc.DropUnusedVariants();
            LoadEditor();
            _loading = true;
            Rich.CaretPosition = PointerAt(Math.Max(0, caret - (caret > at ? length : 0)));
            _loading = false;
            Commit(null);
            Status(known.Name + " is talking: " + known.Look + ". Ctrl+Z brings the name back.");
            return true;
        }
    }
}
