using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace YTColorSubtitles
{
    // The bar above the list that finds and replaces words.
    public partial class MainWindow
    {
        private List<Hit> _hits = new List<Hit>();
        private int _hit = -1;
        private bool _replacing;

        private TextBox FindBox { get { return Get<TextBox>("FindBox"); } }
        private bool IsFinding { get { return Get<FrameworkElement>("FindBar").Visibility == Visibility.Visible; } }

        private Finder MakeFinder()
        {
            string what = FindBox.Text;
            return what.Trim().Length == 0 ? null : new Finder(what.Trim(), Get<CheckBox>("FindCase").IsChecked == true, Get<CheckBox>("FindWhole").IsChecked == true);
        }

        private void WireFind()
        {
            // The found words also have to be seen in the text while the cursor is in this bar.
            Rich.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = Ui.Brush(Ui.Hex("#6FA9D1"));
            Closed += delegate { ColoredText.Mark = null; };
            Get<Button>("FindBtn").Click += delegate { ShowFind(!IsFinding, false); };
            Get<Button>("FindCloseBtn").Click += delegate { ShowFind(false, false); };
            Get<Button>("FindNextBtn").Click += delegate { FindNext(1); };
            Get<Button>("FindPrevBtn").Click += delegate { FindNext(-1); };
            Get<Button>("ReplaceBtn").Click += delegate { ReplaceOne(); };
            Get<Button>("ReplaceAllBtn").Click += delegate { ReplaceAll(); };
            FindBox.TextChanged += delegate { LookAgain(true); };
            foreach (string box in new[] { "FindCase", "FindWhole" }) Get<CheckBox>(box).Click += delegate { LookAgain(true); };
            Get<FrameworkElement>("FindBar").PreviewKeyDown += (o, e) =>
            {
                if (e.Key == Key.Escape) ShowFind(false, false);
                else if (e.Key == Key.Enter && FindBox.IsKeyboardFocused) FindNext((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1);
                else if (e.Key == Key.Enter && Get<TextBox>("ReplaceBox").IsKeyboardFocused) ReplaceOne();
                else return;
                e.Handled = true;
            };
        }

        /// <summary>Opens the bar with the words that are selected in the text, or closes it.</summary>
        private void ShowFind(bool on, bool replace)
        {
            if (on)
            {
                int a, b;
                string selected = _rich != null && SelectionRange(out a, out b) ? _rich.Plain.Substring(a, Math.Min(b, _rich.Plain.Length) - a).Trim() : "";
                ShowPresets(false);
                Get<FrameworkElement>("FindBar").Visibility = Visibility.Visible;
                if (selected.Length > 0 && selected.Length < 60 && !IsHitSelected) FindBox.Text = selected.Replace('\n', ' ');
                LookAgain(false);
                TextBox box = replace && FindBox.Text.Length > 0 ? Get<TextBox>("ReplaceBox") : FindBox;
                Dispatcher.BeginInvoke(new Action(() => { box.Focus(); box.SelectAll(); }), DispatcherPriority.Input);
            }
            else
            {
                Get<FrameworkElement>("FindBar").Visibility = Visibility.Collapsed;
                _hits.Clear();
                _hit = -1;
                MarkWords(null);
                if (Current != null) List.ScrollIntoView(Current);
            }
        }

        /// <summary>True while the selected words are only selected because they were found.</summary>
        private bool IsHitSelected { get { return _hit >= 0 && _hit < _hits.Count && _hits[_hit].Line == Current; } }

        /// <summary>Finds everything again, after the text or the question changed. "go" also goes to the first place from here on.</summary>
        private void LookAgain(bool go)
        {
            if (!IsFinding) return;
            Hit was = _hit >= 0 && _hit < _hits.Count ? _hits[_hit] : null;
            Finder f = MakeFinder();
            _hits = f == null ? new List<Hit>() : f.All(_doc.Lines);
            // Not after every letter in the text, only for a new question.
            if (go || ColoredText.Mark == null) MarkWords(f);
            _hit = was == null ? -1 : _hits.FindIndex(h => h.Line == was.Line && h.At == was.At);
            if (go && _hits.Count > 0)
            {
                int here = Current == null ? 0 : _doc.Lines.IndexOf(Current);
                _hit = Math.Max(0, _hits.FindIndex(h => _doc.Lines.IndexOf(h.Line) >= here));
                ShowHit();
            }
            ShowCount();
        }

        /// <summary>Lights up the found words in the list.</summary>
        private void MarkWords(Finder f)
        {
            if (f == null && ColoredText.Mark == null) return;
            ColoredText.Mark = f;
            foreach (SubLine l in _doc.Lines) l.RefreshLook();
        }

        private void ShowCount()
        {
            bool any = FindBox.Text.Trim().Length > 0;
            Get<TextBlock>("FindCount").Text = !any ? "" : _hits.Count == 0 ? "Not found" : _hit >= 0 ? (_hit + 1) + " of " + _hits.Count : _hits.Count + " found";
            foreach (string b in new[] { "FindNextBtn", "FindPrevBtn", "ReplaceBtn", "ReplaceAllBtn" }) Get<Button>(b).IsEnabled = _hits.Count > 0;
        }

        private void FindNext(int step)
        {
            if (!IsFinding) { ShowFind(true, false); return; }
            if (_hits.Count == 0) { ShowCount(); return; }
            // Without a place yet, it starts from the selected line.
            if (_hit < 0) LookAgain(true);
            else
            {
                _hit = (_hit + step + _hits.Count) % _hits.Count;
                ShowHit();
                ShowCount();
            }
        }

        /// <summary>Selects the subtitle and marks the words in its text. The cursor stays in the bar.</summary>
        private void ShowHit()
        {
            Hit h = _hits[_hit];
            if (Current != h.Line || Selected.Count != 1)
            {
                Select(new[] { h.Line });
                if (!_playing) ShowLine(h.Line);
                Timeline.Reveal(h.Line);
            }
            if (!IsRichShown) return;
            _loading = true;
            Rich.Selection.Select(PointerAt(h.At), PointerAt(h.At + h.Length));
            _loading = false;
            ShowFormatState();
        }

        private void ReplaceOne()
        {
            Finder f = MakeFinder();
            if (f == null || _hits.Count == 0) return;
            if (_hit < 0) { LookAgain(true); return; }
            Hit h = _hits[_hit];
            string with = Get<TextBox>("ReplaceBox").Text;
            if (f.Replace(h.Line, with, h.At) == 0) { FindNext(1); return; }
            _replacing = true;
            LoadEditor();
            Commit(null);
            _replacing = false;
            // On to the next one behind the new text, so a word that is in its own replacement isn't found forever.
            int line = _doc.Lines.IndexOf(h.Line);
            _hits = f.All(_doc.Lines);
            int next = _hits.FindIndex(x => { int i = _doc.Lines.IndexOf(x.Line); return i > line || i == line && x.At >= h.At + with.Length; });
            _hit = _hits.Count == 0 ? -1 : Math.Max(0, next);
            if (_hit >= 0) ShowHit();
            ShowCount();
            if (_hits.Count == 0) Status("Replaced. That was the last one.");
        }

        private void ReplaceAll()
        {
            Finder f = MakeFinder();
            if (f == null) return;
            string with = Get<TextBox>("ReplaceBox").Text;
            int words = 0, lines = 0, left = 0;
            foreach (SubLine l in _hits.Select(h => h.Line).Distinct().ToList())
            {
                int there = _hits.Count(h => h.Line == l), n = f.Replace(l, with);
                words += n;
                left += there - n;
                if (n > 0) lines++;
            }
            _replacing = true;
            LoadEditor();
            Commit(null);
            _replacing = false;
            LookAgain(false);
            Status("Replaced " + words + (words == 1 ? " time" : " times") + " in " + lines + (lines == 1 ? " subtitle." : " subtitles.") + (words > 0 ? " Ctrl+Z brings it back." : "") +
                (left > 0 ? " " + left + (left == 1 ? " has" : " have") + " codes in the middle of the words, so change those by hand." : ""));
        }
    }
}
