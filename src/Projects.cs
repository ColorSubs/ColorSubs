using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace YTColorSubtitles
{
    /// <summary>What a project card shows besides the name: a picture of the video at the place where somebody stopped, and how much is done.</summary>
    public class ProjectInfo
    {
        public string Picture, When = "", Line = "";
        public int Lines;
        public Color Color = Colors.White;

        public static string Folder = Path.Combine(SpeechTools.Root, "projects");
        private const int Keep = 60;

        public static string PictureFile(string file)
        {
            using (SHA256 sha = SHA256.Create())
                return Path.Combine(Folder, string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(file).ToLowerInvariant())).Take(12).Select(b => b.ToString("x2"))) + ".jpg");
        }

        /// <summary>Today, yesterday, or the day.</summary>
        public static string Day(DateTime time, DateTime now)
        {
            int days = (now.Date - time.Date).Days;
            return days <= 0 ? "today" : days == 1 ? "yesterday" : days < 7 ? days + " days ago" : time.ToString(time.Year == now.Year ? "d MMM" : "d MMM yyyy", Util.Inv);
        }

        /// <summary>Looks into a file. It can take a moment, so it belongs on a background thread.</summary>
        public static ProjectInfo Of(string file)
        {
            ProjectInfo p = new ProjectInfo();
            try
            {
                p.When = Day(File.GetLastWriteTime(file), DateTime.Now);
                if (Path.GetExtension(file).ToLowerInvariant() == ".ass")
                {
                    SubDoc d = SubDoc.ParseAss(File.ReadAllText(file));
                    List<SubLine> lines = d.Lines.Where(l => !l.IsComment && Util.StripTags(l.Text).Trim().Length > 0).ToList();
                    p.Lines = lines.Count;
                    SubLine first = lines.OrderBy(l => l.Start).FirstOrDefault();
                    if (first != null) { p.Line = Util.StripTags(first.Text).Replace('\n', ' ').Trim(); p.Color = TimelineView.Visible(first); }
                }
                string picture = PictureFile(file);
                if (!File.Exists(picture)) Take(file, picture);
                if (File.Exists(picture)) p.Picture = picture;
            }
            // A project without a picture can still be opened.
            catch (Exception) { }
            return p;
        }

        /// <summary>For files from before there were pictures: ffmpeg takes one out of the video.</summary>
        private static void Take(string file, string to)
        {
            double at;
            string video = VideoMemory.Find(file, out at), ffmpeg = SpeechTools.FindOnPath("ffmpeg.exe");
            if (video == null || ffmpeg == null || TubeLink.IdOf(video) != null || !File.Exists(video) || !MediaFiles.Video.Contains(Path.GetExtension(video).ToLowerInvariant())) return;
            Directory.CreateDirectory(Folder);
            // The very first picture is often black.
            string args = "-nostdin -v error -y -ss " + (Math.Max(1000, at) / 1000).ToString("0.0", Util.Inv) + " -i \"" + video + "\" -frames:v 1 -vf scale=480:-2 -q:v 3 \"" + to + "\"";
            using (Process p = Process.Start(new ProcessStartInfo(ffmpeg, args) { UseShellExecute = false, CreateNoWindow = true })) if (!p.WaitForExit(8000)) p.Kill();
        }

        /// <summary>Keeps a picture of the video with its subtitle, the way it is seen right now.</summary>
        public static void Remember(string file, FrameworkElement stage)
        {
            if (stage == null || stage.ActualWidth < 20 || stage.ActualHeight < 20) return;
            try
            {
                double k = 480 / stage.ActualWidth;
                DrawingVisual v = new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
                Vector off = VisualTreeHelper.GetOffset(stage);
                using (DrawingContext d = v.RenderOpen())
                {
                    d.DrawRectangle(Brushes.Black, null, new Rect(0, 0, 480, stage.ActualHeight * k));
                    d.DrawRectangle(new VisualBrush(stage) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(off.X, off.Y, stage.ActualWidth, stage.ActualHeight) }, null, new Rect(0, 0, 480, stage.ActualHeight * k));
                }
                RenderTargetBitmap b = new RenderTargetBitmap(480, Math.Max(2, (int)Math.Round(stage.ActualHeight * k)), 96, 96, PixelFormats.Pbgra32);
                b.Render(v);
                Directory.CreateDirectory(Folder);
                JpegBitmapEncoder e = new JpegBitmapEncoder { QualityLevel = 88 };
                e.Frames.Add(BitmapFrame.Create(b));
                using (MemoryStream m = new MemoryStream()) { e.Save(m); File.WriteAllBytes(PictureFile(file), m.ToArray()); }
                foreach (FileInfo old in new DirectoryInfo(Folder).GetFiles("*.jpg").OrderByDescending(f => f.LastWriteTimeUtc).Skip(Keep)) old.Delete();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (OutOfMemoryException) { }
        }
    }

    /// <summary>A project on the start page. One click goes on with it.</summary>
    public class ProjectCard : Grid
    {
        public const double Wide = 208;
        public event Action Chosen, Gone;
        private readonly Border _picture = new Border { Height = 117, CornerRadius = new CornerRadius(9, 9, 0, 0), ClipToBounds = true };
        private readonly TextBlock _about = new TextBlock { FontSize = 12, Margin = new Thickness(0, 2, 0, 0), Text = " " };

        public ProjectCard(string file)
        {
            Width = Wide;
            Margin = new Thickness(7);
            _picture.Background = new LinearGradientBrush(Ui.Hex("#3A2A7A"), Ui.Hex("#1C1C26"), 50);
            TextBlock name = new TextBlock { Own = true, Text = Path.GetFileNameWithoutExtension(file), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            _about.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            StackPanel words = new StackPanel { Margin = new Thickness(12, 8, 12, 10) };
            words.Children.Add(name);
            words.Children.Add(_about);
            StackPanel all = new StackPanel { Width = Wide - 2 };
            all.Children.Add(_picture);
            all.Children.Add(words);
            Button open = new Button { Content = all, Padding = new Thickness(0), ToolTip = file, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(open, "Open " + Path.GetFileName(file));
            open.Click += delegate { if (Chosen != null) Chosen(); };
            Children.Add(open);
            Button gone = new Button { Content = "\uE711", Width = 24, Height = 24, MinHeight = 24, Padding = new Thickness(0), FontSize = 10, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 6, 0), Opacity = 0, ToolTip = "Take it off this page. The file stays.", Background = new SolidColorBrush(Color.FromArgb(200, 20, 20, 24)), Foreground = Brushes.White };
            gone.SetResourceReference(Control.FontFamilyProperty, "Icons");
            AutomationProperties.SetName(gone, "Take " + Path.GetFileName(file) + " off this page");
            gone.Click += delegate { if (Gone != null) Gone(); };
            Children.Add(gone);
            MouseEnter += delegate { gone.Opacity = 1; };
            MouseLeave += delegate { gone.Opacity = 0; };
            gone.GotKeyboardFocus += delegate { gone.Opacity = 1; };
            gone.LostKeyboardFocus += delegate { gone.Opacity = 0; };
        }

        public void Show(ProjectInfo p)
        {
            _about.Text = p.Lines > 0 ? p.Lines + (p.Lines == 1 ? " subtitle, " : " subtitles, ") + p.When : p.When;
            if (p.Picture != null)
            {
                try
                {
                    BitmapImage b = new BitmapImage();
                    b.BeginInit();
                    b.CacheOption = BitmapCacheOption.OnLoad;
                    b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                    b.UriSource = new Uri(p.Picture);
                    b.EndInit();
                    b.Freeze();
                    _picture.Background = new ImageBrush(b) { Stretch = Stretch.UniformToFill };
                    _picture.Child = null;
                    return;
                }
                catch (IOException) { }
                catch (NotSupportedException) { }
            }
            // Without a video, the first subtitle is the picture.
            _picture.Child = new TextBlock { Own = true, Text = p.Line.Length > 0 ? p.Line : "\u266A", Foreground = Ui.Brush(p.Color), FontSize = 15, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 66, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0) };
        }

        /// <summary>Looks into the file without making anybody wait.</summary>
        public void Read(string file)
        {
            Task.Factory.StartNew(() => ProjectInfo.Of(file)).ContinueWith(t => { if (t.Exception == null) Dispatcher.BeginInvoke(new Action(() => Show(t.Result))); });
        }
    }
}
