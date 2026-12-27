using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;

namespace YTColorSubtitles
{
    /// <summary>A box to type the right word in. Behind its arrow is a list with ideas.</summary>
    public class WordBox : Grid
    {
        public const string Leave = "Leave it", Right = "It is right, remember it";
        private readonly TextBox _box = new TextBox { MaxLength = 80, VerticalContentAlignment = VerticalAlignment.Center };
        private readonly TextBlock _hint = new TextBlock { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 30, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly string _word;
        private readonly string[] _ideas;
        private bool _right;

        /// <summary>Words that were typed for other mistakes, because one name is often heard in many ways.</summary>
        public Func<IEnumerable<string>> Others;
        public event Action Changed;

        public WordBox(string word, string[] ideas)
        {
            _word = word;
            _ideas = ideas;
            Button more = new Button { Content = "\uE70D", FontSize = 10, Width = 28, Padding = new Thickness(0), Margin = new Thickness(0, 1, 1, 1), HorizontalAlignment = HorizontalAlignment.Right, Focusable = false, ToolTip = "Ideas" };
            more.SetResourceReference(StyleProperty, "Flat");
            more.SetResourceReference(Control.FontFamilyProperty, "Icons");
            _box.Padding = new Thickness(8, 4, 30, 4);
            AutomationProperties.SetName(_box, "The right word for " + word);
            AutomationProperties.SetName(more, "Ideas for " + word);
            Children.Add(_box);
            Children.Add(_hint);
            Children.Add(more);
            more.Click += delegate { ShowIdeas(); };
            _box.TextChanged += delegate { if (_box.Text.Length > 0) _right = false; Show(); };
            _box.PreviewKeyDown += (o, e) =>
            {
                if (e.Key == Key.Down) { ShowIdeas(); e.Handled = true; }
                // Enter goes to the next word. At the last one it presses the button of the window.
                if (e.Key == Key.Enter && Next != null) e.Handled = Next();
            };
            Show();
        }

        /// <summary>Goes to the box of the next word, and says if there was one.</summary>
        public Func<bool> Next;
        public void Type() { _box.Focus(); _box.SelectAll(); }

        /// <summary>The word that was typed or chosen, or one of the two constants.</summary>
        public string Value
        {
            get
            {
                string t = _box.Text.Trim();
                return _right || t == _word ? Right : t.Length == 0 ? Leave : t;
            }
            set
            {
                _box.Text = value == Leave || value == Right ? "" : value;
                _right = value == Right;
                Show();
            }
        }

        private void Show()
        {
            _hint.Text = _right ? Right : Leave + ", or type a word";
            _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _hint.SetResourceReference(TextBlock.ForegroundProperty, _right ? "Text" : "Dim");
            if (Changed != null) Changed();
        }

        public List<string> Ideas()
        {
            List<string> all = Others == null ? new List<string>() : Others().Where(w => w != Leave && w != Right && w != Value && w != _word).ToList();
            return all.Concat(_ideas).Distinct().Concat(new[] { Leave, Right }).ToList();
        }

        private void ShowIdeas()
        {
            ContextMenu menu = new ContextMenu { PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, MinWidth = ActualWidth };
            foreach (string w in Ideas())
            {
                string with = w;
                MenuItem i = new MenuItem { Header = new TextBlock { Text = w }, FontWeight = w == Value ? FontWeights.SemiBold : FontWeights.Normal };
                i.Click += delegate { Value = with; };
                menu.Items.Add(i);
            }
            menu.IsOpen = true;
        }
    }

    /// <summary>Goes through all words in the file that the spell checker doesn't know.</summary>
    public class SpellingWindow : DarkWindow
    {
        private const string Leave = WordBox.Leave, Right = WordBox.Right;
        private readonly List<SubLine> _lines;
        private readonly ComboBox _language = new ComboBox { Width = 230 };
        private readonly StackPanel _rows = new StackPanel();
        private readonly TextBlock _note = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 10, 0, 6) };
        private readonly Button _fix = new Button { MinWidth = 96, IsDefault = true };

        /// <summary>The language that was chosen, or empty for no spell checking.</summary>
        public string Chosen2 { get { return (string)((ComboBoxItem)_language.SelectedItem).Tag; } }
        /// <summary>What to replace, after "Fix" was pressed.</summary>
        public Dictionary<string, string> Fixes { get; private set; }

        public static string NameOf(string tag)
        {
            try { return CultureInfo.GetCultureInfo(tag).EnglishName; }
            catch (CultureNotFoundException) { return tag; }
        }

        /// <param name="wanted">The language of the subtitles, like "en" or "is". Windows may not be able to check it.</param>
        public SpellingWindow(List<SubLine> lines, string wanted, string chosen)
        {
            _lines = lines;
            Title = "Spelling";
            Width = 500; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _note.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            _language.Items.Add(new ComboBoxItem { Content = "Don't check the spelling", Tag = "" });
            foreach (string l in Speller.Languages.OrderBy(NameOf)) _language.Items.Add(new ComboBoxItem { Content = NameOf(l), Tag = l });
            _language.SelectedItem = _language.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == (chosen ?? "")) ?? _language.Items[0];
            AutomationProperties.SetName(_language, "Language of the subtitles");

