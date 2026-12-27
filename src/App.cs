using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Windows;

[assembly: AssemblyTitle("ColorSubs")]
[assembly: AssemblyProduct("ColorSubs")]
[assembly: AssemblyDescription("Colored YouTube subtitle editor. Uses YTSubConverter 1.6.5 by arcusmaximus (MIT license).")]
// The version numbers are in Version.cs, which build.ps1 writes.
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace YTColorSubtitles
{
    public static class Program
    {
        /// <summary>YTSubConverter.exe and the web part are stored inside this program and loaded from there when they are first needed.</summary>
        public static void EnableEmbeddedConverter()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (o, e) =>
            {
                string name = new AssemblyName(e.Name).Name;
                if (name != "YTSubConverter" && name != "Microsoft.Web.WebView2.Core" && name != "Microsoft.Web.WebView2.Wpf") return null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                    if (a.GetName().Name == name) return a;
                using (Stream s = typeof(Program).Assembly.GetManifestResourceStream(name + (name == "YTSubConverter" ? ".exe" : ".dll")))
                {
                    byte[] data = new byte[s.Length];
                    int at = 0, n;
                    while ((n = s.Read(data, at, data.Length - at)) > 0) at += n;
                    return Assembly.Load(data);
                }
            };
        }

        public static Application CreateApplication()
        {
            Lang.Use(Lang.Wanted);
            Lang.WatchToolTips();
            Application app = new Application();
            Look.ApplySaved();
            return app;
        }

        [STAThread]
        public static void Main(string[] args)
        {
            // The browser asks for the subtitles that wait for it. That needs no window.
            if (BrowserLink.IsCall(args)) { BrowserLink.Talk(); return; }
            EnableEmbeddedConverter();
            Run(args);
        }

        private static void Run(string[] args)
        {
            // The app was moved in its settings, and the old copy can go now.
            int moved = Array.IndexOf(args, "/moved-from");
            if (moved >= 0 && moved + 1 < args.Length) Setup.RemoveOld(args[moved + 1]);
            if (moved >= 0) args = args.Take(moved).ToArray();
            bool uninstall = args.Length > 0 && args[0] == "/uninstall";
            if (Setup.IsSetupFile && !uninstall && Setup.RestartOutside()) return;
            SpeechJob.SetupProblem = text => Log.Write("Setting up: " + text);
            Application app = CreateApplication();
            // Started by Windows from the folder where it is installed, wherever that is.
            if (uninstall) Setup.Dir = Path.GetDirectoryName(Setup.Self);
            if (uninstall || Setup.IsSetupFile) app.DispatcherUnhandledException += (o, e) => { e.Handled = true; Dialog.Show(app.MainWindow, "Something went wrong", e.Exception.Message, "OK"); };
            if (uninstall) { app.Run(new UninstallWindow()); return; }
            if (Setup.IsSetupFile) { app.Run(new InstallWindow()); return; }
            Setup.AfterStart();
            // Somebody who has never used the app gets a welcome, with the tutorial on it.
            bool newHere = !File.Exists(AppSettings.FileName);
            MainWindow w = new MainWindow();
            w.RestoreWindow();
            if (args.Length > 0 && File.Exists(args[0]))
                w.Loaded += delegate { w.OpenAny(Path.GetFullPath(args[0])); };
            else if (AppSettings.ReopenLast && File.Exists(AppSettings.LastFile))
                w.Loaded += delegate { w.OpenAny(AppSettings.LastFile); };
            else if (newHere || AppSettings.ShowStart) w.Loaded += delegate { w.ShowStart(newHere); };
            // The pictures of what is new come once, after everything else is there.
            bool news = NewsWindow.IsNew(newHere);
            if (!newHere) w.Loaded += delegate { w.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { w.AskRescue(); if (news) w.ShowNews(); w.OfferLook(); })); };
            app.SessionEnding += delegate { w.ShuttingDown(); };
            new Guard(app, w).Start();
            app.Run(w);
        }
    }
}
