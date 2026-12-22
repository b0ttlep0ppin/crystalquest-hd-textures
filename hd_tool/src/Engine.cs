// The whole run: check the player's files, upscale, rebuild, verify, install, undo.
// Nothing in the EverQuest folder is replaced until every new file has been built and checked.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CrystalQuestHD
{
    class UserError : Exception { public UserError(string m) : base(m) { } }

    class PlanFile
    {
        public string Name; public HashSet<string> Known = new HashSet<string>(); public Dictionary<string, string> Pics = new Dictionary<string, string>(); public List<string[]> Parts = new List<string[]>();
        public Dictionary<string, string[]> Detail = new Dictionary<string, string[]>(); public HashSet<string> Even = new HashSet<string>();
        public string Zone { get { return Regex.Replace(Name, @"(_2_obj|_obj2|_obj|_chr2|_chr|_2)?\.s3d$", ""); } }
        public static List<PlanFile> Load()
        {
            var r = new List<PlanFile>(); using (var s = new StreamReader(typeof(PlanFile).Assembly.GetManifestResourceStream("plan.txt"))) for (string l; (l = s.ReadLine()) != null;)
            {
                var p = l.Split('|'); var f = r.LastOrDefault();
                switch (p[0]) { case "file": r.Add(new PlanFile { Name = p[1] }); break; case "known": f.Known.Add(p[1]); break; case "pic": f.Pics[p[1]] = p[2]; break; case "wld": f.Parts.Add(p); break; case "detail": f.Detail[p[2]] = p; break; case "even": f.Even.Add(p[1]); break; }
            }
            return r;
        }
    }
    class Tex { public string Hash, File, Name, Kind; public int W, H, Scale; public bool Masked, Bad; public HashSet<int> Mats = new HashSet<int>(); }
    class Job { public PlanFile Plan; public string Path, Md5; public Dictionary<string, string> Use = new Dictionary<string, string>(); }      // Use: picture name -> hash
    class Survey { public List<Job> Ready = new List<Job>(); public List<string> Done = new List<string>(), Unknown = new List<string>(), Missing = new List<string>(); }

    class Engine
    {
        public const string Version = "1";
        static readonly HashSet<int> CutOut = new HashSet<int> { 0x13, 0x553, 0x53 };
        // which pictures the close-up grain is taken from, and how strong it is
        static readonly Dictionary<string, string[][]> Sources = new Dictionary<string, string[][]> {
            { "karana", new[] { new[] { "eastkarana.s3d", "pgrass2.bmp", ".85" }, new[] { "eastkarana.s3d", "drymud1.bmp", ".85" }, new[] { "eastkarana.s3d", "hhdrock.bmp", ".62" }, new[] { "eastkarana.s3d", "justdirt.bmp", ".55" } } },
            { "frontiermtns", new[] { new[] { "frontiermtns.s3d", "overgrass01a.bmp", ".75" }, new[] { "frontiermtns.s3d", "frnmtrockd.bmp", ".7" }, new[] { "frontiermtns.s3d", "frnmtrockb.bmp", ".7" }, new[] { "frontiermtns.s3d", "rkmt01a.bmp", ".7" } } },
            { "trakanon", new[] { new[] { "frontiermtns.s3d", "frnmtrockd.bmp", ".8" } } }, { "emeraldjungle", new[] { new[] { "emeraldjungle.s3d", "ejcliff1.bmp", ".5" } } }, { "skyfire", new[] { new[] { "skyfire.s3d", "lava001.bmp", ".8" } } } };

        public string Eq, Upscaler; public HashSet<string> OnlyZones; public string AiCache; public Action<string> Log = s => { }; public Action<double, string> Progress = (p, s) => { }; public CancellationToken Stop; public int Threads = Math.Max(2, Math.Min(Math.Min(12, Environment.ProcessorCount - 2), MemoryGb() / 2));
        readonly List<PlanFile> plan = PlanFile.Load(); Dictionary<string, Tex> tex; readonly Dictionary<string, Img> sourcePics = new Dictionary<string, Img>(); readonly Dictionary<string, Grain> grains = new Dictionary<string, Grain>(); readonly Stopwatch clock = new Stopwatch(); double unitsAll, unitsDone; readonly List<double> offs = new List<double>();
        public Engine(string eq) { Eq = Path.GetFullPath(eq).TrimEnd('\\'); }
        string Home { get { return Path.Combine(Eq, "CrystalQuestHD"); } }
        string Originals { get { return Path.Combine(Home, "originals"); } }
        string Work { get { return Path.Combine(Home, "work"); } }
        string StateFile { get { return Path.Combine(Home, "installed.txt"); } }
        string DoneFile { get { return Path.Combine(Work, "done.txt"); } }
        static List<string[]> Lines(string p) { return File.Exists(p) ? File.ReadAllLines(p).Where(l => l.Contains("|")).Select(l => l.Split('|')).ToList() : new List<string[]>(); }
        static string Mb(long b) { return b >= 1L << 30 ? (b / 1073741824.0).ToString("0.0") + " GB" : (b >> 20) + " MB"; }

        public static string Files(int n, string one, string many) { return n + (n == 1 ? " zone file " + one : " zone files " + many); }

        // ---- checks
        public static bool IsEqFolder(string p) { return !string.IsNullOrEmpty(p) && File.Exists(Path.Combine(p, "eqgame.exe")); }
        /// The "4GB patch" flag. Without it EverQuest may only use 2 GB, which is too little for these textures.
        public bool HasLargeMemory() { using (var f = new BinaryReader(File.Open(Path.Combine(Eq, "eqgame.exe"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) { f.BaseStream.Position = 60; int p = f.ReadInt32(); f.BaseStream.Position = p + 22; return (f.ReadUInt16() & 0x20) != 0; } }
        public long FreeSpace() { return new DriveInfo(Path.GetPathRoot(Eq)).AvailableFreeSpace; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int id);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
        [StructLayout(LayoutKind.Sequential)] struct MemInfo { public int Size, Load; public ulong Total, Free, PageTotal, PageFree, VirtTotal, VirtFree, Ext; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemInfo m);
        /// How much memory the PC has. Fewer pictures are worked on at once when there's less of it.
        static int MemoryGb() { var m = new MemInfo { Size = Marshal.SizeOf(typeof(MemInfo)) }; return GlobalMemoryStatusEx(ref m) ? (int)Math.Round(m.Total / 1073741824.0) : 8; }
        public bool EqIsRunning()
        {
            foreach (var p in Process.GetProcessesByName("eqgame"))
            {
                var h = OpenProcess(0x1000, false, p.Id); if (h == IntPtr.Zero) return true; var s = new StringBuilder(1024); int n = s.Capacity; bool ok = QueryFullProcessImageName(h, 0, s, ref n); CloseHandle(h);
                if (!ok || string.Equals(Path.GetDirectoryName(s.ToString()), Eq, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
        public Survey Look()
        {
            var s = new Survey(); var inst = Lines(StateFile).Where(l => l[0] == "installed").GroupBy(l => l[1]).ToDictionary(g => g.Key, g => g.Last()[3]); var gate = new object();
            Parallel.ForEach(plan.Where(f => OnlyZones == null || OnlyZones.Contains(f.Zone)), new ParallelOptions { MaxDegreeOfParallelism = Threads }, f =>
            {
                string p = Path.Combine(Eq, f.Name), h = File.Exists(p) ? Archive.Md5File(p) : null, now;
                lock (gate) { if (h == null) s.Missing.Add(f.Name); else if (f.Known.Contains(h)) s.Ready.Add(new Job { Plan = f, Path = p, Md5 = h }); else if (inst.TryGetValue(f.Name, out now) && now == h) s.Done.Add(f.Name); else s.Unknown.Add(f.Name); }
            });
            s.Ready = s.Ready.OrderBy(j => j.Plan.Name, StringComparer.Ordinal).ToList(); s.Unknown.Sort(StringComparer.Ordinal); s.Missing.Sort(StringComparer.Ordinal); return s;
        }
        public bool CanUndo() { return Directory.Exists(Originals) && Directory.EnumerateFiles(Originals, "*.s3d").Any(); }

        // ---- the run
        public void Run(bool install)
        {
            clock.Restart(); Progress(0, "Checking your zone files"); try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch { } var s = Look();
            if (s.Done.Count > 0) Log(Files(s.Done.Count, "is", "are") + " already HD."); if (s.Missing.Count > 0) Log(Files(s.Missing.Count, "isn't", "aren't") + " in this folder: " + string.Join(", ", s.Missing));
            if (s.Unknown.Count > 0) Log("Left alone, not the standard version (" + s.Unknown.Count + "): " + string.Join(", ", s.Unknown));
            if (s.Ready.Count == 0) { Log(s.Done.Count > 0 ? "Nothing left to do." : "None of the zone files can be upscaled."); return; }
            Directory.CreateDirectory(Work); Directory.CreateDirectory(Path.Combine(Work, "ready")); string cache = Path.Combine(Work, "cache"); if (Directory.Exists(cache)) Directory.Delete(cache, true); Directory.CreateDirectory(cache);
            Scan(s.Ready); long need = s.Ready.Sum(j => j.Use.Sum(u => { var t = tex[u.Value]; string[] d; j.Plan.Detail.TryGetValue(u.Key, out d); long px = d != null ? long.Parse(d[3]) * long.Parse(d[4]) : (long)t.W * t.H * t.Scale * t.Scale; return px * (t.Kind == "DXT5" ? 4 : 2) / 3; })) + (2L << 30);
            if (FreeSpace() < need) throw new UserError("Not enough free space on " + Path.GetPathRoot(Eq) + " It needs about " + Mb(need) + " and has " + Mb(FreeSpace()) + ".");
            var done = Lines(DoneFile).Where(l => l.Length > 3 && l[3] == Version).GroupBy(l => l[0]).ToDictionary(g => g.Key, g => g.Last()); string[] dn;
            var todo = s.Ready.Where(j => !(done.TryGetValue(j.Plan.Name, out dn) && dn[1] == j.Md5 && File.Exists(Ready(j)) && Archive.Md5File(Ready(j)) == dn[2])).ToList(); if (todo.Count < s.Ready.Count) Log("Picking up where the last run stopped: " + Files(s.Ready.Count - todo.Count, "is", "are") + " already built.");
            if (todo.Count > 0) Build(todo, cache);
            Directory.Delete(cache, true); Progress(1, "All files are built and checked"); if (install) Install(s.Ready); Log("Finished in " + (clock.Elapsed.TotalMinutes < 1 ? "under a minute." : Math.Round(clock.Elapsed.TotalMinutes) + " min."));
        }
        string Ready(Job j) { return Path.Combine(Work, "ready", j.Plan.Name); }
        void Scan(List<Job> jobs)
        {
            tex = new Dictionary<string, Tex>(); var gate = new object();
            Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = Threads, CancellationToken = Stop }, j =>
            {
                var a = new Archive(j.Path); var mats = new Dictionary<string, HashSet<int>>(); foreach (var n in a.Names.Where(n => n.EndsWith(".wld"))) new Wld(a.Get(n)).Materials(mats);
                foreach (var n in a.Names.Where(Pic.IsPicture))
                {
                    var b = a.Get(n); string h = Archive.Md5(b); int w, hh; if (!Pic.Size(b, out w, out hh)) continue; HashSet<int> m; mats.TryGetValue(n, out m);
                    lock (gate) { j.Use[n] = h; Tex t; if (!tex.TryGetValue(h, out t)) tex[h] = t = new Tex { Hash = h, File = j.Path, Name = n, W = w, H = hh }; if (m != null) t.Mats.UnionWith(m); if (b[0] == 'D' && b[87] == '5') t.Kind = "DXT5"; }
                }
            });
            foreach (var t in tex.Values) { int big = Math.Max(t.W, t.H); t.Scale = Math.Min(t.W, t.H) < 16 || big <= 16 || big > 512 ? 0 : big > 256 ? 2 : 4; t.Masked = t.Mats.Count == 0 || t.Mats.Overlaps(CutOut); }
        }
        // what a picture turns into: plain, evened out, or with ground detail
        HashSet<string> even;
        string Variant(Job j, string name)
        {
            string h = j.Use[name]; var t = tex[h]; if (t.Scale == 0 || t.Bad) return null; string[] d;
            if (j.Plan.Detail.TryGetValue(name, out d)) { string g = d[1] == "karana" ? "karana" : j.Plan.Zone; if (Sources[g].All(x => sourcePics.ContainsKey(x[0] + "/" + x[1]))) return h + ".d." + g + "." + d[3] + "x" + d[4]; }
            return even.Contains(h) ? h + ".e" : h + ".p";
        }
        void Tick(double units, string what)
        {
            unitsDone += units; double f = Math.Min(1, unitsDone / Math.Max(1, unitsAll)); string eta = ""; if (f > .03 && clock.Elapsed.TotalSeconds > 20) { double m = clock.Elapsed.TotalMinutes * (1 - f) / f; eta = m < 1 ? ", less than a minute left" : ", about " + Math.Ceiling(m) + " min left"; }
            Progress(f, what + eta);
        }
        void Build(List<Job> jobs, string cache)
        {
            even = new HashSet<string>(jobs.SelectMany(j => j.Plan.Even.Where(j.Use.ContainsKey).Select(n => j.Use[n])));
            // the grain comes from a few pictures that must be ready before anything that uses it
            var wanted = jobs.SelectMany(j => j.Plan.Detail.Values.Select(d => d[1] == "karana" ? "karana" : j.Plan.Zone)).Distinct().SelectMany(g => Sources[g]).Select(x => x[0] + "/" + x[1]).Distinct().ToList(); var src = new List<KeyValuePair<string, Tex>>();
            foreach (var w in wanted)
            {
                var p = w.Split('/'); string f = Path.Combine(Eq, p[0]), o = Path.Combine(Originals, p[0]); if (!plan.First(q => q.Name == p[0]).Known.Contains(File.Exists(f) ? Archive.Md5File(f) : "")) f = o;
                if (!File.Exists(f)) continue; var b = new Archive(f).Get(p[1]); int x, y; Pic.Size(b, out x, out y); var t = new Tex { Hash = Archive.Md5(b), File = f, Name = p[1], W = x, H = y, Scale = 4 }; src.Add(new KeyValuePair<string, Tex>(w, t));
            }
            var need = jobs.SelectMany(j => j.Use.Values).Distinct().Select(h => tex[h]).Where(t => t.Scale > 0).ToList(); unitsAll = need.Concat(src.Select(x => x.Value)).Sum(t => (double)t.W * t.H) * 4 / 3; unitsDone = 0;
            Log("Upscaling " + need.Count.ToString("N0") + " textures in " + jobs.Count + " files."); if (src.Count > 0) Upscale(src.Select(x => x.Value).GroupBy(t => t.Hash).Select(g => g.First()).ToList(), "Preparing", (t, o, img) => { foreach (var x in src) if (x.Value.Hash == t.Hash) lock (sourcePics) sourcePics[x.Key] = img; });
            if (sourcePics.Count < wanted.Count) Log("Some ground detail is left out, because the zone it comes from isn't the standard version.");
            var uses = new ConcurrentDictionary<string, int>(); foreach (var j in jobs) foreach (var n in j.Use.Keys) { var v = Variant(j, n); if (v != null) uses.AddOrUpdate(v, 1, (a, b) => b + 1); }
            int zone = 0; var groups = jobs.GroupBy(j => j.Plan.Zone).ToList(); var gate = new object();
            foreach (var g in groups)
            {
                string label = "Zone " + ++zone + " of " + groups.Count + " (" + g.Key + ")"; var make = new Dictionary<string, HashSet<string>>();
                foreach (var j in g) foreach (var n in j.Use.Keys) { var v = Variant(j, n); if (v == null || File.Exists(Path.Combine(cache, v))) continue; HashSet<string> set; if (!make.TryGetValue(j.Use[n], out set)) make[j.Use[n]] = set = new HashSet<string>(); set.Add(v); }
                Upscale(make.Keys.Select(h => tex[h]).ToList(), label, (t, o, img) => { foreach (var v in make[t.Hash]) { var raw = Make(v, t, o, img); File.WriteAllBytes(Path.Combine(cache, v), BitConverter.GetBytes(raw.Length).Concat(Archive.Pack(raw)).ToArray()); } });
                Parallel.ForEach(g, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = Stop }, j =>
                {
                    string sum = Assemble(j, cache); lock (gate) File.AppendAllText(DoneFile, j.Plan.Name + "|" + j.Md5 + "|" + sum + "|" + Version + "\r\n");
                });
                foreach (var j in g) foreach (var n in j.Use.Keys) { var v = Variant(j, n); if (v != null && uses.AddOrUpdate(v, 0, (a, b) => b - 1) == 0) File.Delete(Path.Combine(cache, v)); }
            }
        }
        readonly SemaphoreSlim heavy = new SemaphoreSlim(MemoryGb() >= 24 ? 3 : MemoryGb() >= 12 ? 2 : 1);
        byte[] Make(string v, Tex t, Rgba o, Img img)
        {
            var p = v.Split('.'); if (p[1] == "p") return Pic.Finish(o, img, t.Scale, t.Masked); if (p[1] == "e") return Pic.Dds(Pic.Even(img), null, 0);
            heavy.Wait(Stop); try
            {
                int h = int.Parse(p[3].Split('x')[1]); Grain gr; lock (grains) { string key = p[2] + h; if (!grains.TryGetValue(key, out gr)) { gr = new Grain(h); foreach (var s in Sources[p[2]]) gr.Add(sourcePics[s[0] + "/" + s[1]], double.Parse(s[2], System.Globalization.CultureInfo.InvariantCulture)); grains[key] = gr; } }
                return Pic.Dds(gr.Apply(img), null, 0);
            }
            finally { heavy.Release(); }
        }

        // ---- the AI step
        void Upscale(List<Tex> list, string label, Action<Tex, Rgba, Img> then)
        {
            for (int at = 0; at < list.Count; at += 200)
            {
                Stop.ThrowIfCancellationRequested(); var part = list.Skip(at).Take(200).ToList(); string dir = Path.Combine(Work, "ai"), inn = Path.Combine(dir, "in"), outt = Path.Combine(dir, "out"); if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(inn); Directory.CreateDirectory(outt);
                var pics = new ConcurrentDictionary<string, Rgba>(); var opt = new ParallelOptions { MaxDegreeOfParallelism = Threads, CancellationToken = Stop };
                Parallel.ForEach(part.GroupBy(t => t.File), opt, g => { var a = new Archive(g.Key); foreach (var t in g) { var o = Pic.Decode(a.Get(t.Name), t.Masked); if (o == null) { t.Bad = true; continue; } t.Kind = o.Kind; pics[t.Hash] = o; if (AiCache == null || !File.Exists(Path.Combine(AiCache, t.Hash + ".png"))) Pic.WritePadded(Path.Combine(inn, t.Hash + ".png"), o); } });
                var go = part.Where(t => !t.Bad).ToList(); foreach (var t in part.Where(t => t.Bad)) Tick((double)t.W * t.H * 4 / 3, label); var byHash = go.ToDictionary(t => t.Hash);
                if (Directory.EnumerateFiles(inn).Any()) { RunUpscaler(inn, outt, byHash, label, false); if (Left(inn, outt)) { Log("The upscaler stopped early. Trying again in smaller steps."); RunUpscaler(inn, outt, byHash, label, true); if (Left(inn, outt)) throw new UserError("The AI upscaler couldn't finish on this graphics card. It said: " + lastWords); } }
                int odd = 0; Parallel.ForEach(go, opt, t =>
                {
                    string f = Path.Combine(outt, t.Hash + ".png"); bool cached = !File.Exists(f); if (cached) f = Path.Combine(AiCache, t.Hash + ".png"); double off; var o = pics[t.Hash]; var img = Pic.Combine(o, Pic.ReadUpscaled(f, t.W, t.H), t.Scale, out off); if (off > 40) Interlocked.Increment(ref odd); lock (offs) offs.Add(off);
                    then(t, o, img); lock (clock) Tick((double)t.W * t.H * (cached ? 4 / 3.0 : 1 / 3.0), label);
                });
                if (odd > 4 && odd * 5 > go.Count) throw new UserError("The AI upscaler gives broken pictures on this graphics card. A graphics driver update may fix that. Nothing was changed.");
            }
            string d = Path.Combine(Work, "ai"); if (Directory.Exists(d)) Directory.Delete(d, true);
        }
        public string OffStats() { var s = offs.OrderBy(x => x).ToList(); return s.Count == 0 ? "" : string.Format("AI color difference: middle {0:0.0}, 99% {1:0.0}, most {2:0.0}, over 40: {3}", s[s.Count / 2], s[(int)(s.Count * .99)], s.Last(), s.Count(x => x > 40)); }
        static bool Left(string inn, string outt) { return Directory.EnumerateFiles(inn).Any(f => !File.Exists(Path.Combine(outt, Path.GetFileName(f)))); }
        string lastWords = "";
        void RunUpscaler(string inn, string outt, Dictionary<string, Tex> byHash, string label, bool careful)
        {
            foreach (var f in Directory.GetFiles(inn)) if (File.Exists(Path.Combine(outt, Path.GetFileName(f)))) File.Delete(f);
            string exe = Path.Combine(Upscaler, "realesrgan-ncnn-vulkan.exe"); if (!File.Exists(exe)) throw new UserError("The AI upscaler is missing. Unzip the whole download, not just the program.");
            var tail = new Queue<string>(); var seen = new HashSet<string>(); var p = new Process { StartInfo = new ProcessStartInfo(exe, "-i \"" + inn + "\" -o \"" + outt + "\" -n realesrgan-x4plus -f png" + (careful ? " -t 100 -j 1:1:1" : "")) { WorkingDirectory = Upscaler, UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true } };
            DataReceivedEventHandler h = (o, e) => { if (e.Data != null && !e.Data.EndsWith("%")) lock (tail) { tail.Enqueue(e.Data); if (tail.Count > 4) tail.Dequeue(); } }; p.ErrorDataReceived += h; p.OutputDataReceived += h; p.Start(); p.BeginErrorReadLine(); p.BeginOutputReadLine(); try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
            Action count = () => { foreach (var f in Directory.EnumerateFiles(outt)) { string k = Path.GetFileNameWithoutExtension(f); Tex t; if (seen.Add(k) && byHash.TryGetValue(k, out t)) lock (clock) Tick((double)t.W * t.H, label); } };
            while (!p.WaitForExit(400)) { if (Stop.IsCancellationRequested) { try { p.Kill(); p.WaitForExit(5000); } catch { } Stop.ThrowIfCancellationRequested(); } count(); }
            p.WaitForExit(); count(); lock (tail) lastWords = string.Join(" / ", tail);
        }

        // ---- putting a zone file together, then reading it back to check it
        string Assemble(Job j, string cache)
        {
            var a = new Archive(j.Path); var f = j.Plan; var made = new Dictionary<string, string>();
            foreach (var n in j.Use.Keys) { var v = Variant(j, n); if (v == null) continue; var b = File.ReadAllBytes(Path.Combine(cache, v)); a.SetPacked(n, b.Skip(4).ToArray(), BitConverter.ToInt32(b, 0)); made[n] = v; }
            var ren = f.Pics.Where(p => a.By.ContainsKey(p.Key)).ToDictionary(p => p.Key, p => p.Value); var bases = ren.ToDictionary(p => Path.GetFileNameWithoutExtension(p.Key), p => Path.GetFileNameWithoutExtension(p.Value));
            foreach (var n in a.Names.Where(n => n.EndsWith(".wld")).ToList()) { var parts = f.Parts.Where(p => p[1] == n).ToDictionary(p => p[2], p => p[3]); if (bases.Count == 0 && parts.Count == 0) continue; var w = new Wld(a.Get(n)); w.RenamePictures(bases); if (w.RenameParts(parts) != parts.Count) throw new InvalidDataException(f.Name + ": a material name wasn't found"); a.Set(n, w.D); }
            if (ren.Count > 0) a.Rename(ren); string dst = Ready(j); a.Write(dst); var bad = Verify(j, dst, made, ren, bases); if (bad != null) { File.Delete(dst); throw new InvalidDataException("Check failed for " + f.Name + ": " + bad); }
            return Archive.Md5File(dst);
        }
        // average color and solidity of an 8 x 8 grid; what's hidden under see-through parts doesn't count
        static double[] Small(Rgba p) { var r = new double[64 * 4]; for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) { int y0 = y * p.H / 8, y1 = Math.Max((y + 1) * p.H / 8, y0 + 1), x0 = x * p.W / 8, x1 = Math.Max((x + 1) * p.W / 8, x0 + 1); double seen = 0; for (int i = y0; i < y1; i++) for (int k = x0; k < x1; k++) { int q = (i * p.W + k) * 4; double al = p.D[q + 3]; seen += al; for (int c = 0; c < 3; c++) r[(y * 8 + x) * 4 + c] += p.D[q + c] * al; } for (int c = 0; c < 3; c++) r[(y * 8 + x) * 4 + c] /= Math.Max(seen, 1); r[(y * 8 + x) * 4 + 3] = seen / ((y1 - y0) * (x1 - x0)); } return r; }
        string Verify(Job j, string dst, Dictionary<string, string> made, Dictionary<string, string> ren, Dictionary<string, string> bases)
        {
            var a = new Archive(j.Path); var b = new Archive(dst); if (a.Names.Count != b.Names.Count) return "file list"; if (!b.ListIsSound() && a.ListIsSound()) return "checksums"; if (ren.Count > 0 && !b.ListIsSorted()) return "order";
            for (int i = 0; i < a.Names.Count; i++)
            {
                string n = a.Names[i], m; if (!ren.TryGetValue(n, out m)) m = n; if (b.Names[i] != m) return "name of " + n; var x = a.Get(n); var y = b.Get(m); string v;
                if (n.EndsWith(".wld"))
                {
                    var w = new Wld(y); w.RenamePictures(bases.ToDictionary(p => p.Value, p => p.Key)); w.RenameParts(j.Plan.Parts.Where(p => p[1] == n).ToDictionary(p => p[3], p => p[2])); if (w.D.Length != x.Length) return n + " size"; int diff = 0; for (int k = 0; k < x.Length; k++) if (x[k] != w.D[k]) diff++;
                    if (diff > 0 && !SameButCase(x, w.D)) return n + " changed outside its names"; continue;
                }
                if (!made.TryGetValue(n, out v)) { if (!x.SequenceEqual(y)) return n + " should not change"; continue; }
                var t = tex[j.Use[n]]; int W = t.W * t.Scale, H = t.H * t.Scale; var q = v.Split('.'); if (q[1] == "d") { W = int.Parse(q[3].Split('x')[0]); H = int.Parse(q[3].Split('x')[1]); }
                int gw, gh; Pic.Size(y, out gw, out gh); int mips = BitConverter.ToInt32(y, 28); bool five = y[87] == '5'; long want = 128; for (int k = 0; k < mips; k++) want += (long)((Math.Max(W >> k, 1) + 3) / 4) * ((Math.Max(H >> k, 1) + 3) / 4) * (five ? 16 : 8); if (gw != W || gh != H || want != y.Length || Math.Max(W, H) >> (mips - 1) != 1) return n + " has a bad size";
                double[] s = Small(Pic.Decode(x, t.Masked)), r = Small(Pic.Decode(y, t.Masked)); double col = 0, al = 0; int cnt = 0; var tot = new double[3]; for (int k = 0; k < 64; k++) { al += Math.Abs(s[k * 4 + 3] - r[k * 4 + 3]) / 64; if (s[k * 4 + 3] <= 200) continue; cnt++; for (int c = 0; c < 3; c++) { col += Math.Abs(s[k * 4 + c] - r[k * 4 + c]) / 3; tot[c] += s[k * 4 + c] - r[k * 4 + c]; } }
                if ((t.Masked || five) && al > 12) return n + " lost its shape"; if (cnt > 0 && (q[1] == "d" ? tot.Max(c => Math.Abs(c / cnt)) : col / cnt) > (q[1] == "p" ? 8 : 10)) return n + " changed color";
            }
            return null;
        }
        // picture names are compared in lower case, so putting one back can only differ in upper and lower case
        static bool SameButCase(byte[] x, byte[] y) { for (int k = 0; k < x.Length; k++) if (x[k] != y[k] && (x[k] ^ y[k]) != 0x20) return false; return true; }

        // ---- install and undo
        void WaitForEq() { bool said = false; while (EqIsRunning()) { if (!said) { Log("Everything is ready. Close EverQuest to finish."); said = true; } Progress(1, "Close EverQuest to finish"); if (Stop.WaitHandle.WaitOne(1000)) Stop.ThrowIfCancellationRequested(); } if (said) Thread.Sleep(2000); }
        static void Swap(string from, string to, string keep)
        {
            if (File.Exists(to)) File.SetAttributes(to, FileAttributes.Normal); if (File.Exists(keep)) { File.SetAttributes(keep, FileAttributes.Normal); File.Delete(keep); }
            File.Move(to, keep); try { File.Move(from, to); } catch { File.Move(keep, to); throw; }
        }
        void Install(List<Job> jobs)
        {
            WaitForEq(); Progress(1, "Putting the new files in place"); Directory.CreateDirectory(Originals); var done = Lines(DoneFile).GroupBy(l => l[0]).ToDictionary(g => g.Key, g => g.Last());
            foreach (var j in jobs) if (Archive.Md5File(Ready(j)) != done[j.Plan.Name][2] || Archive.Md5File(j.Path) != j.Md5) throw new UserError(j.Plan.Name + " changed while the tool was working. Nothing was replaced; please start again.");
            foreach (var j in jobs) { File.AppendAllText(StateFile, "installed|" + j.Plan.Name + "|" + j.Md5 + "|" + done[j.Plan.Name][2] + "\r\n"); Swap(Ready(j), j.Path, Path.Combine(Originals, j.Plan.Name)); }
            foreach (var j in jobs) if (Archive.Md5File(j.Path) != done[j.Plan.Name][2] || Archive.Md5File(Path.Combine(Originals, j.Plan.Name)) != j.Md5) throw new UserError(j.Plan.Name + " didn't copy correctly. Use the undo button.");
            RaiseMemoryLimit(); Directory.Delete(Work, true); Log(Files(jobs.Count, "is", "are") + " HD now. Your old ones are in " + Originals + ".");
        }
        public void Undo()
        {
            if (!CanUndo()) { Log("There's nothing to undo in this folder."); return; } WaitForEq(); var inst = Lines(StateFile).Where(l => l[0] == "installed").GroupBy(l => l[1]).ToDictionary(g => g.Key, g => g.Last()); var kept = new List<string>(); int n = 0;
            foreach (var o in Directory.GetFiles(Originals, "*.s3d"))
            {
                string f = Path.GetFileName(o), live = Path.Combine(Eq, f); string[] l; bool known = inst.TryGetValue(f, out l); if (known && Archive.Md5File(o) != l[2]) { kept.Add(f + " (the saved copy is damaged)"); continue; }
                if (File.Exists(live)) { string h = Archive.Md5File(live); if (known && h == l[2]) { File.Delete(o); continue; } if (!known || h != l[3]) { kept.Add(f + " (it changed since)"); continue; } File.SetAttributes(live, FileAttributes.Normal); File.Delete(live); }
                File.Move(o, live); n++; Progress((double)n / inst.Count, "Putting your old textures back");
            }
            RestoreMemoryLimit(); Log(Files(n, "is", "are") + " back to normal."); if (kept.Count > 0) Log("Left alone: " + string.Join(", ", kept) + ". The saved copies are still in " + Originals + "."); else Directory.Delete(Home, true);
        }

        // ---- EverQuest drops textures to low quality past 70 MB unless this limit is raised
        const string Ini = @".\Resources\Memory_HD.ini"; static readonly Encoding L1 = Encoding.GetEncoding(28591);
        static readonly string[][] Limits = { new[] { "DownsampleDistance1", "2000.0f" }, new[] { "DownsampleDistance2", "4000.0f" }, new[] { "UpsampleDistance", "1500.0f" }, new[] { "TextureDistance1", "2000" }, new[] { "TextureDistance2", "4000" }, new[] { "MaxHighQualityTextureMem", "1024" }, new[] { "DownsampleTextureMem", "1024" } };
        static readonly Regex Head = new Regex(@"^\[Defaults\][ \t]*\r?\n", RegexOptions.Multiline | RegexOptions.IgnoreCase), Setting = new Regex(@"^MemoryIni[ \t]*=[ \t]*([^\r\n]*)\r?\n?", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        void RaiseMemoryLimit()
        {
            string stock = Path.Combine(Eq, "Resources", "Memory.ini"), mine = Path.Combine(Eq, "Resources", "Memory_HD.ini"), cfg = Path.Combine(Eq, "eqclient.ini"); if (!File.Exists(stock) || !File.Exists(cfg)) { Log("Couldn't raise EverQuest's texture limit, because eqclient.ini or Memory.ini is missing. Start EverQuest once, then run this again."); return; }
            if (!File.Exists(mine)) { string s = File.ReadAllText(stock, L1); foreach (var l in Limits) s = Regex.Replace(s, @"^" + l[0] + @"=[^\r\n]*", l[0] + "=" + l[1], RegexOptions.Multiline); File.WriteAllText(mine, "# Crystal Quest HD textures: a copy of Memory.ini with higher texture limits.\r\n" + s, L1); File.AppendAllText(StateFile, "memoryfile|created\r\n"); }
            string c = File.ReadAllText(cfg, L1); var m = Setting.Match(c); if (m.Success && m.Groups[1].Value.Trim().Equals(Ini, StringComparison.OrdinalIgnoreCase)) return; File.Copy(cfg, Path.Combine(Home, "eqclient.ini.before"), true); string nl = c.Contains("\r\n") ? "\r\n" : "\n";
            if (m.Success) c = c.Substring(0, m.Index) + "MemoryIni=" + Ini + nl + c.Substring(m.Index + m.Length); else { var h = Head.Match(c); c = h.Success ? c.Insert(h.Index + h.Length, "MemoryIni=" + Ini + nl) : "[Defaults]" + nl + "MemoryIni=" + Ini + nl + c; }
            File.WriteAllText(cfg, c, L1); File.AppendAllText(StateFile, "ini|" + (m.Success ? m.Groups[1].Value.Trim() : "") + "\r\n");
        }
        void RestoreMemoryLimit()
        {
            var st = Lines(StateFile); string cfg = Path.Combine(Eq, "eqclient.ini"), mine = Path.Combine(Eq, "Resources", "Memory_HD.ini"); var i = st.FirstOrDefault(l => l[0] == "ini");
            if (i != null && File.Exists(cfg)) { string c = File.ReadAllText(cfg, L1); var m = Setting.Match(c); if (m.Success && m.Groups[1].Value.Trim().Equals(Ini, StringComparison.OrdinalIgnoreCase)) File.WriteAllText(cfg, c.Remove(m.Index, m.Length).Insert(m.Index, i[1] == "" ? "" : "MemoryIni=" + i[1] + (c.Contains("\r\n") ? "\r\n" : "\n")), L1); }
            if (st.Any(l => l[0] == "memoryfile") && File.Exists(mine)) File.Delete(mine);
        }
    }
}