            StackPanel root = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
            DockPanel top = new DockPanel();
            DockPanel.SetDock(_language, Dock.Right);
            top.Children.Add(_language);
            top.Children.Add(new TextBlock { Text = "Language of the subtitles", VerticalAlignment = VerticalAlignment.Center });
            root.Children.Add(top);
            root.Children.Add(_note);
            root.Children.Add(new ScrollViewer { Content = _rows, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            if (wanted != null && Speller.Best(wanted) == null)
            {
                TextBlock missing = new TextBlock { Text = "Windows has no spell checker for " + Translation.NameOf(wanted) + " on this PC. You can add the language in the Windows settings, under Time & language.", TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 8, 0, 0) };
                missing.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
                root.Children.Add(missing);
            }
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            Button close = new Button { Content = "Close", MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            _fix.SetResourceReference(StyleProperty, "Primary");
            buttons.Children.Add(_fix);
            buttons.Children.Add(close);
            root.Children.Add(buttons);
            Content = root;
            _language.SelectionChanged += delegate { Look(); };
            close.Click += delegate { Close(); };
            _fix.Click += delegate
            {
                Fixes = Chosen().Where(c => c.Value != Leave && c.Value != Right).ToDictionary(c => c.Key, c => c.Value);
                foreach (string w in Chosen().Where(c => c.Value == Right).Select(c => c.Key)) MyWords.Add(w);
                // Somebody who types a name wants to keep it, so it isn't a mistake the next time.
                Speller s = Speller.For(Chosen2.Length > 0 ? Chosen2 : null);
                if (s != null) foreach (string w in Fixes.Values.Distinct().SelectMany(s.Check).Distinct().ToList()) MyWords.Add(w);
                try { DialogResult = true; }
                catch (InvalidOperationException) { Close(); }
            };
            Look();
        }

        private IEnumerable<KeyValuePair<string, string>> Chosen()
        {
            return _rows.Children.OfType<DockPanel>().Select(r => new KeyValuePair<string, string>((string)r.Tag, r.Children.OfType<WordBox>().First().Value));
        }

        private void Look()
        {
            _rows.Children.Clear();
            Speller s = Speller.For(Chosen2.Length > 0 ? Chosen2 : null);
            List<Mistake> wrong = s == null ? new List<Mistake>() : s.CheckAll(_lines);
            foreach (Mistake m in wrong.Take(200))
            {
                DockPanel row = new DockPanel { Tag = m.Word, Margin = new Thickness(0, 0, 6, 6) };
                WordBox box = new WordBox(m.Word, m.Suggestions) { Width = 230 };
                // A capital letter is mostly a name, and those are never in the dictionary.
                box.Value = m.Suggestions.Length > 0 && !char.IsUpper(m.Word[0]) ? m.Suggestions[0] : Leave;
                box.Others = () => Chosen().Select(c => c.Value).Distinct();
                box.Next = () =>
                {
                    List<WordBox> all = _rows.Children.OfType<DockPanel>().Select(r => r.Children.OfType<WordBox>().First()).ToList();
                    int i = all.IndexOf(box) + 1;
                    if (i < all.Count) { all[i].Type(); all[i].BringIntoView(); }
                    return i < all.Count;
                };
                box.Changed += ShowButton;
                DockPanel.SetDock(box, Dock.Right);
                row.Children.Add(box);
                TextBlock count = new TextBlock { Text = m.Count == 1 ? "" : m.Count + " times", Width = 66, TextAlignment = TextAlignment.Right, Margin = new Thickness(6, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                count.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
                DockPanel.SetDock(count, Dock.Right);
                row.Children.Add(count);
                row.Children.Add(new TextBlock { Text = m.Word, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                _rows.Children.Add(row);
            }
            _note.Text = s == null ? "Choose a language, and wrong words get a red line under them while you write."
                : wrong.Count == 0 ? "No mistakes found. Nice!"
                : wrong.Count + (wrong.Count == 1 ? " word isn't" : " words aren't") + " in the dictionary. Names often are not, so look at each one. You can type the right word yourself.";
            ShowButton();
        }

        private void ShowButton()
        {
            int n = Chosen().Count(c => c.Value != Leave);
            _fix.Content = n == 0 ? "Fix" : "Fix " + n + (n == 1 ? " word" : " words");
            _fix.IsEnabled = n > 0;
        }
    }

    public partial class MainWindow
    {
        /// <summary>The spell checker for this file, or null: its own language, or English when nobody knows.</summary>
        private string SpellTag
        {
            get
            {
                string off = AppSettings.Get("spelling", "1");
                return off != "1" ? null : Speller.Best(_doc.Language ?? "en");
            }
        }

        private string _spellTag = "?";

        private void WireSpelling()
        {
            Get<Button>("SpellBtn").Click += delegate { CheckSpelling(); };
            Rich.ContextMenu = new ContextMenu();
            Rich.ContextMenuOpening += (o, e) =>
            {
                TextPointer at = Rich.GetPositionFromPoint(Mouse.GetPosition(Rich), true) ?? Rich.CaretPosition;
                FillMenu(Rich.ContextMenu, at);
            };
            LoadWords();
            // Windows keeps a copy of the own words for as long as nobody takes it back, also after the app is closed.
            Closed += delegate { ForgetWords(); };
        }

        /// <summary>
        /// Windows reads the file with the own words again whenever the text box is switched on. Without the file it would throw an error in the
        /// middle of that, so a list that is gone is taken away first.
        /// </summary>
        private void CheckWords()
        {
            if (SpellCheck.GetCustomDictionaries(Rich).Count > 0 && !File.Exists(MyWords.FileName)) ForgetWords();
        }

        private void ForgetWords()
        {
            try { SpellCheck.GetCustomDictionaries(Rich).Clear(); }
            catch (IOException) { }
            catch (ArgumentException) { }
            catch (System.Runtime.InteropServices.COMException) { }
        }

        /// <summary>The red lines under wrong words follow the language of the file.</summary>
        private void ShowSpelling()
        {
            string tag = SpellTag;
            if (tag == _spellTag) return;
            _spellTag = tag;
            if (tag != null) Rich.Language = XmlLanguage.GetLanguage(tag);
            SpellCheck.SetIsEnabled(Rich, tag != null);
        }

        private void LoadWords()
        {
            System.Collections.IList own = SpellCheck.GetCustomDictionaries(Rich);
            try
            {
                own.Clear();
                if (File.Exists(MyWords.FileName)) own.Add(new Uri(MyWords.FileName));
            }
            // Without them, some right words only have a red line.
            catch (IOException) { }
            catch (NotSupportedException) { }
            catch (ArgumentException) { }
        }

        private void FillMenu(ContextMenu menu, TextPointer at)
        {
            menu.Items.Clear();
            Action<string, bool, Action> add = (text, strong, act) =>
            {
                MenuItem i = new MenuItem { Header = text, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal };
                i.Click += delegate { act(); };
                menu.Items.Add(i);
            };
            SpellingError wrong = SpellCheck.GetIsEnabled(Rich) ? Rich.GetSpellingError(at) : null;
            if (wrong != null)
            {
                TextRange range = Rich.GetSpellingErrorRange(at);
                string word = range == null ? "" : range.Text.Trim();
                List<string> better = wrong.Suggestions.Take(5).ToList();
                foreach (string s in better) { string with = s; add(with, true, () => wrong.Correct(with)); }
                if (better.Count == 0) menu.Items.Add(new MenuItem { Header = "No idea what it could be", IsEnabled = false });
                if (word.Length > 0) add("\"" + word + "\" is right, remember it", false, () => { MyWords.Add(word); wrong.IgnoreAll(); LoadWords(); });
                menu.Items.Add(new Separator());
            }
            foreach (RoutedUICommand c in new[] { ApplicationCommands.Cut, ApplicationCommands.Copy, ApplicationCommands.Paste, ApplicationCommands.SelectAll })
                menu.Items.Add(new MenuItem { Command = c, CommandTarget = Rich });
        }

        /// <summary>Returns how many words were repaired.</summary>
        private int CheckSpelling()
        {
            Pause();
            List<SubLine> lines = _doc.Lines.Where(l => !l.IsComment && Util.StripTags(l.Text).Any(char.IsLetter)).ToList();
            SpellingWindow w = new SpellingWindow(lines, _doc.Language, SpellTag) { Owner = this };
            bool ok = w.ShowDialog() == true;
            string chosen = w.Chosen2;
            AppSettings.Set("spelling", chosen.Length > 0 ? "1" : "0");
            // The file remembers its language, so each file is checked in its own.
            if (chosen.Length > 0 && chosen != Speller.Best(_doc.Language ?? "en")) { _doc.Language = chosen; Commit(null); }
            int n = ok ? FixSpelling(w.Fixes) : 0;
            ShowSpelling();
            return n;
        }

        /// <summary>When A becomes B and B becomes C, then B has to go first. Otherwise A would end up as C.</summary>
        internal static List<KeyValuePair<string, string>> InOrder(Dictionary<string, string> fixes)
        {
            List<KeyValuePair<string, string>> left = fixes.ToList(), order = new List<KeyValuePair<string, string>>();
            while (left.Count > 0)
            {
                int i = left.FindIndex(f => !left.Any(g => g.Key != f.Key && g.Key == f.Value));
                if (i < 0) i = 0;
                order.Add(left[i]);
                left.RemoveAt(i);
            }
            return order;
        }

        public int FixSpelling(Dictionary<string, string> fixes)
        {
            int n = 0;
            foreach (KeyValuePair<string, string> f in InOrder(fixes))
            {
                Finder find = new Finder(f.Key, true, true);
                foreach (SubLine l in find.All(_doc.Lines).Select(h => h.Line).Distinct().ToList()) n += find.Replace(l, f.Value);
            }
            LoadWords();
            LoadEditor();
            Commit(null);
            Status(n == 0 ? "Your words are remembered." : "Fixed " + n + (n == 1 ? " word." : " words.") + " Ctrl+Z brings the old ones back.");
            return n;
        }
    }
}
