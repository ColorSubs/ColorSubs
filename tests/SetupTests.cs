using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace YTColorSubtitles
{
    /// <summary>Installs, updates and removes the program in a test folder: SetupTests.exe this-version.exe newer-version.exe folder</summary>
    public static class SetupTests
    {
        static int passed, failed;

        static void Check(string name, bool ok, string detail = "")
        {
            if (ok) passed++; else failed++;
            Console.WriteLine((ok ? "ok    " : "FAIL  ") + name + (ok ? "" : "  " + detail));
        }

        static string Target(string link)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t), l = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { link });
            return (string)l.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, l, null);
        }

        static string Hash(string file) { using (SHA256 s = SHA256.Create()) return string.Concat(s.ComputeHash(File.ReadAllBytes(file)).Select(b => b.ToString("x2"))); }
        static string Err(Action a) { try { a(); return ""; } catch (Exception ex) { return ex.Message; } }

        static void Shot(Window w, string file)
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -4000; w.Top = 0; w.ShowActivated = false; w.ShowInTaskbar = false;
            w.Show();
            DispatcherFrame f = new DispatcherFrame();
            DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            t.Tick += delegate { t.Stop(); f.Continue = false; };
            t.Start();
            Dispatcher.PushFrame(f);
            FrameworkElement el = (FrameworkElement)w.Content;
            RenderTargetBitmap b = new RenderTargetBitmap((int)(w.ActualWidth * 1.25), (int)(w.ActualHeight * 1.25), 120, 120, PixelFormats.Pbgra32);
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext dc = v.RenderOpen())
            {
                dc.DrawRectangle(Ui.Brush(Ui.Bg), null, new Rect(0, 0, w.ActualWidth, w.ActualHeight));
                dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.None }, null, new Rect(24, 20, el.ActualWidth, el.ActualHeight));
            }
            b.Render(v);
            PngBitmapEncoder e = new PngBitmapEncoder();
            e.Frames.Add(BitmapFrame.Create(b));
            using (Stream s = File.Create(file)) e.Save(s);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            Program.EnableEmbeddedConverter();
            return Run(args[0], args[1], args[2]);
        }

        static int Run(string now, string newer, string root)
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            AppSettings.FileName = Path.Combine(root, "settings.txt");
            VideoMemory.FileName = Path.Combine(root, "videos.txt");
            string first = Path.Combine(root, "Programs", "ColorSubs");
            Setup.Dir = first;
            Setup.StartMenuDir = Path.Combine(root, "Start"); Setup.DesktopDir = Path.Combine(root, "Desk");
            Setup.UninstallKey = @"Software\YTColorSubtitles-Test";
            Setup.ClassesKey = @"Software\YTColorSubtitles-Test-Classes";
            Registry.CurrentUser.DeleteSubKeyTree(Setup.ClassesKey, false);
            Registry.CurrentUser.DeleteSubKeyTree(Setup.UninstallKey, false);
            Func<string> opens = () => { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Setup.ClassesKey + @"\YTColorSubtitles.File\shell\open\command")) return k == null ? "" : (string)k.GetValue(""); };
            // The tests never look at the real page on GitHub.
            Home.Owner = "";
            Updates.SourceFile = Path.Combine(root, "update-source.txt"); Updates.Folder = Path.Combine(root, "updates");
            foreach (string d in new[] { Setup.StartMenuDir, Setup.DesktopDir, Updates.Folder }) Directory.CreateDirectory(d);
            Application app = Program.CreateApplication();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            Check("nothing is installed at first", Setup.Installed == null);
            InstallWindow w = new InstallWindow();
            Shot(w, Path.Combine(root, "install.png"));
            // The window installs the file it runs from, which is this test here, so the installing is done directly.
            w.Close();
            // Folders that can and can't be used.
            string good;
            foreach (string bad in new[] { "", "Programs", "C:", "C:\\", @"Q:\Somewhere", @"C:\Windows\Fonts\App", @"C:\Program Files\App", "C:\\bad<name>|", @"\\server\share" })
            {
                string why = Setup.CheckFolder(bad, out good);
                Check("not possible: \"" + bad + "\"", why != null && good == null, "accepted");
                Console.WriteLine("        " + why);
            }
            Check("a new folder is fine, and isn't made yet", Setup.CheckFolder("  \"" + first + "\\\" ", out good) == null && good == first && !Directory.Exists(first), good);
            Check("a chosen folder gets its own folder inside", Setup.OwnFolder(@"D:\Games") == @"D:\Games\ColorSubs" && Setup.OwnFolder(@"D:\colorsubs") == @"D:\colorsubs" && Setup.OwnFolder(@"D:\yt color subtitles") == @"D:\yt color subtitles");
            Check("the folder window starts at a folder that exists", FolderPicker.Existing(Path.Combine(root, "no", "such", "folder")) == root);
            Setup.Install(now, first, true);
            Check("the program is there", File.Exists(Setup.Exe) && Hash(Setup.Exe) == Hash(now) && Setup.Installed == Setup.Version, "" + Setup.Installed);
            Check("start menu and desktop shortcuts open it", new[] { Setup.StartMenuDir, Setup.DesktopDir }.All(d => string.Equals(Target(Path.Combine(d, Setup.AppName + ".lnk")), Setup.Exe, StringComparison.OrdinalIgnoreCase)));
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Setup.UninstallKey))
                Check("Windows lists it under installed apps", k != null && (string)k.GetValue("DisplayName") == Setup.AppName && (string)k.GetValue("DisplayVersion") == Setup.Version.ToString() && ((string)k.GetValue("UninstallString")).Contains("/uninstall"));

            Check("it is offered under Open with", Setup.HasOpenWith && opens() == "\"" + Setup.Exe + "\" \"%1\"" && Registry.CurrentUser.OpenSubKey(Setup.ClassesKey + @"\.ass\OpenWithProgids").GetValue("YTColorSubtitles.File") != null, opens());

            // Installing again in another folder moves it.
            string second = Path.Combine(root, "Other place", "My Apps");
            // Subtitles that were saved in the installation come along.
            string mine = Path.Combine(first, "Subtitles", "songs", "S\u00E6lan.ass"), outside = Path.Combine(root, "elsewhere.ass");
            Directory.CreateDirectory(Path.GetDirectoryName(mine));
            File.WriteAllText(mine, "my work");
            File.WriteAllText(Path.Combine(first, "Subtitles", "two.ass"), "two");
            File.WriteAllText(outside, "not in there");
            Directory.CreateDirectory(Path.Combine(second, "Subtitles"));
            File.WriteAllText(Path.Combine(second, "Subtitles", "two.ass"), "already there");
            AppSettings.LastFile = mine;
            VideoMemory.Set(mine, "D:\\Videos\\song.mp4", 1234);
            // Shortcuts from before the app got its new name.
            foreach (string d in new[] { Setup.StartMenuDir, Setup.DesktopDir }) File.Move(Path.Combine(d, Setup.AppName + ".lnk"), Path.Combine(d, Setup.OldName + ".lnk"));
            Setup.Install(now, second, false);
            string there = Path.Combine(second, "Subtitles");
            Check("subtitles move along", File.ReadAllText(Path.Combine(there, "songs", "S\u00E6lan.ass")) == "my work" && AppSettings.LastFile == Path.Combine(there, "songs", "S\u00E6lan.ass"), AppSettings.LastFile);
            double spot;
            Check("their videos are still known", VideoMemory.Find(Path.Combine(there, "songs", "S\u00E6lan.ass"), out spot) == "D:\\Videos\\song.mp4" && spot == 1234);
            Check("nothing is written over", File.ReadAllText(Path.Combine(there, "two.ass")) == "already there" && File.ReadAllText(Path.Combine(there, "two (2).ass")) == "two");
            Check("other files stay where they are", File.Exists(outside) && Setup.MovedPath(outside, first, second) == outside && Setup.MovedPath(null, first, second) == null);
            Check("it moves to another folder", File.Exists(Path.Combine(second, Setup.ExeName)) && !Directory.Exists(first) && Setup.SameFolder(Setup.Dir, second));
            Check("old shortcuts got the new name", new[] { Setup.StartMenuDir, Setup.DesktopDir }.All(d => !File.Exists(Path.Combine(d, Setup.OldName + ".lnk"))));
            Check("the shortcuts follow", new[] { Setup.StartMenuDir, Setup.DesktopDir }.All(d => Setup.SameFolder(Path.GetDirectoryName(Target(Path.Combine(d, Setup.AppName + ".lnk"))), second)));
            Check("Windows knows the new folder", Setup.SameFolder(Setup.RegisteredDir(), second) && Setup.Installed == Setup.Version);
            Check("Open with follows", opens().StartsWith("\"" + second), opens());
            // Moving from the settings happens while the program is open. The new copy cleans up when the old one has closed.
            Process old = Process.Start(new ProcessStartInfo(Path.Combine(second, Setup.ExeName)) { WindowStyle = ProcessWindowStyle.Minimized });
            old.WaitForInputIdle(10000);
            Thread.Sleep(1500);
            Setup.Install(now, first, true);
            Check("an open program can be moved too", File.Exists(Path.Combine(first, Setup.ExeName)) && !old.HasExited && Setup.SameFolder(Setup.RegisteredDir(), first));
            Setup.RemoveOld(second);
            Thread.Sleep(1000);
            old.CloseMainWindow();
            if (!old.WaitForExit(6000)) old.Kill();
            for (int i = 0; i < 20 && Directory.Exists(second); i++) Thread.Sleep(400);
            Check("the old copy goes away after it closed", !Directory.Exists(second));
            string[] kept = Directory.GetFiles(Path.Combine(first, "Subtitles"), "*", SearchOption.AllDirectories).Select(Path.GetFileName).OrderBy(n => n).ToArray();
            Check("the subtitles came back too", kept.Length == 3 && AppSettings.LastFile == mine && File.ReadAllText(mine) == "my work", string.Join(", ", kept) + " / " + AppSettings.LastFile);

            // Updates.
            Check("no update folder content means no update", Updates.Find() == null);
            Version next = Setup.Short(new Version(FileVersionInfo.GetVersionInfo(newer).FileVersion));
            File.Copy(newer, Path.Combine(Updates.Folder, "new.exe"));
            Action<string, string> publish = (version, sha) => File.WriteAllText(Path.Combine(Updates.Folder, "update.json"), "{\"version\":\"" + version + "\",\"file\":\"new.exe\",\"sha256\":\"" + sha + "\",\"notes\":[\"One\",\"Two\"]}");
            publish(Setup.Version.ToString(), Hash(newer));
            Check("the same version is no update", Updates.Find() == null);
            publish("0.9.0", Hash(newer));
            Check("an older version is no update", Updates.Find() == null);
            publish(next.ToString(), new string('0', 64));
            UpdateInfo u = Updates.Find();
            Check("a newer version is found, with its news", u != null && u.Version == next && u.Notes.SequenceEqual(new[] { "One", "Two" }));
            string e1 = Err(() => Updates.Apply(u, Setup.Exe));
            Check("a changed file is refused, and the old version stays", e1.Contains("damaged") && Hash(Setup.Exe) == Hash(now), e1);
            publish(next.ToString(), Hash(newer));

            // While the program is running, like in real life.
            Process open = Process.Start(new ProcessStartInfo(Setup.Exe) { WindowStyle = ProcessWindowStyle.Minimized });
            open.WaitForInputIdle(10000);
            Thread.Sleep(1500);
            Check("the installed program starts", !open.HasExited);
            Check("it is seen as open", Setup.IsOpen());
            Updates.Apply(Updates.Find(), Setup.Exe);
            Check("the update replaces the running program", Hash(Setup.Exe) == Hash(newer) && Setup.Installed == next && !open.HasExited);
            open.CloseMainWindow();
            if (!open.WaitForExit(6000)) open.Kill();
            Process again = Process.Start(new ProcessStartInfo(Setup.Exe) { WindowStyle = ProcessWindowStyle.Minimized });
            again.WaitForInputIdle(10000);
            Thread.Sleep(2500);
            Check("the new version starts and tidies up", !again.HasExited && Directory.GetFiles(Setup.Dir).Length == 1 && File.Exists(mine), string.Join(", ", Directory.GetFiles(Setup.Dir).Select(Path.GetFileName)));
            again.CloseMainWindow();
            if (!again.WaitForExit(6000)) again.Kill();

            File.WriteAllText(Updates.SourceFile, "http://example.com/updates");
            Check("updates over plain http are refused", Err(() => Updates.Find()).Contains("https"));
            File.Delete(Updates.SourceFile);

            w = new InstallWindow();
            Shot(w, Path.Combine(root, "install-again.png"));
            w.Close();
            UninstallWindow r = new UninstallWindow();
            Shot(r, Path.Combine(root, "uninstall.png"));
            r.Close();
            File.WriteAllText(Path.Combine(Setup.Dir, "my own file.txt"), "keep");
            Setup.Uninstall(false);
            for (int i = 0; i < 20 && File.Exists(Setup.Exe); i++) Thread.Sleep(500);
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Setup.UninstallKey))
                Check("removing takes away program, shortcuts and entry", !File.Exists(Setup.Exe) && k == null && !Setup.HasOpenWith && Registry.CurrentUser.OpenSubKey(Setup.ClassesKey + @"\.ass\OpenWithProgids").ValueCount == 0 && Directory.GetFiles(Setup.StartMenuDir).Length + Directory.GetFiles(Setup.DesktopDir).Length == 0);
            Check("but no files that aren't its own", File.Exists(Path.Combine(Setup.Dir, "my own file.txt")) && Directory.Exists(SpeechTools.Root));
            Check("and never the subtitles", File.ReadAllText(mine) == "my work" && Directory.GetFiles(Path.Combine(first, "Subtitles"), "*", SearchOption.AllDirectories).Length == 3);
            Directory.Delete(Path.Combine(first, "Subtitles"), true);
            File.Delete(Path.Combine(Setup.Dir, "my own file.txt"));
            Setup.Install(now, first, false);
            Check("no desktop shortcut when it isn't wanted", Directory.GetFiles(Setup.DesktopDir).Length == 0);
            // The browser keeps a helper of this program open as long as YouTube Studio is open. It has no window that somebody could close.
            Check("a copy with a test folder stays away from the real browsers", BrowserLink.KeyRoot.Length > 0);
            Process helper = Process.Start(new ProcessStartInfo(Setup.Exe, "\"" + Path.Combine(root, "firefox.json") + "\" " + BrowserLink.FirefoxId) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true });
            Thread.Sleep(2500);
            Check("the helper of the browser runs without a window", !helper.HasExited && !Setup.IsOpen());
            BrowserLink.Set(true);
            Setup.Uninstall(false);
            Check("removing it ends the helper and tells the browsers", helper.WaitForExit(5000) && !BrowserLink.IsOn);
            Registry.CurrentUser.DeleteSubKeyTree(BrowserLink.KeyRoot.TrimEnd('\\'), false);
            for (int i = 0; i < 20 && Directory.Exists(Setup.Dir); i++) Thread.Sleep(500);
            Check("an empty program folder goes away", !Directory.Exists(Setup.Dir));
            Registry.CurrentUser.DeleteSubKeyTree(Setup.ClassesKey, false);
            Console.WriteLine("passed " + passed + ", failed " + failed);
            return failed == 0 ? 0 : 1;
        }
    }
}