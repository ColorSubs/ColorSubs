using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace YTColorSubtitles
{
    /// <summary>Asks for a language, runs the translator and shows how far it is.</summary>
    public class TranslateWindow : DarkWindow
    {
        private readonly List<SubLine> _all, _selected;
        private readonly ComboBox _language = new ComboBox { MaxDropDownHeight = 420 }, _which = new ComboBox();
        private readonly CheckBox _newFile = new CheckBox { Content = "Put it in a new file, so this one stays as it is", IsChecked = true, Margin = new Thickness(0, 4, 0, 2) };
        private readonly TextBlock _note = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 12, 0, 0) }, _status = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 36 };
        private readonly ProgressBar _bar = new ProgressBar { Height = 8, Maximum = 100, BorderThickness = new Thickness(0), Margin = new Thickness(0, 12, 0, 8), Visibility = Visibility.Hidden };
        private readonly Button _start = new Button { Content = "Translate", MinWidth = 96, IsDefault = true }, _close = new Button { Content = "Close", MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        private readonly Button _every = new Button { Content = "All languages, in a folder", Margin = new Thickness(0, 14, 0, 0) };
        private readonly WorkTime _time = new WorkTime { Margin = new Thickness(0, 0, 0, 2) };
        private readonly Grid _form = new Grid();
        private SpeechJob _job;
        private bool _closeWhenDone;

        /// <summary>Asked right before the work starts, for example to save the file. False means: not now.</summary>
        public Func<bool> BeforeStart;

        public string Target { get { return (string)((ComboBoxItem)_language.SelectedItem).Tag; } }
        /// <summary>True for only the selected subtitles.</summary>
        public bool OnlySelected { get { return _selected != null && _which.SelectedIndex == 1; } }
        public bool NewFile { get { return !OnlySelected && _newFile.IsChecked == true; } }
        public List<string> Answers { get; private set; }
        /// <summary>True when somebody wants all languages instead of one.</summary>
        public bool WantsAll { get; private set; }

        /// <param name="selected">The selected subtitles, or null when that makes no difference.</param>
        public TranslateWindow(List<SubLine> all, List<SubLine> selected)
        {
            _all = all;
            _selected = selected;
            Title = "Translate";
            Width = 480; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            _form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            _form.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (string l in Translation.Languages)
            {
                int space = l.IndexOf(' ');
                _language.Items.Add(new ComboBoxItem { Content = l.Substring(space + 1), Tag = l.Substring(0, space) });
            }
            // The language of the last time, and at first the one this PC is set to.
            string own = CultureInfo.CurrentCulture.TwoLetterISOLanguageName, want = AppSettings.Get("translate", own == "nb" ? "no" : own == "en" ? "es" : own);
            _language.SelectedItem = _language.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == want) ?? _language.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == "es");
            TextSearch.SetTextPath(_language, "Content");
            AddRow("Translate to", _language);
            _which.Items.Add("All " + all.Count + " subtitles");
            if (selected != null) _which.Items.Add(selected.Count == 1 ? "Only the selected one" : "Only the " + selected.Count + " selected ones");
            _which.SelectedIndex = 0;
            if (selected != null) AddRow("Which", _which);
            AddRow("", _newFile);

            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            _start.SetResourceReference(StyleProperty, "Primary");
            buttons.Children.Add(_start);
            buttons.Children.Add(_close);
            _every.Click += delegate { WantsAll = true; Close(); };
            DockPanel bottom = new DockPanel { LastChildFill = false };
            DockPanel.SetDock(buttons, Dock.Right);
            bottom.Children.Add(buttons);
            bottom.Children.Add(_every);
            _bar.Background = Ui.Brush(Ui.Field);
            _bar.SetResourceReference(ForegroundProperty, "Accent");
            _note.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            StackPanel root = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
            root.Children.Add(_form);
            root.Children.Add(_note);
            root.Children.Add(_bar);
            root.Children.Add(_time);
            root.Children.Add(_status);
            root.Children.Add(bottom);
            Content = root;

            _which.SelectionChanged += delegate { ShowState(); };
            _start.Click += delegate { Run(); };
            _close.Click += delegate { if (_job != null) Cancel(false); else Close(); };
            Closing += (o, e) => { if (_job != null) { e.Cancel = true; Cancel(true); } };
            ShowState();
        }

        private void AddRow(string label, FrameworkElement el)
        {
            int row = _form.RowDefinitions.Count;
            _form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            TextBlock t = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
            el.Margin = new Thickness(el.Margin.Left, el.Margin.Top, el.Margin.Right, el.Margin.Bottom + 8);
            if (label.Length > 0) AutomationProperties.SetName(el, label);
            Grid.SetRow(t, row);
            Grid.SetRow(el, row);
            Grid.SetColumn(el, 1);
            _form.Children.Add(t);
            _form.Children.Add(el);
        }

        private void ShowState()
        {
            _newFile.Visibility = OnlySelected ? Visibility.Hidden : Visibility.Visible;
            List<string> missing = Translator.Missing();
            _note.Text = "Colors, effects and times stay. It works on your own PC, and your text isn't sent to anyone." +
                (missing.Count > 0 ? " The first start downloads " + string.Join(" and ", missing) + "." : "") +
                " A computer translation has mistakes, so read it through.";
            _start.IsEnabled = _every.IsEnabled = _job == null;
            _start.Content = missing.Count > 0 ? "Download and translate" : "Translate";
        }

        private void Run()
        {
            if (BeforeStart != null && !BeforeStart()) return;
            string language = Target;
            AppSettings.Set("translate", language);
            List<string> texts = new Translation(OnlySelected ? _selected : _all).Requests;
            SpeechJob job = _job = new SpeechJob();
            job.Progress = (percent, text) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_job != job || job.Cancelled) return;
                _bar.IsIndeterminate = percent < 0;
                if (percent >= 0) _bar.Value = percent;
                _time.Report(percent);
                _status.Text = text;
            }));
            _form.IsEnabled = false;
            _bar.Visibility = Visibility.Visible;
            _bar.Value = 0;
            _status.Text = "Starting";
            _time.Start("translate", texts.Sum(x => x.Length));
            _close.Content = "Cancel";
            ShowState();
            Task.Factory.StartNew(() => job.Translate(texts, language), TaskCreationOptions.LongRunning).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => Finished(t))));
        }

        private void Cancel(bool close)
        {
            _closeWhenDone |= close;
            _status.Text = "Stopping";
            _job.Cancel();
        }

        private void Finished(Task<List<string>> t)
        {
            bool cancelled = _job.Cancelled;
            _job = null;
            _form.IsEnabled = true;
            _bar.IsIndeterminate = false;
            _bar.Visibility = Visibility.Hidden;
            _close.Content = "Close";
            Exception ex = t.Exception == null ? null : t.Exception.GetBaseException();
            _time.Stop(ex == null && !cancelled);
            if (_closeWhenDone) { Close(); return; }
            if (!cancelled) Corner.Tell(ex == null ? "Your translation is ready!" : "The translator stopped", ex == null ? "It took " + WorkClock.Clock(_time.Seconds) + "." : ex.Message);
            ShowState();
            if (cancelled) { _status.Text = "Stopped. Nothing was changed."; return; }
            if (ex != null) { _status.Text = ex is SpeechException ? ex.Message : "It didn't work. " + ex.Message; return; }
            Answers = t.Result;
            try { DialogResult = true; }
            catch (InvalidOperationException) { Close(); }
        }
    }
}
