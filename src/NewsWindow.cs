using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace YTColorSubtitles
{
    /// <summary>One new thing, with a picture of it.</summary>
    public class NewsPage
    {
        public string Picture, Title, Text;
    }

    /// <summary>What is new, with pictures. It comes by itself once after an update with something big in it.</summary>
    public class NewsWindow : DarkWindow
    {
        /// <summary>The version these pages are about. Small updates don't show them again.</summary>
        public const string About = "2.8";

        public static readonly NewsPage[] Pages =
        {
            new NewsPage { Picture = "follow", Title = "Subtitles that follow", Text = "Click Follow, and then click somebody in your video. The subtitle moves along with them, on YouTube too." },
            new NewsPage { Picture = "titles", Title = "Titles in all languages", Text = "Click Export, then Title and description. ColorSubs translates them, and the extension puts them on YouTube. It can also write who has which color." },
            new NewsPage { Picture = "sight", Title = "Colors for everyone", Text = "Some people can't tell red and green apart. Fix shows you how they see your subtitles, and finds better colors with one click." },
            new NewsPage { Picture = "browser", Title = "Straight to YouTube", Text = "Click Export, then Straight to YouTube. The ColorSubs extension in your browser puts your subtitles on the video, one language or all of them." },
            new NewsPage { Picture = "projects", Title = "Your projects", Text = "The start page shows what you worked on last, with a picture of the video. One click, and you go on where you stopped." },
            new NewsPage { Picture = "voice", Title = "Voiceover", Text = "Talk over your video with your own voice! Press the red button, and your subtitles show you what to say and when. Then save the video with your voice in it." },
            new NewsPage { Picture = "crew", Title = "Color Crew", Text = "Everybody who talks gets a color of their own, and every word lights up when it is said. The + next to the dots shows all 14 colors." },
            new NewsPage { Picture = "start", Title = "A new name, and a new start", Text = "The app is called ColorSubs now. When it opens, it asks what you want to make. Three big buttons, and off you go." },
            new NewsPage { Picture = "look", Title = "A calm new look", Text = "Clear, dark and made for working. The glow, glass and all the colors from before are still there, in the settings." },
            new NewsPage { Picture = "color", Title = "Pick a color once", Text = "After Magic, click a subtitle and a color: everything that person says gets it. The button next to the colors is for when you only want some." },
            new NewsPage { Picture = "pick", Title = "Pick the right word", Text = "Two more whispers can check the words. Click a marked word to see what they heard, and choose the right one." },
            new NewsPage { Picture = "badges", Title = "Badges", Text = "There are 20 of them behind the star at the bottom right. One is secret." },
            new NewsPage { Picture = "ideas", Title = "Tell us!", Text = "Something doesn't work? You have a great idea? The two buttons at the bottom right write it down for you." },
            new NewsPage { Picture = "speak", Title = "It speaks your language", Text = "English, Spanish, German and Icelandic. You find it in the settings, and on the start page." }
        };

        private readonly Image _picture = new Image { Stretch = Stretch.Uniform, Height = 300 };
        private readonly TextBlock _title = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 16, 0, 6) };
        private readonly TextBlock _text = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, LineHeight = 21, Height = 66, Margin = new Thickness(20, 0, 20, 0) };
        private readonly StackPanel _dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _back = new Button { Content = "Back", MinWidth = 84 }, _next = new Button { MinWidth = 110, IsDefault = true };
        public int Page { get; private set; }

        public NewsWindow()
        {
            Title = "What's new";
            Width = 640; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            StackPanel p = new StackPanel { Margin = new Thickness(18, 18, 18, 16) };
            Border frame = new Border { Child = _picture, Padding = new Thickness(8) };
            frame.SetResourceReference(Border.BackgroundProperty, "Field");
            frame.SetResourceReference(Border.CornerRadiusProperty, "RoundField");
            p.Children.Add(frame);
            p.Children.Add(_title);
            p.Children.Add(_text);
            DockPanel bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal };
            _next.SetResourceReference(StyleProperty, "Primary");
            _next.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(_back);
            buttons.Children.Add(_next);
            DockPanel.SetDock(buttons, Dock.Right);
            bottom.Children.Add(buttons);
            bottom.Children.Add(_dots);
            p.Children.Add(bottom);
            Content = p;
            _back.Click += delegate { Turn(Page - 1); };
            _next.Click += delegate { if (Page + 1 < Pages.Length) Turn(Page + 1); else Close(); };
            PreviewKeyDown += (o, e) =>
            {
                if (e.Key == Key.Right && Page + 1 < Pages.Length) { Turn(Page + 1); e.Handled = true; }
                if (e.Key == Key.Left && Page > 0) { Turn(Page - 1); e.Handled = true; }
                if (e.Key == Key.Escape) Close();
            };
            Turn(0);
        }

        /// <summary>The picture of a page, or null when it isn't in this file.</summary>
        public static ImageSource PictureOf(string name)
        {
            using (Stream s = typeof(NewsWindow).Assembly.GetManifestResourceStream("news-" + name + ".png"))
                return s == null ? null : BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }

        public void Turn(int page)
        {
            Page = Math.Max(0, Math.Min(Pages.Length - 1, page));
            NewsPage n = Pages[Page];
            _picture.Source = PictureOf(n.Picture);
            AutomationProperties.SetName(_picture, "Picture: " + n.Title);
            _title.Text = n.Title;
            _text.Text = n.Text;
            _back.Visibility = Page > 0 ? Visibility.Visible : Visibility.Hidden;
            _next.Content = Page + 1 < Pages.Length ? "Next" : "Let's go!";
            _dots.Children.Clear();
            for (int i = 0; i < Pages.Length; i++)
            {
                Ellipse d = new Ellipse { Width = i == Page ? 10 : 8, Height = i == Page ? 10 : 8, Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center };
                d.SetResourceReference(Shape.FillProperty, i == Page ? "Accent" : "Line");
                _dots.Children.Add(d);
            }
        }

        /// <summary>True once, at the first start after a big update. Somebody who is new here sees the app for the first time anyway.</summary>
        public static bool IsNew(bool newHere)
        {
            string seen = AppSettings.Get("news", "");
            if (seen == About) return false;
            AppSettings.Set("news", About);
            return !newHere;
        }
    }
}
