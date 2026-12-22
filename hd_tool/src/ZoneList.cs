// What to do with each zone file. The newest list comes from the website, so a new zone doesn't need a new program.
// It holds names, sizes and checksums only. If it can't be read, the list built into the program is used.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Text.RegularExpressions;

namespace CrystalQuestHD
{
    class PlanFile
    {
        public string Name; public HashSet<string> Known = new HashSet<string>(); public Dictionary<string, string> Pics = new Dictionary<string, string>(); public List<string[]> Parts = new List<string[]>();
        public Dictionary<string, string[]> Detail = new Dictionary<string, string[]>(); public HashSet<string> Even = new HashSet<string>();
        public string Zone { get { return Regex.Replace(Name, @"(_2_obj|_obj2|_obj|_chr2|_chr|_2)?\.s3d$", ""); } }
    }

    class ZoneList
    {
        public const int Program = 1;                   // a list can ask for a newer program, for when a zone needs something this one can't do
        public static string Url = "https://crystalquesteq.net/assets/hd/plan.txt", Note = "";
        public long Number; public List<PlanFile> Files = new List<PlanFile>(); public Dictionary<string, List<string[]>> Grain = new Dictionary<string, List<string[]>>();
        static ZoneList now; static readonly object gate = new object();

        /// The newest list there is. Looked up once, so the whole session works from the same one.
        public static ZoneList Current()
        {
            lock (gate)
            {
                if (now != null) return now; ZoneList best; using (var s = new StreamReader(typeof(ZoneList).Assembly.GetManifestResourceStream("plan.txt"))) best = Parse(s.ReadToEnd());
                if (Url != null) try
                    {
                        string t = Download(Url); int needs; long number; Head(t, out number, out needs);
                        if (needs > Program) Note = "There's a newer version of this program, and new zones need it. Get it from the guide in the Crystal Quest Discord.";
                        else if (number > best.Number) best = Parse(t);
                    }
                    catch (Exception) { Note = "Couldn't check for new zones, so this uses the list that came with the program."; }
                return now = best;
            }
        }
        static string Download(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; var q = (HttpWebRequest)WebRequest.Create(url); q.Timeout = q.ReadWriteTimeout = 8000; q.AllowAutoRedirect = false; q.UserAgent = "CrystalQuestHD"; q.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            using (var r = (HttpWebResponse)q.GetResponse()) using (var s = new StreamReader(r.GetResponseStream(), Encoding.ASCII)) { if (r.StatusCode != HttpStatusCode.OK) throw new InvalidDataException(); var b = new char[4 << 20]; int n = s.ReadBlock(b, 0, b.Length); if (n == b.Length) throw new InvalidDataException(); return new string(b, 0, n); }
        }
        static void Head(string text, out long number, out int needs)
        {
            var m = Regex.Match(text, @"\Aplan\|(\d{1,14})\|(\d{1,4})\r?\n"); if (!m.Success) throw new InvalidDataException("The zone list has no heading."); number = long.Parse(m.Groups[1].Value); needs = int.Parse(m.Groups[2].Value);
        }
        /// Reads a list and refuses all of it if any line is wrong, or if the end is missing.
        public static ZoneList Parse(string text)
        {
            var z = new ZoneList(); int needs, ended = -1; Head(text, out z.Number, out needs); PlanFile f = null; Action<bool, string> want = (ok, l) => { if (!ok) throw new InvalidDataException("The zone list has a line that doesn't make sense: " + l); };
            Func<string, bool> name = s => Regex.IsMatch(s, @"\A[^\\/:*?""<>|\x00-\x1f]{1,64}\z");
            foreach (var l in text.Split('\n').Skip(1).Select(x => x.TrimEnd('\r')).Where(x => x != ""))
            {
                var p = l.Split('|'); want(ended < 0 && (f != null || p[0] == "file" || p[0] == "grain"), l);
                switch (p[0])
                {
                    case "grain": double g; want(p.Length == 5 && IsZoneFile(p[2]) && name(p[3]) && double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out g) && g > 0 && g <= 1, l); if (!z.Grain.ContainsKey(p[1])) z.Grain[p[1]] = new List<string[]>(); z.Grain[p[1]].Add(new[] { p[2], p[3], p[4] }); break;
                    case "file": want(p.Length == 2 && IsZoneFile(p[1]) && z.Files.All(x => x.Name != p[1]), l); z.Files.Add(f = new PlanFile { Name = p[1] }); break;
                    case "known": want(p.Length == 2 && Regex.IsMatch(p[1], @"\A[0-9a-f]{32}\z"), l); f.Known.Add(p[1]); break;
                    case "pic": want(p.Length == 3 && name(p[1]) && name(p[2]) && p[1].Length == p[2].Length, l); f.Pics[p[1]] = p[2]; break;
                    case "wld": want(p.Length == 4 && name(p[1]) && p[2].Length > 0 && p[2].Length == p[3].Length, l); f.Parts.Add(p); break;
                    case "detail": int w, h; want(p.Length == 5 && name(p[2]) && int.TryParse(p[3], out w) && int.TryParse(p[4], out h) && w >= 4 && h >= 4 && w <= 4096 && h <= 4096 && z.Grain.ContainsKey(p[1] == "karana" ? "karana" : f.Zone), l); f.Detail[p[2]] = p; break;
                    case "even": want(p.Length == 2 && name(p[1]), l); f.Even.Add(p[1]); break;
                    case "end": want(p.Length == 2 && int.TryParse(p[1], out ended) && ended == z.Files.Count, l); break;
                    default: want(false, l); break;
                }
            }
            want(ended > 0, "the end is missing"); foreach (var x in z.Files) want(x.Known.Count > 0, x.Name); foreach (var g in z.Grain.Values.SelectMany(v => v)) want(z.Files.Any(x => x.Name == g[0]), g[0]); return z;
        }
        static bool IsZoneFile(string s) { return Regex.IsMatch(s, @"\A[a-z0-9_]{1,40}\.s3d\z"); }
    }
}
