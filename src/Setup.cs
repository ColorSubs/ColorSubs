using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace YTColorSubtitles
{
    /// <summary>
    /// Installs this program for the current user, without administrator rights. The setup file is the program itself:
    /// when its file name has "Setup" in it, it opens the install window instead of the editor.
    /// </summary>
    public static class Setup
    {
        // The app was called "YT Color Subtitles" up to version 2.1. The program file, the key and the folder for settings keep that name inside, so
        // that everybody who has it already keeps their settings and shortcuts, and the Update button goes on working.
        public const string AppName = "ColorSubs", OldName = "YT Color Subtitles", ExeName = "YTColorSubtitles.exe";

        // Not constants, so the tests can install somewhere else.
        // The order matters: the folder is looked up with the key.
        public static string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\YTColorSubtitles";
        public static string ClassesKey = @"Software\Classes";
        public static string DefaultDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);
        /// <summary>Where the program is installed, or will be.</summary>
        public static string Dir = RegisteredDir() ?? DefaultDir;
        public static string StartMenuDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        public static string DesktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        public static string Exe { get { return Path.Combine(Dir, ExeName); } }
        public static string Self { get { return typeof(Setup).Assembly.Location; } }
        public static Version Version { get { return Short(typeof(Setup).Assembly.GetName().Version); } }
        /// <summary>What is new in this version, as it was written down when it was made.</summary>
        public static string[] News
        {
            get
            {
                object[] all = typeof(Setup).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false);
                string text = all.Cast<System.Reflection.AssemblyMetadataAttribute>().Where(a => a.Key == "News").Select(a => a.Value).FirstOrDefault();
                return string.IsNullOrEmpty(text) ? new string[0] : text.Split(new[] { " | " }, StringSplitOptions.RemoveEmptyEntries);
            }
        }

        public static Version Short(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }

        public static bool IsSetupFile { get { return Path.GetFileNameWithoutExtension(Self).IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0; } }
        public static bool RunsInstalled { get { return string.Equals(Path.GetFullPath(Self), Path.GetFullPath(Exe), StringComparison.OrdinalIgnoreCase); } }

        /// <summary>The version that is installed now, or null.</summary>
        public static Version Installed
        {
            get
            {
                Version v;
                return File.Exists(Exe) && Version.TryParse(FileVersionInfo.GetVersionInfo(Exe).FileVersion ?? "", out v) ? Short(v) : null;
            }
        }

        /// <summary>The folder Windows has on record, or null when the program isn't there (anymore).</summary>
        public static string RegisteredDir()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(UninstallKey))
            {
                string dir = k == null ? null : k.GetValue("InstallLocation") as string;
                return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, ExeName)) ? dir : null;
            }
        }

        /// <summary>Installs into the given folder. A program that was installed somewhere else moves there.</summary>
        public static void Install(string from, string folder, bool desktop)
        {
            string old = RegisteredDir();
            if (old == null) SetOpenWith(true, Path.Combine(folder, ExeName));
            Directory.CreateDirectory(folder);
            Swap(from, Path.Combine(folder, ExeName));
            Dir = folder;
            RenameShortcuts();
            Shortcut(Path.Combine(StartMenuDir, AppName + ".lnk"));
            string onDesktop = Path.Combine(DesktopDir, AppName + ".lnk");
            // A shortcut that is already there would point to the old folder.
            if (desktop || File.Exists(onDesktop)) Shortcut(onDesktop);
            Register();
            if (old != null && !SameFolder(old, folder)) { MoveSubtitles(old, folder); RemoveFiles(old); }
        }

        // ---------------------------------------------------------------- The user's subtitles

        public static string SubtitlesIn(string dir) { return Path.Combine(dir, "Subtitles"); }

        /// <summary>Where a file is after the app moved from one folder to another. Files outside of its Subtitles folder didn't move.</summary>
        public static string MovedPath(string path, string from, string to)
        {
            string old = SubtitlesIn(Path.GetFullPath(from)) + "\\";
            if (string.IsNullOrEmpty(path) || !path.StartsWith(old, StringComparison.OrdinalIgnoreCase)) return path;
            string moved = Path.Combine(SubtitlesIn(to), path.Substring(old.Length));
            return File.Exists(moved) ? moved : path;
        }

        /// <summary>Takes the Subtitles folder along to the new place. A file is only deleted after its copy turned out to be complete.</summary>
        public static void MoveSubtitles(string from, string to)
        {
            string old = SubtitlesIn(from), last = AppSettings.LastFile;
            if (!Directory.Exists(old)) return;
            foreach (string file in Directory.GetFiles(old, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(SubtitlesIn(to), file.Substring(old.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                // Never write over a file that is already there.
                for (int i = 2; File.Exists(target); i++) target = Path.Combine(SubtitlesIn(to), Path.GetDirectoryName(file.Substring(old.Length + 1)), Path.GetFileNameWithoutExtension(file) + " (" + i + ")" + Path.GetExtension(file));
                File.Copy(file, target);
                if (File.ReadAllBytes(target).SequenceEqual(File.ReadAllBytes(file))) File.Delete(file);
            }
            foreach (string dir in Directory.GetDirectories(old, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).Concat(new[] { old }))
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            string now = MovedPath(last, from, to);
            if (now != last) AppSettings.LastFile = now;
            VideoMemory.Moved(p => MovedPath(p, from, to));
        }

        /// <summary>After a move, the new program deletes the old one as soon as that has closed.</summary>
        public static void RemoveOld(string dir)
        {
            if (!File.Exists(Path.Combine(dir, ExeName)) || SameFolder(dir, Path.GetDirectoryName(Self))) return;
            Task.Factory.StartNew(() =>
            {
                for (int i = 0; i < 15 && File.Exists(Path.Combine(dir, ExeName)); i++) { Thread.Sleep(600); RemoveFiles(dir); }
            });
        }

        /// <summary>Shortcuts with the old name get the new one. Only the ones that open this program.</summary>
        private static void RenameShortcuts()
        {
            foreach (string dir in new[] { StartMenuDir, DesktopDir })
                try
                {
                    string old = Path.Combine(dir, OldName + ".lnk");
                    if (!File.Exists(old)) continue;
                    if (!File.Exists(LinkIn(dir))) Shortcut(LinkIn(dir));
                    File.Delete(old);
                }
                // Then both stay, and both open the app.
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (COMException) { }
        }

        private static string LinkIn(string dir) { return Path.Combine(dir, AppName + ".lnk"); }
        public static bool HasShortcut(string dir) { return File.Exists(LinkIn(dir)); }
        public static void SetShortcut(string dir, bool on) { if (on) Shortcut(LinkIn(dir)); else File.Delete(LinkIn(dir)); }

        // ---------------------------------------------------------------- "Open with"

        private static readonly string[] SubtitleFiles = { ".ass", ".ssa", ".srt", ".vtt", ".sbv", ".ytt" };
        private const string FileClass = "YTColorSubtitles.File";

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int what, uint flags, IntPtr a, IntPtr b);

        public static bool HasOpenWith { get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ClassesKey + "\\" + FileClass)) return k != null; } }
        public static void SetOpenWith(bool on) { SetOpenWith(on, Exe); }

        /// <summary>Puts the app in the "Open with" list of subtitle files. It never changes which app opens them by default.</summary>
        private static void SetOpenWith(bool on, string exe)
        {
            string command = "\"" + exe + "\" \"%1\"", app = ClassesKey + "\\Applications\\" + ExeName;
            if (on)
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(ClassesKey + "\\" + FileClass)) k.SetValue("", "Subtitles");
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(ClassesKey + "\\" + FileClass + "\\DefaultIcon")) k.SetValue("", exe);
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(ClassesKey + "\\" + FileClass + "\\shell\\open\\command")) k.SetValue("", command);
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(app)) k.SetValue("FriendlyAppName", AppName);
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(app + "\\shell\\open\\command")) k.SetValue("", command);
            }
            else
            {
                Registry.CurrentUser.DeleteSubKeyTree(ClassesKey + "\\" + FileClass, false);
                Registry.CurrentUser.DeleteSubKeyTree(app, false);
            }
            foreach (string ext in SubtitleFiles)
            {
                if (on) using (RegistryKey k = Registry.CurrentUser.CreateSubKey(ClassesKey + "\\" + ext + "\\OpenWithProgids")) k.SetValue(FileClass, "");
                else using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ClassesKey + "\\" + ext + "\\OpenWithProgids", true)) if (k != null) k.DeleteValue(FileClass, false);
            }
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }

        public static bool SameFolder(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Deletes only this program's own files, and then the folder if nothing else is in it.</summary>
        private static void RemoveFiles(string dir)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir, ExeName + "*").Where(f => Path.GetFileName(f) == ExeName || f.EndsWith(".old") || f.EndsWith(".new"))) File.Delete(f);
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
            // It is still open. An old copy that stays behind does no harm.
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>What the folder window returns, with a folder of its own for the program inside it.</summary>
        public static string OwnFolder(string picked)
        {
            string last = Path.GetFileName(picked.TrimEnd('\\'));
            bool own = string.Equals(last, AppName, StringComparison.OrdinalIgnoreCase) || string.Equals(last, OldName, StringComparison.OrdinalIgnoreCase) || File.Exists(Path.Combine(picked, ExeName));
            return own ? picked : Path.Combine(picked, AppName);
        }

        /// <summary>Checks a folder before anything is copied. Returns what is wrong with it, or null, and the complete path.</summary>
        public static string CheckFolder(string typed, out string folder)
        {
            folder = null;
            string s = Environment.ExpandEnvironmentVariables((typed ?? "").Trim().Trim('"'));
            if (s.Length < 3 || !char.IsLetter(s[0]) || s[1] != ':' || (s[2] != '\\' && s[2] != '/')) return "Write a complete path, like D:\\Programs\\" + AppName + ".";
            try { s = Path.GetFullPath(s).TrimEnd('\\'); }
            catch (Exception) { return "This isn't a path Windows can use."; }
            if (s.Length < 4) return "Choose a folder on the drive, not the whole drive.";
            if (!Directory.Exists(s.Substring(0, 3))) return "There is no drive " + s.Substring(0, 2) + " on this PC.";
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if ((s + "\\").StartsWith(windows + "\\", StringComparison.OrdinalIgnoreCase)) return "That folder belongs to Windows. Choose another one.";
            bool made = !Directory.Exists(s);
            try
            {
                Directory.CreateDirectory(s);
                string probe = Path.Combine(s, "ytcs-" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                if (made) Directory.Delete(s);
            }
            catch (UnauthorizedAccessException) { return "Windows only lets administrators put files there. Choose a folder of your own, or one on another drive."; }
            catch (IOException ex) { return "This folder can't be used. " + ex.Message; }
            catch (ArgumentException) { return "This isn't a path Windows can use."; }
            catch (NotSupportedException) { return "This isn't a path Windows can use."; }
            folder = s;
            return null;
        }

        /// <summary>Puts a new program file in place. Windows doesn't allow replacing a running program, but it does allow renaming it.</summary>
        public static void Swap(string from, string target)
        {
            string fresh = target + ".new", old = target + ".old";
            File.Copy(from, fresh, true);
            // A file from the internet carries a mark that makes Windows ask again on every start.
            DeleteFile(fresh + ":Zone.Identifier");
            if (File.Exists(target))
            {
                if (File.Exists(old)) try { File.Delete(old); } catch (UnauthorizedAccessException) { old = target + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".old"; }
                File.Move(target, old);
            }
            try { File.Move(fresh, target); }
            catch
            {
                if (!File.Exists(target) && File.Exists(old)) File.Move(old, target);
                throw;
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool DeleteFile(string name);

        /// <summary>Tidies up after an update, and tells Windows about the new version. Called when the editor starts.</summary>
        public static void AfterStart()
        {
            BrowserLink.Refresh();
            string dir = Path.GetDirectoryName(Self), name = Path.GetFileName(Self);
            Task.Factory.StartNew(() =>
            {
                for (int i = 0; i < 10; i++)
                {
                    bool left = false;
                    foreach (string f in Directory.GetFiles(dir, name + "*.old").Concat(Directory.GetFiles(dir, name + ".new")))
                    {
                        // The old program may still be closing.
                        try { File.Delete(f); }
                        catch (IOException) { left = true; }
                        catch (UnauthorizedAccessException) { left = true; }
                    }
                    if (!left) return;
                    Thread.Sleep(700);
                }
            });
            if (!RunsInstalled) return;
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(UninstallKey))
                if (k != null && (string)k.GetValue("DisplayVersion") == Version.ToString()) return;
            RenameShortcuts();
            Register();
        }

        private static void Register()
        {
            // The program may have a new place.
            if (HasOpenWith) SetOpenWith(true);
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", AppName);
                k.SetValue("DisplayVersion", (Installed ?? Version).ToString());
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Dir);
                k.SetValue("UninstallString", "\"" + Exe + "\" /uninstall");
                k.SetValue("NoModify", 1);
                k.SetValue("NoRepair", 1);
                k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024));
            }
        }

        private static void Shortcut(string path)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            object link = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
            Type l = link.GetType();
            l.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { Exe });
            l.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { Dir });
            l.InvokeMember("Description", BindingFlags.SetProperty, null, link, new object[] { "Subtitles with colors, glow and effects" });
            l.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            Marshal.FinalReleaseComObject(link);
            Marshal.FinalReleaseComObject(shell);
        }

        /// <summary>Removes the program. Its own files can only go after it has closed, so a small hidden command does that part.</summary>
        public static void Uninstall(bool speechToo)
        {
            foreach (string dir in new[] { StartMenuDir, DesktopDir })
            {
                foreach (string name in new[] { AppName, OldName })
                {
                    string link = Path.Combine(dir, name + ".lnk");
                    if (File.Exists(link)) File.Delete(link);
                }
            }
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            SetOpenWith(false);
            BrowserLink.Set(false);
            // A browser can still have its helper open, and nobody could close that by hand.
            foreach (Process p in Running(false))
            {
                try { p.Kill(); p.WaitForExit(3000); }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
            }
            if (speechToo && Directory.Exists(SpeechTools.Root)) Directory.Delete(SpeechTools.Root, true);
            // Only this program's own files, and then the folder if nothing else is in it.
            Process.Start(new ProcessStartInfo("cmd.exe", "/d /c ping -n 3 127.0.0.1 >nul & del /q \"" + Exe + "\" \"" + Exe + "*.old\" \"" + Exe + ".new\" & rmdir \"" + Dir + "\"")
            {
                CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath()
            });
        }

        /// <summary>Other windows of the installed program that are still open.</summary>
        public static bool IsOpen() { return Running(true).Count > 0; }

        /// <summary>The installed program as it runs now: with a window, or without one, because a browser started it for the extension.</summary>
        private static List<Process> Running(bool window)
        {
            int me = Process.GetCurrentProcess().Id;
            List<Process> all = new List<Process>();
            foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)))
            {
                try { if (p.Id != me && string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase) && (p.MainWindowHandle != IntPtr.Zero) == window) all.Add(p); }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
            }
            return all;
        }

        // ---------------------------------------------------------------- Started from inside another app

        /// <summary>
        /// Lets the Windows desktop start this file once more, and returns true when that was done.
        /// Programs that are started from inside a Store app (like the Claude app) write to a private copy of the program folder and the
        /// registry. The installation would then not exist for the rest of Windows, and there is no reliable way to notice it.
        /// </summary>
        public static bool RestartOutside()
        {
            string mark = Path.Combine(SpeechTools.Root, "setup-started.txt");
            bool second = File.Exists(mark) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(mark)).TotalSeconds < 30;
            if (second) { File.Delete(mark); return false; }
            Directory.CreateDirectory(SpeechTools.Root);
            File.WriteAllText(mark, "The setup was started again by the Windows desktop.");
            Process.Start("explorer.exe", "\"" + Self + "\"");
            return true;
        }
    }
    /// <summary>What the Update button finds.</summary>
    public class UpdateInfo
    {
        public Version Version;
        public string File, Sha256;
        public List<string> Notes = new List<string>();
    }

    /// <summary>
    /// Looks for a newer version. New versions are put in a folder on this PC, or on a web page when that is written in update-source.txt.
    /// The place holds update.json: {"version": "1.5.0", "file": "YTColorSubtitles.exe", "sha256": "...", "notes": ["What is new"]}
    /// </summary>
    public static class Updates
    {
        public static string SourceFile = Path.Combine(SpeechTools.Root, "update-source.txt");
        public static string Folder = Path.Combine(SpeechTools.Root, "updates");

        public static string Source
        {
            get
            {
                string s = File.Exists(SourceFile) ? File.ReadAllText(SourceFile).Trim() : "";
                // Whoever builds the app on this PC gets their own versions first. Everybody else has nothing in that folder.
                return s.Length > 0 ? s : Home.IsPublic && !File.Exists(Path.Combine(Folder, "update.json")) ? Home.Newest : Folder;
            }
        }

        /// <summary>True when new versions come from a web page and not from a folder on this PC.</summary>
        public static bool IsOnline
        {
            get
            {
                try { return IsWeb(Source); }
                catch (IOException) { return true; }
                catch (UnauthorizedAccessException) { return true; }
            }
        }

        private static bool IsWeb(string s) { return s.IndexOf("://", StringComparison.Ordinal) > 0; }

        private static byte[] Read(string name)
        {
            string source = Source;
            if (!IsWeb(source)) return File.ReadAllBytes(Path.Combine(source, Path.GetFileName(name)));
            if (!source.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Updates from the internet must come from an https address.");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (WebClient c = new WebClient())
            {
                c.Headers["User-Agent"] = "ColorSubs";
                return c.DownloadData(source.TrimEnd('/') + "/" + name);
            }
        }

        /// <summary>The newest version, or null when this is the newest one.</summary>
        public static UpdateInfo Find()
        {
            string source = Source;
            if (!IsWeb(source) && !File.Exists(Path.Combine(source, "update.json"))) return null;
            Dictionary<string, object> j = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(Read("update.json")).TrimStart('\uFEFF'));
            UpdateInfo u = new UpdateInfo { Version = Setup.Short(new Version((string)j["version"])), File = (string)j["file"], Sha256 = ((string)j["sha256"]).ToLowerInvariant() };
            object notes;
            if (j.TryGetValue("notes", out notes)) u.Notes = ((object[])notes).Select(n => (string)n).ToList();
            return u.Version > Setup.Version ? u : null;
        }

        /// <summary>Gets the new version, checks that it is complete and unchanged, and puts it in the place of this one.</summary>
        public static void Apply(UpdateInfo u, string target)
        {
            byte[] data = Read(u.File);
            string got;
            using (SHA256 sha = SHA256.Create()) got = string.Concat(sha.ComputeHash(data).Select(b => b.ToString("x2")));
            if (got != u.Sha256) throw new InvalidDataException("The new version is damaged or was changed, so it wasn't used.");
            string temp = Path.Combine(Path.GetTempPath(), "YTColorSubtitles-" + Guid.NewGuid().ToString("N") + ".exe");
            File.WriteAllBytes(temp, data);
            try { Setup.Swap(temp, target); }
            finally { File.Delete(temp); }
        }
    }

    public class InstallWindow : DarkWindow
    {
        private readonly TextBlock _text = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
        private readonly CheckBox _desktop = new CheckBox { Content = "Put a shortcut on the desktop", IsChecked = true, Margin = new Thickness(0, 14, 0, 0) };
        private readonly TextBox _folder = new TextBox { Text = Setup.Dir };
        private readonly Button _pick = new Button { Content = "Choose folder", Margin = new Thickness(6, 0, 0, 0) };
        private readonly TextBlock _problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Foreground = Ui.Brush(Ui.Hex(Look.IsLight ? "#C62828" : "#FF8A80")), Visibility = Visibility.Collapsed };
        private readonly StackPanel _where = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        private readonly Button _go = new Button { MinWidth = 110, IsDefault = true }, _close = new Button { Content = "Cancel", MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        private bool _done;

        public InstallWindow()
        {
            Title = "Install " + Setup.AppName;
            Width = 520; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Version have = Setup.Installed;
            StackPanel p = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
            StackPanel title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            using (Stream s = typeof(InstallWindow).Assembly.GetManifestResourceStream("app.ico"))
                title.Children.Add(new Image { Width = 40, Height = 40, Margin = new Thickness(0, 0, 14, 0), Source = new System.Windows.Media.Imaging.IconBitmapDecoder(s, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames.OrderBy(f => f.PixelWidth).Last() });
            title.Children.Add(new TextBlock { Text = Setup.AppName + " " + Setup.Version, FontSize = 19, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            p.Children.Add(title);
            _text.Text = have == null ? "Colored subtitles, karaoke and speech to text for YouTube. It installs only for you and needs no administrator password."
                : have == Setup.Version ? "This version is already installed. You can install it again to repair it."
                : have > Setup.Version ? "A newer version (" + have + ") is already installed. Installing this one takes you back to " + Setup.Version + "."
                : "Version " + have + " is installed now. This updates it to " + Setup.Version + ". Your subtitles and speech models stay.";
            _go.Content = have != null && have < Setup.Version ? "Update" : "Install";
            _go.SetResourceReference(StyleProperty, "Primary");
            p.Children.Add(_text);
            System.Windows.Automation.AutomationProperties.SetName(_folder, "Install in this folder");
            _where.Children.Add(new TextBlock { Text = "Install in this folder", Margin = new Thickness(0, 0, 0, 5) });
            DockPanel line = new DockPanel();
            DockPanel.SetDock(_pick, Dock.Right);
            line.Children.Add(_pick);
            line.Children.Add(_folder);
            _where.Children.Add(line);
            _where.Children.Add(_problem);
            p.Children.Add(_where);
            p.Children.Add(_desktop);
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
            row.Children.Add(_go);
            row.Children.Add(_close);
            p.Children.Add(row);
            Content = p;
            _folder.TextChanged += delegate { _problem.Visibility = Visibility.Collapsed; };
            _pick.Click += delegate
            {
                string picked = FolderPicker.Show(this, Lang.T("Choose where to install " + Setup.AppName), _folder.Text);
                if (picked != null) _folder.Text = Setup.OwnFolder(picked);
            };
            _go.Click += delegate { if (_done) { Process.Start(Setup.Exe); Close(); } else Install(); };
            _close.Click += delegate { Close(); };
        }

        /// <summary>Checks the folder in the box, and says what is wrong with it.</summary>
        public bool FolderIsFine(out string folder)
        {
            string problem = Setup.CheckFolder(_folder.Text, out folder);
            _problem.Text = problem ?? "";
            _problem.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
            return problem == null;
        }

        private void Install()
        {
            string folder;
            if (!FolderIsFine(out folder)) return;
            try { Setup.Install(Setup.Self, folder, _desktop.IsChecked == true); }
            catch (Exception ex) { _text.Text = "It couldn't be installed. " + ex.Message; return; }
            _done = true;
            _text.Text = "Installed. You'll find it in the Start menu" + (_desktop.IsChecked == true ? " and on the desktop." : ".") + (Setup.IsOpen() ? " It is open right now, so close it once to get the new version." : "");
            _desktop.Visibility = _where.Visibility = Visibility.Collapsed;
            _go.Content = "Open it";
            _close.Content = "Close";
        }
    }

    /// <summary>The normal Windows window for choosing a folder. .NET Framework only has the old tree view.</summary>
    public static class FolderPicker
    {
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        private class FileOpenDialog { }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(uint count, IntPtr types);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr bind, ref Guid handler, ref Guid id, out IntPtr result);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(string path, IntPtr bind, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

        /// <summary>Returns the chosen folder, or null when it was cancelled.</summary>
        public static string Show(Window owner, string title, string startAt)
        {
            const uint PickFolders = 0x20, RealFolders = 0x40, PathMustExist = 0x800;
            IFileDialog d = (IFileDialog)new FileOpenDialog();
            try
            {
                uint options;
                d.GetOptions(out options);
                d.SetOptions(options | PickFolders | RealFolders | PathMustExist);
                d.SetTitle(title);
                string at = Existing(startAt);
                if (at != null)
                {
                    Guid id = typeof(IShellItem).GUID;
                    IShellItem start;
                    try { SHCreateItemFromParsingName(at, IntPtr.Zero, ref id, out start); d.SetFolder(start); }
                    catch (COMException) { }
                    catch (IOException) { }
                }
                if (d.Show(new System.Windows.Interop.WindowInteropHelper(owner).Handle) != 0) return null;
                IShellItem result;
                d.GetResult(out result);
                string path;
                result.GetDisplayName(0x80058000, out path);
                return path;
            }
            finally { Marshal.FinalReleaseComObject(d); }
        }

        /// <summary>The closest folder that exists already, because the program's own folder often doesn't yet.</summary>
        public static string Existing(string path)
        {
            try
            {
                string p = Path.GetFullPath((path ?? "").Trim());
                while (p != null && !Directory.Exists(p)) p = Path.GetDirectoryName(p);
                return p;
            }
            catch (Exception) { return null; }
        }
    }

    public class UninstallWindow : DarkWindow
    {
        public UninstallWindow()
        {
            Title = "Uninstall " + Setup.AppName;
            Width = 440; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            string mine = Setup.SubtitlesIn(Setup.Dir);
            bool any = Directory.Exists(mine) && Directory.EnumerateFiles(mine, "*", SearchOption.AllDirectories).Any();
            TextBlock text = new TextBlock { Text = "This removes the program and its shortcuts. Your subtitle files stay" + (any ? " in " + mine + "." : "."), TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
            CheckBox speech = new CheckBox { Content = "Also delete the speech tools and models (several GB)", Margin = new Thickness(0, 14, 0, 0), Visibility = Directory.Exists(SpeechTools.Root) ? Visibility.Visible : Visibility.Collapsed };
            Button go = new Button { Content = "Uninstall", MinWidth = 96 }, close = new Button { Content = "Cancel", MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            go.SetResourceReference(StyleProperty, "Primary");
            StackPanel p = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
            p.Children.Add(new TextBlock { Text = "Uninstall " + Setup.AppName + "?", FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
            p.Children.Add(text);
            p.Children.Add(speech);
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
            row.Children.Add(go);
            row.Children.Add(close);
            p.Children.Add(row);
            Content = p;
            close.Click += delegate { Close(); };
            go.Click += delegate
            {
                if (Setup.IsOpen()) { text.Text = "The program is still open. Close it, then press Uninstall again."; return; }
                try { Setup.Uninstall(speech.IsChecked == true); }
                catch (Exception ex) { text.Text = "It couldn't be removed completely. " + ex.Message; return; }
                text.Text = "Removed." + (any ? " Your subtitles are still in " + mine + "." : "");
                speech.Visibility = go.Visibility = Visibility.Collapsed;
                close.Content = "Close";
            };
        }
    }
}
