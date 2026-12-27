using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace YTColorSubtitles
{
    /// <summary>A card in the corner that says that a new version is ready. It never takes the keyboard away from the text.</summary>
    public class UpdateCard : Border
    {
        public event Action Now, Later;

        public UpdateCard(UpdateInfo u)
        {
            Width = 340;
            HorizontalAlignment = HorizontalAlignment.Right;
            VerticalAlignment = VerticalAlignment.Top;
            Margin = new Thickness(0, 58, 14, 0);
            CornerRadius = new CornerRadius(12);
            BorderThickness = new Thickness(1);
            Padding = new Thickness(18, 14, 18, 14);
            SetResourceReference(BackgroundProperty, "Panel");
            SetResourceReference(BorderBrushProperty, "Accent");
            SetResourceReference(TextBlock.ForegroundProperty, "Text");
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.5 };
            StackPanel p = new StackPanel();
            p.Children.Add(new TextBlock { Text = "Version " + u.Version + " is ready!", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            foreach (string n in u.Notes.Take(4))
            {
                DockPanel row = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
                TextBlock dot = new TextBlock { Text = "\u2022", Margin = new Thickness(0, 0, 8, 0) };
                dot.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                DockPanel.SetDock(dot, Dock.Left);
                row.Children.Add(dot);
                row.Children.Add(new TextBlock { Text = n, TextWrapping = TextWrapping.Wrap, LineHeight = 18 });
                p.Children.Add(row);
            }
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            Button now = new Button { Content = "Update now", MinWidth = 96, Focusable = false }, later = new Button { Content = "Later", MinWidth = 72, Margin = new Thickness(8, 0, 0, 0), Focusable = false };
            now.SetResourceReference(StyleProperty, "Primary");
            now.Click += delegate { if (Now != null) Now(); };
            later.Click += delegate { if (Later != null) Later(); };
            buttons.Children.Add(now);
            buttons.Children.Add(later);
            p.Children.Add(buttons);
            Child = p;
            AutomationProperties.SetName(this, "Version " + u.Version + " is ready");
            if (FancyLook.On && FancyLook.Motion && SystemParameters.ClientAreaAnimation)
            {
                TranslateTransform t = new TranslateTransform(40, 0);
                RenderTransform = t;
                t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase() });
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
            }
        }
    }

    public partial class MainWindow
    {
        private readonly DispatcherTimer _looking = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        private UpdateCard _updateCard;
        /// <summary>The version the user already heard about.</summary>
        private Version _told;
        private bool _isLooking;

        /// <summary>Looks for a new version at the start and then now and then, so nobody has to ask for it.</summary>
        private void WireUpdates()
        {
            SizeChanged += delegate { ShowUpdateText(); };
            int minutes = 0;
            _looking.Tick += delegate
            {
                // A folder on this PC is looked at every minute, a web page twice an hour.
                minutes++;
                if (AppSettings.LookForUpdates && (!Updates.IsOnline || minutes % 30 == 0)) LookForUpdate();
            };
            Loaded += delegate { if (AppSettings.LookForUpdates) LookForUpdate(); _looking.Start(); };
            Closed += delegate { _looking.Stop(); Corner.Hide(); };
        }

        /// <summary>Looks for a new version in the background and tells about it.</summary>
        private void LookForUpdate()
        {
            if (_isLooking) return;
            _isLooking = true;
            Task.Factory.StartNew(() => Updates.Find()).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                _isLooking = false;
                // Being offline is no reason to bother anyone. Pressing the button shows the reason.
                if (t.Exception != null || t.Result == null) return;
                ShowUpdate(t.Result);
                TellUpdate(t.Result);
            })));
        }

        /// <summary>Shows the card once for each version, and a message from Windows when the app isn't in front.</summary>
        public void TellUpdate(UpdateInfo u)
        {
            if (_told != null && _told >= u.Version) return;
            _told = u.Version;
            HideCard();
            _updateCard = new UpdateCard(u);
            _updateCard.Now += delegate { HideCard(); InstallUpdate(u); };
            _updateCard.Later += delegate { HideCard(); Status("The green button at the top updates whenever you want."); };
            Grid.SetRowSpan(_updateCard, 99);
            Panel.SetZIndex(_updateCard, 900);
            ((Grid)_root).Children.Add(_updateCard);
            Corner.Tell("Version " + u.Version + " is ready!", u.Notes.Count > 0 ? u.Notes[0] : "Click here to update.");
        }

        private void HideCard()
        {
            if (_updateCard != null) ((Grid)_root).Children.Remove(_updateCard);
            _updateCard = null;
        }

        private void ComeForward()
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        /// <summary>Puts the new version in the place of this one and starts it with the same file.</summary>
        private void InstallUpdate(UpdateInfo u)
        {
            if (!ConfirmDiscard()) return;
            try { Updates.Apply(u, Setup.Self); }
            catch (Exception ex) { Log.Write("Updating", ex); Dialog.Show(this, "The update didn't work", "Your version still works.\n\n" + ex.Message, "OK"); return; }
            Reopen();
        }

        private void Reopen()
        {
            Process.Start(new ProcessStartInfo(Setup.Self, _path != null ? "\"" + _path + "\"" : "") { UseShellExecute = false });
            // The question about unsaved changes was just answered.
            _saved = _last;
            Close();
        }

        /// <summary>Closes the app and opens it with the same file, for a new language.</summary>
        private void StartAgain() { if (ConfirmDiscard()) Reopen(); }
    }
}
