using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

namespace YTColorSubtitles
{
    /// <summary>
    /// The colors of the app itself. Everything follows from two colors: the background, and the accent for buttons and marks.
    /// Theme.xaml holds the normal look. For another one, its grays are moved to the same distance from the new background.
    /// </summary>
    public static class Look
    {
        public class Theme
        {
            public string Name;
            public Color Background, Accent;
        }

        private static Theme Make(string name, string background, string accent) { return new Theme { Name = name, Background = Ui.Hex(background), Accent = Ui.Hex(accent) }; }

        public static readonly Theme[] Themes =
        {
            Make("Normal", "#222224", "#DB3129"), Make("Black", "#000000", "#DB3129"), Make("Midnight", "#141B2E", "#3D7BFF"), Make("Ocean", "#0F2529", "#0E8C88"),
            Make("Forest", "#17241B", "#358A45"), Make("Plum", "#251A30", "#A24BE0"), Make("Candy", "#2E1A26", "#DE3F7E"), Make("Coffee", "#2A211B", "#B8651C"),
            Make("Sunset", "#2A1820", "#E8562E"), Make("Aurora", "#0E1F24", "#12A37C"), Make("Cherry", "#240F16", "#E0234E"), Make("Lavender", "#1F1B2E", "#8470EA"), Make("Gold", "#211C10", "#B98A0A"),
            Make("Cyber", "#0B0A1A", "#D817B6"), Make("Mint", "#12241F", "#2AA680"), Make("Ice", "#131C24", "#2F9CD6"),
            Make("Light", "#F2F2F5", "#D9302A"), Make("Sky", "#E6F0FA", "#1F74D1"), Make("Rose", "#FBEFF3", "#D6336C"), Make("Sand", "#F6F0E4", "#A8601B"),
            Make("Studio", "#1C1C20", "#7C5CFF")
        };

        /// <summary>The colors of a fresh installation. Themes[0] is the one that Theme.xaml is written in.</summary>
        public static Theme Start { get { return Themes.First(t => t.Name == "Studio"); } }

        public static Color Background = Themes[0].Background, Accent = Themes[0].Accent;
        public static bool IsLight;
        /// <summary>Raised after the colors changed, for everything that is drawn by hand.</summary>
        public static event Action Changed;

        public static bool IsNormal { get { return Background == Themes[0].Background && Accent == Themes[0].Accent && OwnSecond == null; } }

        /// <summary>The name of the theme that is used now, or "Your own".</summary>
        public static string Name
        {
            get
            {
                Theme t = Themes.FirstOrDefault(x => x.Background == Background && x.Accent == Accent);
                return t != null && OwnSecond == null ? t.Name : "Your own";
            }
        }

        private static double Gray(Color c) { return (c.R + c.G + c.B) / 765.0; }

        /// <summary>Moves a gray of the normal look to where it belongs with the background that is used now.</summary>
        private static Color Move(Color c)
        {
            double from = Gray(Themes[0].Background), g = Gray(c), step = g >= from ? (g - from) / (1 - from) : (from - g) / from;
            // What is lighter than the background in a dark look is darker in a light one.
            if (g >= from) return Ui.Mix(Background, IsLight ? Colors.Black : Colors.White, step);
            return Ui.Mix(Background, IsLight ? Colors.White : Colors.Black, IsLight ? Math.Min(1, step * 5) : step);
        }

        /// <summary>The colors of text get stronger until they can be read well on the panels, whatever background somebody picks.</summary>
        private static Color Readable(Color normal, double least)
        {
            Color c = Move(normal), on = Move(Ui.Hex("#2C2C2F")), to = IsLight ? Colors.Black : Colors.White;
            for (double k = 0.1; k <= 1.01 && Contrast(c, on) < least; k += 0.1) c = Ui.Mix(Move(normal), to, Math.Min(1, k));
            return c;
        }

        /// <summary>A second color for the buttons that somebody picked, or null for the one that fits.</summary>
        public static Color? OwnSecond;

        /// <summary>The second color of the buttons, which they blend into.</summary>
        public static Color Second(Color accent) { return OwnSecond ?? (Surface.Now.Quiet ? accent : Next(accent)); }

        /// <summary>A little further around the color wheel, like red into pink.</summary>
        public static Color Next(Color accent)
        {
            double h, s, v;
            Util.ToHsv(accent, out h, out s, out v);
            return Util.FromHsv((h + 336) % 360, Math.Min(1, s * 1.05), v * 0.93);
        }

        /// <summary>Black or white, whichever can be read better on a color.</summary>
        public static Color On(Color c) { return Contrast(Colors.White, c) >= 3.3 ? Colors.White : Ui.Hex("#161616"); }

        /// <summary>The color of text on the buttons. When somebody picked both of their colors, it has to be readable on the worse one.</summary>
        private static Color OnButtons()
        {
            if (OwnSecond == null) return On(Accent);
            Color dark = Ui.Hex("#161616");
            Func<Color, double> least = c => Math.Min(Contrast(c, Accent), Contrast(c, OwnSecond.Value));
            return least(Colors.White) >= 3.3 || least(Colors.White) >= least(dark) ? Colors.White : dark;
        }

