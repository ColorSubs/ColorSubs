using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace YTColorSubtitles
{
    /// <summary>Writes a word as long as it is said: "no" becomes "nooooo".</summary>
    public static class LongWords
    {
        // Latin, Russian and Greek.
        private const string Vowels = "aeiouy\u00E6\u00F8\u0153\u0430\u0435\u0451\u0438\u043E\u0443\u044B\u044D\u044E\u044F\u0456\u0457\u0454\u03B1\u03B5\u03B7\u03B9\u03BF\u03C5\u03C9";

        private static bool IsVowel(char c)
        {
            string plain = c.ToString().ToLowerInvariant().Normalize(NormalizationForm.FormD);
            return Vowels.IndexOf(plain[0]) >= 0;
        }

        /// <summary>True for a word that is written long already, like "nooo". The spell checker leaves those alone.</summary>
        public static bool Is(string word) { return Regex.IsMatch(word ?? "", @"(\p{L})\1\1", RegexOptions.IgnoreCase); }

        /// <param name="seconds">How long one sound in it is held.</param>
        public static string Make(string word, double seconds, string language)
        {
            if (seconds <= 0 || Is(word)) return word;
            // The groups of vowels, as start and length. A y in front is none, and neither is the u in "queen".
            List<int[]> groups = new List<int[]>();
            for (int i = 0; i < word.Length; i++)
            {
                char c = char.ToLowerInvariant(word[i]);
                bool begins = i == 0 || !char.IsLetter(word[i - 1]);
                if (!IsVowel(c) || (begins && c == 'y') || (!begins && c == 'u' && char.ToLowerInvariant(word[i - 1]) == 'q')) continue;
                int[] last = groups.LastOrDefault();
                if (last != null && last[0] + last[1] == i) last[1]++; else groups.Add(new[] { i, 1 });
            }
            if (groups.Count == 0) return word;
            int letters = word.Length;
            while (letters > 0 && !char.IsLetter(word[letters - 1])) letters--;
            int[] g = groups[groups.Count - 1];
            // Nobody says the last e of "here".
            if (groups.Count > 1 && g[1] == 1 && g[0] == letters - 1 && char.ToLowerInvariant(word[g[0]]) == 'e' && (language ?? "en").StartsWith("en")) g = groups[groups.Count - 2];
            // "youuu", but "waaait". And "tiooon" rather than "tiiion".
            bool end = g[0] + g[1] == letters;
            int at = end || (g[1] > 1 && char.ToLowerInvariant(word[g[0]]) == 'i') ? g[0] + g[1] - 1 : g[0];
            int more = Math.Max(2, Math.Min(8, (int)Math.Round((seconds - 0.25) / 0.13)));
            return word.Substring(0, at + 1) + new string(word[at], more) + word.Substring(at + 1);
        }

        /// <summary>The same pieces of speech, with the held words written long. The given ones stay as they are.</summary>
        public static List<SpokenSegment> In(IEnumerable<SpokenSegment> segments, string language)
        {
            return segments.Select(s => s.Sung || !s.Words.Any(w => w.Held > 0) ? s : new SpokenSegment
            {
                Start = s.Start, End = s.End, Text = s.Text, Timed = s.Timed, Who = s.Who, Shout = s.Shout, Whisper = s.Whisper,
                Words = s.Words.Select(w => w.Held <= 0 ? w : new SpokenWord { Text = Make(w.Text, w.Held, language), Space = w.Space, Start = w.Start, End = w.End, Who = w.Who, Unsure = w.Unsure, Choices = w.Choices, Score = w.Score, Held = w.Held }).ToList()
            }).ToList();
        }
    }
}
