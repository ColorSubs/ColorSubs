using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace YTColorSubtitles
{
    /// <summary>The title and the description of the video, to write, to copy and to translate.</summary>
    public class VideoPageWindow : DarkWindow
    {
        private readonly TextBox _title = new TextBox { MaxLength = VideoPage.TitleMax }, _about = new TextBox { MaxLength = VideoPage.AboutMax, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 190, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top };
        private readonly TextBlock _state = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 8, 0, 0) };

        public VideoPage Page { get { return new VideoPage { Title = _title.Text.Trim(), About = _about.Text.Replace("\r\n", "\n").TrimEnd() }; } }
        /// <summary>True when it should be translated now.</summary>
        public bool Translate { get; private set; }

        /// <param name="alone">False when somebody comes here from the window that translates. Then there is only the way back.</param>
        public VideoPageWindow(SubDoc doc, bool alone)
        {
            VideoPage page = VideoPage.Of(doc);
            string language = doc.Language ?? Lang.Code;
            Title = "Title and description";
            Width = 560; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            StackPanel root = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
            TextBlock hint = new TextBlock { Text = "Write them like on YouTube. ColorSubs translates them, and the extension puts them on your video, so people all over the world can read what it is about.", TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 0, 0, 12) };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            root.Children.Add(hint);
            root.Children.Add(Label("Title", _title, VideoPage.TitleMax));
            root.Children.Add(_title);
            FrameworkElement second = Label("Description", _about, VideoPage.AboutMax);
            second.Margin = new Thickness(0, 12, 0, 5);
            root.Children.Add(second);
            root.Children.Add(_about);
            _title.Text = page.Title;
            _about.Text = page.About;

            WrapPanel add = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            Button on = new Button { Content = "+ Turn on the subtitles", ToolTip = "Many people watch without subtitles and would never see your colors. This line tells them.", Margin = new Thickness(0, 0, 6, 0) };
            Button who = new Button { Content = "+ Who has which color", ToolTip = "A list with a colored picture for everybody who talks" };
            add.Children.Add(on);
            add.Children.Add(who);
            root.Children.Add(add);
            on.Click += delegate { VideoPage p = Page; p.AddTurnOn(language); _about.Text = p.About; _about.ScrollToHome(); _state.Text = "It is at the top, because YouTube shows the first lines without a click."; };
            who.Click += delegate
            {
                VideoPage p = Page;
                bool done = p.AddWho(language, ColorSight.People(doc));
                _about.Text = p.About;
                _about.ScrollToEnd();
                _state.Text = done ? "It is at the end. On YouTube the dots have their colors. Click again when you change one." : "Nobody has a name yet. Close this, click Names under the timeline, and write who is who.";
            };
            _state.Text = "Links, hashtags, credits and names stay as they are in every language.";
            _state.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            root.Children.Add(_state);

            DockPanel buttons = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false };
            Button copy = new Button { Content = "Copy the description" }, close = new Button { Content = "Done", MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsCancel = true }, go = new Button { Content = "In many languages", MinWidth = 96 };
            DockPanel.SetDock(close, Dock.Right);
            DockPanel.SetDock(go, Dock.Right);
            buttons.Children.Add(copy);
            buttons.Children.Add(close);
            if (alone) buttons.Children.Add(go);
            (alone ? go : close).SetResourceReference(StyleProperty, "Primary");
            root.Children.Add(buttons);
            Content = root;
            copy.Click += delegate
            {
                try { Clipboard.SetText(Page.About.Replace("\n", "\r\n")); _state.Text = "Copied! Now you can paste it with Ctrl+V."; }
                // Another program can hold the clipboard.
                catch (System.Runtime.InteropServices.ExternalException) { _state.Text = "Another program is using the clipboard. Try again."; }
            };
            Action look = () => { go.IsEnabled = !Page.IsEmpty; copy.IsEnabled = Page.About.Length > 0; };
            _title.TextChanged += delegate { look(); };
            _about.TextChanged += delegate { look(); };
            look();
            go.Click += delegate { Translate = true; Close(); };
            close.Click += delegate { Close(); };
            Loaded += delegate { _title.Focus(); _title.CaretIndex = _title.Text.Length; };
        }

        /// <summary>The name of a field, and how many letters still fit.</summary>
        private static FrameworkElement Label(string text, TextBox box, int most)
        {
            DockPanel d = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            TextBlock count = new TextBlock();
            count.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            DockPanel.SetDock(count, Dock.Right);
            d.Children.Add(count);
            d.Children.Add(new TextBlock { Text = text });
            AutomationProperties.SetName(box, text);
            Action look = () => count.Text = box.Text.Length + " / " + most;
            box.TextChanged += delegate { look(); };
            look();
            return d;
        }
    }

    public partial class MainWindow
    {
        /// <summary>Opens the window with title and description, and keeps what was written. Returns true when it should be translated now.</summary>
        private bool EditPage(Window owner, SubDoc doc, bool alone)
        {
            VideoPageWindow w = new VideoPageWindow(doc, alone) { Owner = owner };
            w.ShowDialog();
            bool changed = w.Page.KeepIn(doc);
            // The window that translates has a copy of the file.
            if (doc != _doc) changed = w.Page.KeepIn(_doc);
            if (changed) Commit(null);
            return w.Translate;
        }

        private void TitleAndAbout()
        {
            if (EditPage(this, _doc, true)) SendMany(false);
        }
    }
}