        /// <summary>How well one color can be read on another, from 1 (not at all) to 21, as web pages measure it.</summary>
        public static double Contrast(Color a, Color b)
        {
            double x = Light(a), y = Light(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        private static double Light(Color c)
        {
            Func<byte, double> f = v => { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); };
            return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
        }

        public static string Text(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }

        /// <summary>Moves the colors of the normal look in a piece of XAML to the theme that is used now.</summary>
        public static string Recolor(string xaml)
        {
            if (!IsNormal || Surface.Now.Clear || Surface.Now.Quiet)
                xaml = Regex.Replace(xaml, @"""#([0-9A-Fa-f]{6})""", m =>
                {
                    string hex = m.Groups[1].Value.ToUpperInvariant();
                    if (hex == "DB3129") return "\"" + Text(Accent) + "\"";
                    if (hex == "CB1F5C") return "\"" + Text(Second(Accent)) + "\"";
                    if (hex == "FEFEFE") return "\"" + Text(OnButtons()) + "\"";
                    if (hex == "DCDCDC") return "\"" + Text(Ui.Text) + "\"";
                    if (hex == "A0A0A0") return "\"" + Text(Ui.Dim) + "\"";
                    Color c = Ui.Hex("#" + hex);
                    // Real colors, like the line with the people, stay what they are.
                    bool gray = Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) <= 8;
                    return gray ? "\"" + Text(Move(c)) + "\"" : m.Value;
                });
            return xaml;
        }

        private static ResourceDictionary Load()
        {
            string xaml;
            using (Stream s = typeof(Look).Assembly.GetManifestResourceStream("Theme.xaml"))
            using (StreamReader r = new StreamReader(s)) xaml = r.ReadToEnd();
            xaml = Recolor(xaml.Replace("<!--SURFACE-->", Surface.Now.Xaml(IsLight)));
            xaml = xaml.Replace("<sys:Double x:Key=\"Fancy\">1<", "<sys:Double x:Key=\"Fancy\">" + Util.Num(Math.Min(1, FancyLook.Strength)) + "<");
            if (!FancyLook.On && Surface.Now.Name == "Normal") xaml = xaml.Replace("Opacity=\"0.8\"/>", "Opacity=\"1\"/>");
            return (ResourceDictionary)XamlReader.Parse(xaml);
        }

        /// <summary>Changes the colors of every open window at once.</summary>
        public static void Apply(Color background, Color accent)
        {
            Background = Util.Solid(background);
            Accent = Util.Solid(accent);
            IsLight = Util.Luma(Background) > 0.5;
            Ui.Bg = Background;
            Ui.Panel = Move(Ui.Hex("#2C2C2F"));
            Ui.Raised = Move(Ui.Hex("#3A3A3E"));
            Ui.Border = Move(Ui.Hex("#38383C"));
            Ui.Text = IsNormal ? Ui.Hex("#DCDCDC") : Readable(Ui.Hex("#DCDCDC"), 6);
            Ui.Dim = IsNormal ? Ui.Hex("#A0A0A0") : Readable(Ui.Hex("#A0A0A0"), 4);
            // On glass there can be any color behind the quiet text, so it is a bit louder there.
            if (Surface.Now.Clear) Ui.Dim = Ui.Mix(Ui.Dim, Ui.Text, 0.5);
            Ui.Field = Move(Ui.Hex("#1D1D1F"));
            Ui.Accent = IsNormal ? Ui.Hex("#F03A45") : Ui.Mix(Accent, IsLight ? Colors.Black : Colors.White, 0.1);
            if (Application.Current != null)
            {
                System.Collections.ObjectModel.Collection<ResourceDictionary> all = Application.Current.Resources.MergedDictionaries;
                ResourceDictionary fresh = Load();
                if (all.Count == 0) all.Add(fresh); else all[0] = fresh;
            }
            if (Changed != null) Changed();
        }

        /// <summary>Uses the colors from the settings.</summary>
        public static void ApplySaved()
        {
            Color b, a;
            if (!Util.TryHtml(AppSettings.Get("background", ""), out b)) b = Start.Background;
            if (!Util.TryHtml(AppSettings.Get("accent", ""), out a)) a = Start.Accent;
            Color s;
            OwnSecond = Util.TryHtml(AppSettings.Get("second", ""), out s) ? s : (Color?)null;
            Apply(b, a);
        }

        /// <summary>True once for somebody who chose colors or a style before there was the Studio look. They keep theirs until they say yes.</summary>
        public static bool AskAboutStart()
        {
            if (AppSettings.Get("studio", "") == "1") return false;
            AppSettings.Set("studio", "1");
            string surface = AppSettings.Get("surface", "");
            if (surface == Surface.Start || (surface.Length == 0 && AppSettings.Get("background", "").Length == 0)) return false;
            // Saved by the app itself, without another choice than the old look.
            return true;
        }

        public static void UseStart()
        {
            OwnSecond = null;
            Surface.Now = Surface.All.First(s => s.Name == Surface.Start);
            Apply(Start.Background, Start.Accent);
            Save();
        }

        public static void Save()
        {
            AppSettings.Set("background", Text(Background));
            AppSettings.Set("accent", Text(Accent));
            AppSettings.Set("second", OwnSecond == null ? "" : Text(OwnSecond.Value));
        }

        /// <summary>The thin line with the colors of the people, under the buttons at the top.</summary>
        public static bool ShowLine { get { return AppSettings.Get("line", "1") == "1"; } set { AppSettings.Set("line", value ? "1" : "0"); if (Changed != null) Changed(); } }
    }
}
