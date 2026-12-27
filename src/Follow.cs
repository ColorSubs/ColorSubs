using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace YTColorSubtitles
{
    // "Follow": a click on somebody in the video, and the subtitle moves along with them.
    public partial class MainWindow
    {
        private TrackJob _follow;
        private bool _pickSpot;

        private void WireFollow()
        {
            Get<Button>("FollowBtn").Click += delegate { FollowClick(); };
            Preview.Picked += StartFollow;
        }

        /// <summary>Called when another subtitle is selected.</summary>
        private void ShowFollow()
        {
            Button b = Get<Button>("FollowBtn");
            bool has = Current != null && Track.Has(Current);
            b.Content = _pickSpot || _follow != null ? "Cancel" : has ? "Stop following" : "Follow";
            b.ToolTip = has ? "The subtitle stays in one place again" : "The subtitle moves along with somebody in the video. Click here, and then click them.";
            if (_pickSpot && Current == null) StopFollow();
        }

        private void Pill(string text)
        {
            Get<Border>("FollowPill").Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
            Get<TextBlock>("FollowText").Text = text ?? "";
        }

        private bool IsFollowing { get { return _pickSpot || _follow != null; } }

        private void StopFollow()
        {
            if (_follow != null) _follow.Stop();
            _follow = null;
            _pickSpot = false;
            Preview.Picks = false;
            Pill(null);
            ShowFollow();
        }

        private void FollowClick()
        {
            if (IsFollowing) { StopFollow(); return; }
            List<SubLine> lines = Selected.Where(l => !l.IsComment).ToList();
            if (lines.Count == 0) return;
            if (lines.All(Track.Has))
            {
                foreach (SubLine l in lines) l.Effect = "";
                Commit(null);
                LoadEditor();
                Status(lines.Count == 1 ? "The subtitle stays in one place again." : "The subtitles stay in one place again.");
                return;
            }
            string video = _mediaPath;
            if (!_hasVideo || video == null || !File.Exists(video)) { Dialog.Show(this, "This needs the video on this PC", _tube != null ? "A YouTube link can only be played, but the app has to look at the pictures of the video. Open the video file with Load video." : "Open your video first. Then the app can look at its pictures.", "OK"); return; }
            if (!TrackJob.CanRead) { Dialog.Show(this, "This needs the speech helpers", "They can read the pictures of a video too. Use Magic or Speech to text once, and the app gets them.", "OK"); return; }
            Pause();
            // The click only makes sense while the subtitle can be seen.
            SubLine now = lines.FirstOrDefault(l => l.Start <= _pos && _pos < l.End);
            if (now == null) Seek(lines[0].Start + Math.Min(300, lines[0].Duration / 2.0));
            _pickSpot = true;
            Preview.Picks = true;
            Pill(lines.Count == 1 ? "Click what the subtitle should follow" : "Click what the " + lines.Count + " subtitles should follow");
            ShowFollow();
        }

        /// <param name="at">The place of the click as a part of the picture.</param>
        private void StartFollow(Point at)
        {
            if (!_pickSpot) return;
            _pickSpot = false;
            Preview.Picks = false;
            List<SubLine> lines = Selected.Where(l => !l.IsComment).ToList();
            if (lines.Count == 0) { StopFollow(); return; }
            TrackJob job = new TrackJob
            {
                Video = _mediaPath, Width = Preview.ActualWidth, Height = Preview.ActualHeight, At = _pos, X = at.X * 100, Y = at.Y * 100,
                From = Math.Min(_pos, lines.Min(l => l.Start)), To = Math.Max(_pos + 100, lines.Max(l => l.End))
            };
            job.Progress = p => Dispatcher.BeginInvoke(new Action(() => { if (_follow == job) Pill("Following" + " " + Math.Round(p * 100) + "%"); }));
            _follow = job;
            Pill("Following");
            ShowFollow();
            Task.Factory.StartNew(job.Run, TaskCreationOptions.LongRunning).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                // Somebody has called it off, or started again.
                if (_follow != job) return;
                _follow = null;
                StopFollow();
                if (t.Exception != null) { Dialog.Show(this, "That didn't work", t.Exception.InnerException.Message, "OK"); return; }
                if (job.Problem != null) { Dialog.Show(this, "That didn't work", job.Problem, "OK"); return; }
                UseTrack(job, lines.Where(_doc.Lines.Contains).ToList());
            })));
        }

        private void UseTrack(TrackJob job, List<SubLine> lines)
        {
            int done = 0;
            foreach (SubLine l in lines)
            {
                RichLine r = RichLine.Parse(l.Text, l.StyleObject, l.Duration);
                if (r.Advanced || r.HasMove) continue;
                // Somebody who put it next to the person before keeps that distance. Otherwise it comes to them: above, or below when there is no room.
                if (r.PosX == null || r.PosY == null || CrewPreset.SitsInRow(_doc, l))
                {
                    double y = job.Y - 13 > 6 ? job.Y - 13 : job.Y + 15;
                    r.Align = 5;
                    r.PosX = Math.Round(_doc.ResX * job.X / 100, 1);
                    r.PosY = Math.Round(_doc.ResY * y / 100, 1);
                    l.Text = r.ToAss(l.StyleObject, l.Duration);
                }
                l.Effect = job.Result.For(l.Start, l.End);
                done++;
            }
            if (done == 0) { Status("These subtitles are moved by their own codes. Change them in the code box."); return; }
            Commit(null);
            LoadEditor();
            RunPreview();
            double gone = job.LostAt ?? job.HiddenUntil ?? -1;
            if (gone >= 0)
                Dialog.Show(this, job.LostAt != null ? "I can't see it anymore from " + Util.Time((long)gone) + " on" : "I can't see it before " + Util.Time((long)gone), job.LostAt != null
                    ? "Until then the subtitle follows it, and then it stays where it is. That is right when there is a cut. If not, click Stop following and try another spot, like an edge or a face."
                    : "Until then the subtitle waits at that place, and then it follows. That is right when there is a cut. If not, click Stop following and try another spot, like an edge or a face.", "OK");
            Status(done == 1 ? "The subtitle follows it now. Drag the subtitle to put it closer or farther away." : done + " subtitles follow it now. Drag one to put it closer or farther away.");
        }
    }
}
