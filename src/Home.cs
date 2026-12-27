using System;

namespace YTColorSubtitles
{
    /// <summary>Where ColorSubs lives on GitHub. As long as nobody has filled in the owner, the app only looks for updates in a folder on this PC, and nothing goes to the internet.</summary>
    public static class Home
    {
        /// <summary>The name of the GitHub account, for example "octocat".</summary>
        public static string Owner = "ColorSubs";
        public const string Project = "ColorSubs";

        public static bool IsPublic { get { return Owner.Length > 0; } }
        public static string Page { get { return "https://github.com/" + Owner + "/" + Project; } }
        /// <summary>The files of the newest version. GitHub always sends this address on to the last release.</summary>
        public static string Newest { get { return Page + "/releases/latest/download"; } }
        /// <summary>The page where somebody can write down a bug or an idea. Only the kind is in the address, never what they wrote.</summary>
        public static string Report(bool idea) { return Page + "/issues/new?template=" + (idea ? "idea.yml" : "bug.yml"); }
    }
}