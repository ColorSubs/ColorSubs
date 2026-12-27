using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

namespace YTColorSubtitles
{
    /// <summary>
    /// What the panels and buttons are made of, like glass or metal. The colors come from the theme, so every surface goes with every theme.
    /// </summary>
    public class Surface
    {
        public string Name, About;
        /// <summary>True when the picture of the desktop shines through the window.</summary>
        public bool Clear;
        /// <summary>How blurred it is.</summary>
        public double Blur = 14;
        /// <summary>How see-through the window is then, from 0 (not at all) to 1.</summary>
        public double SeeThrough;
        /// <summary>How strong the colored light behind the panels is, compared to the normal look.</summary>
        public double Light = 1;
        /// <summary>The edges of the panels: null for the ones that light up near the mouse, or their own brush in the resources.</summary>
        public bool OwnEdges;
        /// <summary>For work: one calm color, gray icons, and nothing that glows or moves.</summary>
        public bool Quiet;
        /// <summary>White shiny edges in the place of colored ones.</summary>
        public bool WhiteEdges;
        /// <summary>How round panels, buttons, boxes and lists are.</summary>
        public double Card = 12, Button = 7, Field = 6, List = 8;
        /// <summary>The brushes, for a dark and for a light theme. "@" stands for white in a dark theme and black in a light one.</summary>
        private string _brushes;

        private const string Normal = "<SolidColorBrush x:Key=\"Glass\" Color=\"#2C2C2F\" Opacity=\"0.8\"/>" +
            "<LinearGradientBrush x:Key=\"Button\" StartPoint=\"0,0\" EndPoint=\"0,1\"><GradientStop Color=\"#45454A\" Offset=\"0\"/><GradientStop Color=\"#353539\" Offset=\"1\"/></LinearGradientBrush>" +
            "<SolidColorBrush x:Key=\"ButtonEdge\" Color=\"#434348\"/><SolidColorBrush x:Key=\"Edge\" Color=\"#38383C\"/><SolidColorBrush x:Key=\"Field\" Color=\"#1D1D1F\"/><SolidColorBrush x:Key=\"Drop\" Color=\"#2C2C2F\"/>";

        private static string Down(string key, params string[] stops)
        {
            return "<LinearGradientBrush x:Key=\"" + key + "\" StartPoint=\"0,0\" EndPoint=\"0,1\">" + Stops(stops) + "</LinearGradientBrush>";
        }

        /// <summary>From the top left to the bottom right, for light that falls on an edge.</summary>
        private static string Across(string key, params string[] stops)
        {
            return "<LinearGradientBrush x:Key=\"" + key + "\" StartPoint=\"0,0\" EndPoint=\"1,1\">" + Stops(stops) + "</LinearGradientBrush>";
        }

        /// <summary>One color for the edges at the top and left, another for the bottom and right. The slant makes it fit every shape.</summary>
        private static string Bevel(string key, string light, string dark)
        {
            return "<LinearGradientBrush x:Key=\"" + key + "\" StartPoint=\"0,0\" EndPoint=\"1,0\">" + Stops(new[] { "0 " + light, "0.995 " + light, "1 " + dark }) + "<LinearGradientBrush.RelativeTransform><SkewTransform AngleX=\"-45\"/></LinearGradientBrush.RelativeTransform></LinearGradientBrush>";
        }

        /// <summary>The first stops are measured in points from the top, so the shine is as high on a big panel as on a small one.</summary>
        private static string Shine(string key, int height, params string[] stops)
        {
            return "<LinearGradientBrush x:Key=\"" + key + "\" MappingMode=\"Absolute\" StartPoint=\"0,0\" EndPoint=\"0," + height + "\">" + Stops(stops) + "</LinearGradientBrush>";
        }

        private static string Stops(string[] stops) { return string.Concat(stops.Select(s => "<GradientStop Offset=\"" + s.Split(' ')[0] + "\" Color=\"" + s.Split(' ')[1] + "\"/>")); }
        private static string Plain(string key, string color, double opacity = 1) { return "<SolidColorBrush x:Key=\"" + key + "\" Color=\"" + color + "\" Opacity=\"" + Util.Num(opacity) + "\"/>"; }

        public const string Start = "Studio";

