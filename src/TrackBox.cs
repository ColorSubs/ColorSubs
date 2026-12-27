using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace YTColorSubtitles
{
    public partial class MainWindow
    {
        private bool _fillingTracks;

        private void WireTracks()
        {
            SoundTracks.Wanted = () => AppSettings.Get("tracklanguage", "");
            SoundTracks.Want = l => AppSettings.Set("tracklanguage", l);
            ComboBox box = Get<ComboBox>("TrackBox");
            box.SelectionChanged += delegate
            {
                ComboBoxItem i = box.SelectedItem as ComboBoxItem;
                if (_fillingTracks || i == null || _mediaPath == null) return;
                SoundTracks.Choose(_mediaPath, (int)i.Tag);
                UseTrack(true);
            };
        }

        /// <summary>Shows the choice of sounds when a video has more than one.</summary>
        private void ShowTracks()
        {
            ComboBox box = Get<ComboBox>("TrackBox");
            box.Visibility = Visibility.Collapsed;
            string path = _mediaPath;
            if (path == null || !File.Exists(path)) return;
            Task.Factory.StartNew(() => { List<SoundTrack> all = SoundTracks.Of(path); if (all.Count > 1) SoundTracks.Chosen(path); return all; }).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (t.Exception != null || _mediaPath != path || t.Result.Count < 2) return;
                _fillingTracks = true;
                box.Items.Clear();
                foreach (SoundTrack s in t.Result) box.Items.Add(new ComboBoxItem { Content = s.Label, Tag = s.Number });
                box.SelectedIndex = SoundTracks.Chosen(path);
                _fillingTracks = false;
                box.Visibility = Visibility.Visible;
                if (SoundTracks.Mark(path).Length > 0) UseTrack(false);
            })));
        }

        /// <summary>Uses another sound of the video. Windows can only play the normal one, so the preview needs a copy for that.</summary>
        private void UseTrack(bool asked)
        {
            string path = _mediaPath, copy = MediaCopy.Existing(path);
            double at = _pos;
            ReadSound();
            string name = SoundTracks.Of(path)[SoundTracks.Chosen(path)].Label;
            if (SoundTracks.Mark(path).Length == 0 || copy != null)
            {
                string file = copy ?? path;
                if (Media.Source != null && string.Equals(Media.Source.LocalPath, file, StringComparison.OrdinalIgnoreCase)) return;
                CloseVideo();
                _resumeAt = at;
                PlayFile(file);
                return;
            }
            if (!asked) { Status("The app listens to " + name + ". The preview still plays the other sound. Choose it at the video to hear it here too."); return; }
            if (Dialog.Show(this, "Hear it here too?", "Speech to text and the waves use " + name + " now.\n\nWindows can only play the normal sound of a video. To hear this one in the preview, the app makes a small copy first. You can go on working, and your video isn't changed.", "Make a copy", "Not now") != 0) return;
            _resumeAt = at;
            MakeCopy(path, false);
        }
    }
}
