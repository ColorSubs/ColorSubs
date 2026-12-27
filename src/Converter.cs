using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using YTSubConverter.Shared;
using YTSubConverter.Shared.Formats;
using YTSubConverter.Shared.Formats.Ass;

namespace YTColorSubtitles
{
    /// <summary>
    /// Runs YTSubConverter 1.6.5 (by arcusmaximus, MIT license) inside this app.
    /// Both the live preview and the exported file come from here, so they always match.
    /// </summary>
    public static class YouTubeConverter
    {
        public class Job
        {
            public string Ass;
            public List<AssStyleOptions> Options;
            /// <summary>The subtitles that follow something in the video. Each is converted alone, and then gets its places.</summary>
            public List<KeyValuePair<Job, Track>> Moving = new List<KeyValuePair<Job, Track>>();
        }

        public class Result
        {
            public List<Line> Lines;
            public System.Drawing.Size Size;
            /// <summary>Lines that may be anywhere, and not only at the places YouTube has.</summary>
            public HashSet<Line> Free = new HashSet<Line>();
        }

        public static Job Prepare(SubDoc doc, IEnumerable<SubLine> lines)
        {
            List<SubLine> all = lines.ToList(), moving = all.Where(l => !l.IsComment && l.End > l.Start && Track.Of(l) != null).ToList();
            Job job = PrepareAll(doc, moving.Count == 0 ? all : all.Except(moving));
            foreach (SubLine l in moving) job.Moving.Add(new KeyValuePair<Job, Track>(PrepareAll(doc, new[] { l }), Track.Of(l)));
            return job;
        }

        private static Job PrepareAll(SubDoc doc, IEnumerable<SubLine> lines)
        {
            List<SubStyle> styles;
            string ass = doc.ToConverterAss(lines, out styles);
            return new Job
            {
                Ass = ass,
                Options = styles.Select(s => new AssStyleOptions { Name = s.Name, ShadowTypesBitmask = (AssStyleOptions.XmlShadowTypes)(int)s.ShadowTypes }).ToList()
            };
        }

        private static YttDocument Convert(Job job)
        {
            using (StringReader reader = new StringReader(job.Ass))
                return new YttDocument(new AssDocument(reader, job.Options));
        }

        /// <summary>Converts to YouTube's format and returns the finished caption lines for drawing.</summary>
        public static Result Preview(Job job)
        {
            YttDocument ytt = Convert(job);
            // Saving is the step that merges overlapping lines, splits shadows and adds padding.
            ytt.Save(TextWriter.Null);
            Result r = new Result { Lines = ytt.Lines, Size = ytt.VideoDimensions };
            foreach (KeyValuePair<Job, Track> m in job.Moving)
            {
                YttDocument one = Convert(m.Key);
                one.Save(TextWriter.Null);
                foreach (Line l in one.Lines.SelectMany(x => Follower.Move(x, m.Value, one.VideoDimensions))) { r.Lines.Add(l); r.Free.Add(l); }
            }
            return r;
        }

        public static void Export(Job job, string path)
        {
            // Convert in memory first, so a failed conversion never leaves a broken file behind.
            using (MemoryStream ms = new MemoryStream())
            {
                Convert(job).Save(ms);
                File.WriteAllBytes(path, job.Moving.Count == 0 ? ms.ToArray() : WithMoving(ms.ToArray(), job));
            }
        }

        /// <summary>Puts the subtitles that follow something into a finished file.</summary>
        private static byte[] WithMoving(byte[] rest, Job job)
        {
            XmlDocument file = Read(rest);
            foreach (KeyValuePair<Job, Track> m in job.Moving)
            {
                YttDocument one = Convert(m.Key);
                if (one.Lines.Count == 0) continue;
                Line first = (Line)one.Lines[0].Clone();
                using (MemoryStream s = new MemoryStream())
                {
                    one.Save(s);
                    Follower.Add(file, Read(s.ToArray()), first, m.Value, one.VideoDimensions);
                }
            }
            // In the order of the video, like in every other file.
            XmlNode body = file.DocumentElement.SelectSingleNode("body");
            foreach (XmlNode p in body.ChildNodes.Cast<XmlNode>().OrderBy(n => n is XmlElement ? Util.ParseNum(((XmlElement)n).GetAttribute("t"), 0) : 0).ToList()) body.AppendChild(p);
            using (MemoryStream s = new MemoryStream())
            {
                using (XmlWriter w = XmlWriter.Create(s, new XmlWriterSettings { Encoding = new UTF8Encoding(false) })) file.Save(w);
                return s.ToArray();
            }
        }

        private static XmlDocument Read(byte[] ytt)
        {
            XmlDocument d = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            using (MemoryStream s = new MemoryStream(ytt)) d.Load(s);
            return d;
        }

        /// <summary>Opens .ytt, .srv3, .ttml and similar files by turning them into Advanced Sub Station Alpha.</summary>
        public static string ToAss(string path)
        {
            using (StringWriter w = new StringWriter())
            {
                SubtitleDocument.Convert(SubtitleDocument.Load(path), ".ass", false, null).Save(w);
                return w.ToString();
            }
        }
    }
}