        public static readonly Surface[] All =
        {
            new Surface
            {
                Name = Start, About = "Calm and clear, like the big video programs", Quiet = true, Light = 0, OwnEdges = true, Card = 8, Button = 6, Field = 6, List = 6,
                _brushes = Plain("Glass", "#29292C") + Plain("Button", "#36363A") + Plain("ButtonEdge", "#424247") + Plain("Edge", "#343438") + Plain("Field", "#19191B") + Plain("Drop", "#36363A")
            },
            new Surface { Name = "Normal", About = "Soft panels with a little glow", _brushes = Normal },
            new Surface
            {
                Name = "Liquid glass", About = "Clear and shiny, and the picture of your desktop shines through", Clear = true, SeeThrough = 0.62, Light = 1.5, WhiteEdges = true, Card = 20, Button = 14, Field = 11, List = 14,
                _brushes = Shine("Glass", 110, "0 #59FFFFFF", "0.018 #30FFFFFF", "0.16 #1CFFFFFF", "0.6 #12FFFFFF", "1 #0EFFFFFF") + Down("Button", "0 #52FFFFFF", "0.08 #30FFFFFF", "0.5 #1AFFFFFF", "0.92 #12FFFFFF", "1 #38FFFFFF")
                    + Across("ButtonEdge", "0 #A0FFFFFF", "0.35 #30FFFFFF", "0.65 #20FFFFFF", "1 #78FFFFFF") + Across("Edge", "0 #B0FFFFFF", "0.3 #38FFFFFF", "0.7 #20FFFFFF", "1 #80FFFFFF") + Plain("Field", "#1D1D1F", 0.42) + Down("Drop", "0 #38FFFFFF", "0.5 #14FFFFFF", "1 #1EFFFFFF")
            },
            new Surface
            {
                Name = "Frosted glass", About = "Milky and calm, and only the light comes through", Clear = true, SeeThrough = 0.5, Blur = 34, Light = 1.15, WhiteEdges = true, Card = 16, Button = 10, Field = 8, List = 10,
                _brushes = Shine("Glass", 400, "0 #2CFFFFFF", "1 #1CFFFFFF") + Down("Button", "0 #30FFFFFF", "1 #22FFFFFF") + Plain("ButtonEdge", "#FFFFFF", 0.16) + Plain("Edge", "#FFFFFF", 0.18) + Plain("Field", "#1D1D1F", 0.55) + Down("Drop", "0 #30FFFFFF", "1 #22FFFFFF")
            },
            new Surface
            {
                Name = "Bubbles", About = "Round and glossy, like candy", Light = 1.35, Card = 24, Button = 15, Field = 12, List = 16,
                _brushes = Shine("Glass", 60, "0 #F0434347", "0.05 #E8343438", "1 #D82C2C2F") + Down("Button", "0 #6A6A70", "0.46 #4C4C51", "0.5 #3A3A3E", "0.8 #434348", "1 #5C5C62") + Plain("ButtonEdge", "#5A5A60") + Plain("Edge", "#505056") + Plain("Field", "#1D1D1F") + Down("Drop", "0 #48484D", "1 #2C2C2F")
            },
            new Surface
            {
                Name = "Neon", About = "Dark, with lines that glow", Light = 0.55, OwnEdges = true, Card = 10, Button = 8, Field = 6, List = 8,
                _brushes = Plain("Glass", "#141416", 0.86) + Plain("Button", "#1D1D1F", 0.6) + "<LinearGradientBrush x:Key=\"ButtonEdge\" StartPoint=\"0,0\" EndPoint=\"1,1\" Opacity=\"0.75\"><GradientStop Color=\"#DB3129\" Offset=\"0\"/><GradientStop Color=\"#CB1F5C\" Offset=\"1\"/></LinearGradientBrush>"
                    + "<LinearGradientBrush x:Key=\"Edge\" StartPoint=\"0,0\" EndPoint=\"1,1\"><GradientStop Color=\"#DB3129\" Offset=\"0\"/><GradientStop Color=\"#CB1F5C\" Offset=\"1\"/></LinearGradientBrush>" + Plain("Field", "#0C0C0D") + Plain("Drop", "#141416")
            },
            new Surface
            {
                Name = "Metal", About = "Smooth steel", Light = 0.6, OwnEdges = true, Card = 8, Button = 5, Field = 4, List = 6,
                _brushes = "<LinearGradientBrush x:Key=\"Glass\" StartPoint=\"0,0\" EndPoint=\"1,0.55\">" + Stops(new[] { "0 #37373B", "0.22 #2C2C2F", "0.42 #3C3C41", "0.6 #2A2A2D", "0.8 #353539", "1 #29292C" }) + "</LinearGradientBrush>"
                    + Down("Button", "0 #6A6A70", "0.08 #55555A", "0.5 #434348", "0.51 #3A3A3E", "1 #48484D") + Plain("ButtonEdge", "#18181A") + Across("Edge", "0 #77777C", "0.5 #434348", "1 #18181A") + Plain("Field", "#1D1D1F") + Down("Drop", "0 #48484D", "1 #353539")
            },
            new Surface
            {
                Name = "Flat", About = "Simple, without glow or edges", Light = 0, OwnEdges = true, Card = 6, Button = 4, Field = 4, List = 5,
                _brushes = Plain("Glass", "#2C2C2F") + Plain("Button", "#3A3A3E") + Plain("ButtonEdge", "#3A3A3E") + Plain("Edge", "#2C2C2F") + Plain("Field", "#1D1D1F") + Plain("Drop", "#3A3A3E")
            },
            new Surface
            {
                Name = "Retro", About = "Like a computer from the nineties", Light = 0, OwnEdges = true, Card = 0, Button = 0, Field = 0, List = 0,
                _brushes = Plain("Glass", "#343438") + Plain("Button", "#3E3E43") + Bevel("ButtonEdge", "#8E8E94", "#0C0C0D") + Bevel("Edge", "#77777C", "#0C0C0D") + Plain("Field", "#1D1D1F") + Plain("Drop", "#3E3E43")
            }
        };

        private static Surface _now;
        /// <summary>The one from the settings.</summary>
        public static Surface Now
        {
            get { return _now ?? (_now = All.FirstOrDefault(s => s.Name == AppSettings.Get("surface", Start)) ?? All[0]); }
            set
            {
                _now = value;
                AppSettings.Set("surface", value.Name);
                Look.Apply(Look.Background, Look.Accent);
            }
        }
        public static void ReadAgain() { _now = null; }

        /// <summary>The part of Theme.xaml that is different for every surface.</summary>
        public string Xaml(bool light)
        {
            string b = _brushes;
            if (light)
                // On a light theme glass is whiter, and its buttons need a thin dark edge to be seen.
                b = WhiteEdges ? System.Text.RegularExpressions.Regex.Replace(b, "\"#([0-9A-F]{2})FFFFFF\"", m => "\"#" + Math.Min(255, (int)(Convert.ToInt32(m.Groups[1].Value, 16) * 2.2 + 40)).ToString("X2") + "FFFFFF\"") : b;
            if (light && WhiteEdges) b = System.Text.RegularExpressions.Regex.Replace(b, "<LinearGradientBrush x:Key=\"ButtonEdge\".*?</LinearGradientBrush>|<SolidColorBrush x:Key=\"ButtonEdge\"[^>]*/>", "<SolidColorBrush x:Key=\"ButtonEdge\" Color=\"#48484D\" Opacity=\"0.6\"/>");
            // The small pictures on the buttons: gray in a quiet look, and otherwise in the colors of the app.
            b += Quiet ? Plain("IconInk", "#C2C2C6") : "<LinearGradientBrush x:Key=\"IconInk\" StartPoint=\"0,0\" EndPoint=\"1,1\"><GradientStop Color=\"#DB3129\" Offset=\"0\"/><GradientStop Color=\"#CB1F5C\" Offset=\"1\"/></LinearGradientBrush>";
            Func<string, double, string> round = (key, r) => "<CornerRadius x:Key=\"" + key + "\">" + Util.Num(r) + "</CornerRadius>";
            return b + round("RoundCard", Card) + round("RoundButton", Button) + round("RoundField", Field) + round("RoundList", List);
        }

        /// <summary>Only the brushes and sizes of this surface, in the colors of now. For the pictures in the settings.</summary>
        public ResourceDictionary Sample()
        {
            string x = "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">" + Look.Recolor(Xaml(Look.IsLight)) + "</ResourceDictionary>";
            return (ResourceDictionary)XamlReader.Parse(x);
        }
    }
}
