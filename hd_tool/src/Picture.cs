// Texture reading and writing (BMP, DDS, PNG) and the clean-up after the AI step.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;

namespace CrystalQuestHD
{
    /// Rows stay in file order all the way through. A picture's values run from 0 to 255.
    class Img
    {
        public int W, H, C; public float[] D;
        public Img(int w, int h, int c) { W = w; H = h; C = c; D = new float[w * h * c]; }
        public Img Copy() { var o = new Img(W, H, C); Buffer.BlockCopy(D, 0, o.D, 0, D.Length * 4); return o; }
        public double[] Mean() { var m = new double[C]; for (int i = 0; i < D.Length; i++) m[i % C] += D[i]; for (int k = 0; k < C; k++) m[k] /= W * H; return m; }
        public Img Channel(int k) { var o = new Img(W, H, 1); for (int i = 0; i < o.D.Length; i++) o.D[i] = D[i * C + k]; return o; }
        public Img Gray() { var o = new Img(W, H, 1); for (int i = 0; i < o.D.Length; i++) { float s = 0; for (int k = 0; k < C; k++) s += D[i * C + k]; o.D[i] = s / C; } return o; }
    }
    class Rgba { public int W, H; public byte[] D; public string Kind; }

    static class Pic
    {
        public const int Pad = 16;
        public static bool IsPicture(string n) { return n.EndsWith(".bmp") || n.EndsWith(".dds"); }
        static bool IsDds(byte[] b) { return b.Length > 128 && b[0] == 'D' && b[1] == 'D' && b[2] == 'S' && b[3] == ' '; }
        public static bool Size(byte[] b, out int w, out int h)
        {
            w = h = 0; if (IsDds(b)) { h = BitConverter.ToInt32(b, 12); w = BitConverter.ToInt32(b, 16); return true; }
            if (b.Length > 54 && b[0] == 'B' && b[1] == 'M') { w = BitConverter.ToInt32(b, 18); h = Math.Abs(BitConverter.ToInt32(b, 22)); return true; }
            return false;
        }
        public static Rgba Decode(byte[] b, bool masked)
        {
            int w, h; if (!Size(b, out w, out h) || w <= 0 || h <= 0 || w > 8192 || h > 8192) return null; var o = new Rgba { W = w, H = h, D = new byte[w * h * 4] };
            if (IsDds(b))
            {
                string cc = (b[80] & 4) != 0 ? "" + (char)b[84] + (char)b[85] + (char)b[86] + (char)b[87] : ""; if (cc != "DXT1" && cc != "DXT5") return null;
                if (b.Length < 128 + (w + 3) / 4 * ((h + 3) / 4) * (cc == "DXT5" ? 16 : 8)) return null; Dxt.Decode(b, 128, w, h, cc == "DXT5", o.D); o.Kind = cc; return o;
            }
            if (BitConverter.ToUInt16(b, 28) != 8 || BitConverter.ToInt32(b, 30) != 0) return null;
            int off = BitConverter.ToInt32(b, 10), q = 14 + BitConverter.ToInt32(b, 14), st = (w + 3) & ~3, colors = Math.Min(1024, off - q) / 4; bool flip = BitConverter.ToInt32(b, 22) < 0; if (off + st * h > b.Length) return null;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int ix = b[off + st * (flip ? h - 1 - y : y) + x], p = (y * w + x) * 4; if (ix < colors) { o.D[p] = b[q + ix * 4 + 2]; o.D[p + 1] = b[q + ix * 4 + 1]; o.D[p + 2] = b[q + ix * 4]; }
                o.D[p + 3] = (byte)(ix == 0 && masked ? 0 : 255);
            }
            o.Kind = "BMP8"; return o;
        }

        // ---- PNG, only what the upscaler needs
        static void Be(Stream s, uint v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
        static readonly uint[] PngCrc = Enumerable.Range(0, 256).Select(i => { uint c = (uint)i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; }).ToArray();
        static void Chunk(Stream s, string t, byte[] d) { Be(s, (uint)d.Length); uint c = 0xffffffff; foreach (char x in t) { s.WriteByte((byte)x); c = PngCrc[(c ^ (byte)x) & 255] ^ (c >> 8); } foreach (byte x in d) c = PngCrc[(c ^ x) & 255] ^ (c >> 8); s.Write(d, 0, d.Length); Be(s, c ^ 0xffffffff); }
        /// The picture with its edges repeated all around, so the upscaler keeps repeating walls seamless.
        public static void WritePadded(string path, Rgba src)
        {
            var c = Bleed(src); int W = src.W + 2 * Pad, H = src.H + 2 * Pad; var raw = new byte[H * (W * 3 + 1)];
            for (int y = 0; y < H; y++) { int sy = ((y - Pad) % src.H + src.H) % src.H, p = y * (W * 3 + 1) + 1; for (int x = 0; x < W; x++) { int s = (sy * src.W + ((x - Pad) % src.W + src.W) % src.W) * 3; raw[p++] = c[s]; raw[p++] = c[s + 1]; raw[p++] = c[s + 2]; } }
            using (var f = File.Create(path))
            {
                f.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8); var h = new MemoryStream(); Be(h, (uint)W); Be(h, (uint)H); h.Write(new byte[] { 8, 2, 0, 0, 0 }, 0, 5);
                Chunk(f, "IHDR", h.ToArray()); Chunk(f, "IDAT", Archive.Zlib(raw, 0, raw.Length, CompressionLevel.Fastest)); Chunk(f, "IEND", new byte[0]);
            }
        }
        /// Read an upscaled picture and cut the repeated edge off again.
        public static Img ReadUpscaled(string path, int w, int h)
        {
            var d = File.ReadAllBytes(path); int p = 8, W = 0, H = 0, bpp = 0; var z = new MemoryStream(); Func<int, int> be = o => d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3];
            while (p + 8 <= d.Length)
            {
                int n = be(p); string t = "" + (char)d[p + 4] + (char)d[p + 5] + (char)d[p + 6] + (char)d[p + 7];
                if (t == "IHDR") { W = be(p + 8); H = be(p + 12); if (d[p + 16] != 8 || (d[p + 17] != 2 && d[p + 17] != 6) || d[p + 20] != 0) throw new InvalidDataException("unexpected PNG type"); bpp = d[p + 17] == 2 ? 3 : 4; }
                if (t == "IDAT") z.Write(d, p + 8, n); p += 12 + n;
            }
            int e = Pad * 4; if (W != w * 4 + 2 * e || H != h * 4 + 2 * e) throw new InvalidDataException("upscaled picture has the wrong size");
            int st = W * bpp; var row = new byte[st]; var prev = new byte[st]; var o_ = new Img(w * 4, h * 4, 3); z.Position = 2;
            using (var s = new DeflateStream(z, CompressionMode.Decompress))
                for (int y = 0; y < H; y++)
                {
                    int f = s.ReadByte(); for (int got = 0; got < st;) { int r = s.Read(row, got, st - got); if (r <= 0) throw new InvalidDataException("cut-off PNG"); got += r; }
                    for (int x = 0; x < st; x++)
                    {
                        int a = x >= bpp ? row[x - bpp] : 0, b = prev[x], c = x >= bpp ? prev[x - bpp] : 0, v = 0;
                        if (f == 1) v = a; else if (f == 2) v = b; else if (f == 3) v = (a + b) >> 1; else if (f == 4) { int q = a + b - c, pa = Math.Abs(q - a), pb = Math.Abs(q - b), pc = Math.Abs(q - c); v = pa <= pb && pa <= pc ? a : pb <= pc ? b : c; }
                        row[x] = (byte)(row[x] + v);
                    }
                    if (y >= e && y < H - e) { int t = (y - e) * w * 4 * 3; for (int x = 0; x < w * 4; x++) for (int k = 0; k < 3; k++) o_.D[t++] = row[(x + e) * bpp + k]; }
                    var sw = prev; prev = row; row = sw;
                }
            return o_;
        }

        // ---- resizing and blurring; everything wraps around, because walls and floors repeat
        static float Cubic(double t) { return (float)(t < 1 ? (1.5 * t - 2.5) * t * t + 1 : t < 2 ? ((-.5 * t + 2.5) * t - 4) * t + 2 : 0); }
        public static Img Up(Img a, int s)
        {
            if (s == 1) return a.Copy(); int w = a.W, h = a.H, c = a.C, W = w * s, H = h * s; var m = new Img(W, h, c); var o = new Img(W, H, c); var ix = new int[4]; var f = new float[4];
            for (int x = 0; x < W; x++)
            {
                double u = (x + .5) / s - .5; int b = (int)Math.Floor(u); for (int j = 0; j < 4; j++) { f[j] = Cubic(Math.Abs(u - (b - 1 + j))); ix[j] = ((b - 1 + j) % w + w) % w * c; }
                for (int y = 0; y < h; y++) { int r = y * w * c, q = (y * W + x) * c; for (int k = 0; k < c; k++) m.D[q + k] = f[0] * a.D[r + ix[0] + k] + f[1] * a.D[r + ix[1] + k] + f[2] * a.D[r + ix[2] + k] + f[3] * a.D[r + ix[3] + k]; }
            }
            int n = W * c;
            for (int y = 0; y < H; y++)
            {
                double u = (y + .5) / s - .5; int b = (int)Math.Floor(u); for (int j = 0; j < 4; j++) { f[j] = Cubic(Math.Abs(u - (b - 1 + j))); ix[j] = ((b - 1 + j) % h + h) % h * n; }
                float f0 = f[0], f1 = f[1], f2 = f[2], f3 = f[3]; int i0 = ix[0], i1 = ix[1], i2 = ix[2], i3 = ix[3], q = y * n; for (int x = 0; x < n; x++) o.D[q + x] = f0 * m.D[i0 + x] + f1 * m.D[i1 + x] + f2 * m.D[i2 + x] + f3 * m.D[i3 + x];
            }
            return o;
        }
        public static Img Down(Img a, int s)
        {
            if (s == 1) return a.Copy(); var o = new Img(a.W / s, a.H / s, a.C); float k = 1f / (s * s);
            for (int y = 0; y < a.H; y++) for (int x = 0; x < a.W; x++) { int p = (y * a.W + x) * a.C, q = (y / s * o.W + x / s) * a.C; for (int i = 0; i < a.C; i++) o.D[q + i] += a.D[p + i] * k; }
            return o;
        }
        static Img Convolve(Img a, float[] k)
        {
            int r = k.Length / 2, w = a.W, h = a.H, c = a.C, n = w * c; var m = new Img(w, h, c); var o = new Img(w, h, c); var row = new float[(w + 2 * r) * c];
            for (int y = 0; y < h; y++)
            {
                for (int x = -r; x < w + r; x++) { int s = (y * w + ((x % w) + w) % w) * c, q = (x + r) * c; for (int i = 0; i < c; i++) row[q + i] = a.D[s + i]; }
                for (int x = 0; x < n; x++) { float v = 0; for (int j = 0, p = x; j < k.Length; j++, p += c) v += k[j] * row[p]; m.D[y * n + x] = v; }
            }
            for (int y = 0; y < h; y++) for (int j = -r; j <= r; j++) { float f = k[j + r]; int s = (((y + j) % h) + h) % h * n, q = y * n; for (int x = 0; x < n; x++) o.D[q + x] += f * m.D[s + x]; }
            return o;
        }
        public static Img Gauss(Img a, double sig) { int r = Math.Max(1, (int)Math.Ceiling(sig * 4.5)); var k = new double[2 * r + 1]; for (int i = -r; i <= r; i++) k[i + r] = Math.Exp(-i * i / (2 * sig * sig)); double t = k.Sum(); return Convolve(a, k.Select(x => (float)(x / t)).ToArray()); }
        static readonly float[] Small = { .0625f, .25f, .375f, .25f, .0625f };

        /// Spread the picture's colors under its see-through parts, so no key color leaks into the edges.
        static byte[] Bleed(Rgba o)
        {
            int w = o.W, h = o.H, n = w * h, solid = 0; var c = new float[n * 3]; var k = new bool[n]; double m0 = 0, m1 = 0, m2 = 0; var r = new byte[n * 3];
            for (int i = 0; i < n; i++) if (o.D[i * 4 + 3] >= 128) { k[i] = true; solid++; m0 += c[i * 3] = o.D[i * 4]; m1 += c[i * 3 + 1] = o.D[i * 4 + 1]; m2 += c[i * 3 + 2] = o.D[i * 4 + 2]; }
            if (solid == n || solid == 0) { for (int i = 0; i < n; i++) { r[i * 3] = o.D[i * 4]; r[i * 3 + 1] = o.D[i * 4 + 1]; r[i * 3 + 2] = o.D[i * 4 + 2]; } return r; }
            var add = new List<int>(); var val = new List<float>();
            for (int it = 0; it < 24; it++)
            {
                add.Clear(); val.Clear();
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                {
                    int i = y * w + x; if (k[i]) continue; int cnt = 0; float a = 0, b = 0, d = 0;
                    for (int q = 0; q < 4; q++) { int j = q == 0 ? y * w + (x + 1) % w : q == 1 ? y * w + (x + w - 1) % w : q == 2 ? (y + 1) % h * w + x : (y + h - 1) % h * w + x; if (k[j]) { cnt++; a += c[j * 3]; b += c[j * 3 + 1]; d += c[j * 3 + 2]; } }
                    if (cnt > 0) { add.Add(i); val.Add(a / cnt); val.Add(b / cnt); val.Add(d / cnt); }
                }
                if (add.Count == 0) break; for (int j = 0; j < add.Count; j++) { int i = add[j]; k[i] = true; c[i * 3] = val[j * 3]; c[i * 3 + 1] = val[j * 3 + 1]; c[i * 3 + 2] = val[j * 3 + 2]; }
            }
            for (int i = 0; i < n; i++) if (!k[i]) { c[i * 3] = (float)(m0 / solid); c[i * 3 + 1] = (float)(m1 / solid); c[i * 3 + 2] = (float)(m2 / solid); }
            for (int i = 0; i < r.Length; i++) r[i] = (byte)c[i]; return r;
        }
        static Img Colors(Rgba o) { var b = Bleed(o); var r = new Img(o.W, o.H, 3); for (int i = 0; i < b.Length; i++) r.D[i] = b[i]; return r; }
        static void Clip(Img a) { for (int i = 0; i < a.D.Length; i++) { float v = a.D[i]; a.D[i] = v < 0 ? 0 : v > 255 ? 255 : v; } }

        /// The AI result with the original's true colors and a little of its own grain. off = how far the AI's colors were from the original's.
        public static Img Combine(Rgba o, Img big, int s, out double off)
        {
            var src = Colors(o); if (s == 2) big = Down(big, 2); var small = Down(big, s); var diff = new Img(o.W, o.H, 3); double t = 0;
            for (int i = 0; i < diff.D.Length; i++) { diff.D[i] = src.D[i] - small.D[i]; t += Math.Abs(diff.D[i]); }
            off = t / diff.D.Length; var low = Convolve(diff, Small); for (int i = 0; i < diff.D.Length; i++) diff.D[i] = low.D[i] + .35f * (diff.D[i] - low.D[i]);
            var u = Up(diff, s); for (int i = 0; i < u.D.Length; i++) u.D[i] += big.D[i]; Clip(u); return u;
        }
        public static byte[] Finish(Rgba o, Img rgb, int s, bool masked)
        {
            bool see = false; for (int i = 3; i < o.D.Length; i += 4) if (o.D[i] < 255) { see = true; break; }
            if (o.Kind != "DXT5" && !(see && masked)) return Dds(rgb, null, 0);
            var al = new Img(o.W, o.H, 1); for (int i = 0; i < al.D.Length; i++) al.D[i] = o.D[i * 4 + 3]; al = Up(al, s);
            if (o.Kind == "DXT5") { Clip(al); return Dds(rgb, al, 5); }
            for (int i = 0; i < al.D.Length; i++) al.D[i] = al.D[i] >= 127.5f ? 255 : 0; return Dds(rgb, al, 1);
        }
        static double Quantile(float[] v, double q) { var s = (float[])v.Clone(); Array.Sort(s); double p = q * (s.Length - 1); int i = (int)Math.Floor(p); return i + 1 < s.Length ? s[i] + (s[i + 1] - (double)s[i]) * (p - i) : s[i]; }
        static Img Half(Img a)
        {
            if (a.H > 1) { var o = new Img(a.W, a.H / 2, a.C); int n = a.W * a.C; for (int y = 0; y < o.H; y++) for (int x = 0; x < n; x++) o.D[y * n + x] = (a.D[2 * y * n + x] + a.D[(2 * y + 1) * n + x]) / 2; a = o; }
            if (a.W > 1) { var o = new Img(a.W / 2, a.H, a.C); int c = a.C; for (int y = 0; y < o.H; y++) for (int x = 0; x < o.W; x++) for (int k = 0; k < c; k++) o.D[(y * o.W + x) * c + k] = (a.D[(y * a.W + 2 * x) * c + k] + a.D[(y * a.W + 2 * x + 1) * c + k]) / 2; a = o; }
            return a;
        }
        /// Compressed DDS with all its smaller sizes. mode 0 = solid, 1 = cut-out, 5 = soft see-through
        public static byte[] Dds(Img rgb, Img al, int mode)
        {
            int W = rgb.W, H = rgb.H, levels = 0; var body = new MemoryStream(); int first = 0; double cover = 0; if (mode == 1) { foreach (float v in al.D) if (v >= 128) cover++; cover /= al.D.Length; }
            while (true)
            {
                int n = rgb.W * rgb.H; var u = new byte[n * 4]; double t = -1; if (mode == 1 && levels > 0 && cover > 0 && cover < 1) t = Math.Max(1, Quantile(al.D, 1 - cover));      // keep leaves as full at a distance as up close
                for (int i = 0; i < n; i++)
                {
                    for (int k = 0; k < 3; k++) { float v = rgb.D[i * 3 + k] + .5f; u[i * 4 + k] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v); }
                    if (mode == 0) u[i * 4 + 3] = 255; else if (t >= 0) u[i * 4 + 3] = (byte)(al.D[i] >= t ? 255 : 0); else { float v = al.D[i] + .5f; u[i * 4 + 3] = (byte)(v > 255 ? 255 : v); }
                }
                var b = Dxt.Encode(u, rgb.W, rgb.H, mode); body.Write(b, 0, b.Length); if (levels++ == 0) first = b.Length; if (rgb.W == 1 && rgb.H == 1) break; rgb = Half(rgb); if (al != null) al = Half(al);
            }
            var o = new MemoryStream(); var w = new BinaryWriter(o); w.Write(new[] { (byte)'D', (byte)'D', (byte)'S', (byte)' ' }); foreach (int v in new[] { 124, 0xA1007, H, W, first, 0, levels }) w.Write(v); w.Write(new byte[44]);
            w.Write(32); w.Write(4); w.Write(new[] { (byte)'D', (byte)'X', (byte)'T', (byte)(mode == 5 ? '5' : '1') }); w.Write(new byte[20]); w.Write(0x401008); w.Write(new byte[16]); body.WriteTo(o); return o.ToArray();
        }

        // ---- rough surfaces: make the sharpness even by filling soft patches with the texture's own detail
        static readonly int[,] Shift = { { 616, 699 }, { 217, 700 }, { 492, 520 }, { 591, 379 }, { 806, 237 }, { 374, 439 }, { 555, 455 }, { 284, 231 } };      // of 1024
        static Img Energy(Img d, double win) { var g = d.Gray(); for (int i = 0; i < g.D.Length; i++) g.D[i] *= g.D[i]; g = Gauss(g, win); for (int i = 0; i < g.D.Length; i++) g.D[i] = (float)Math.Sqrt(Math.Max(g.D[i], 1e-6f)); return g; }
        public static Img Even(Img rgb)
        {
            var a = rgb.Copy(); int w = a.W, h = a.H, turn = 0; double k = h / 1024.0;
            foreach (var fw in new[] { new[] { 9 * k, 30 * k }, new[] { 3 * k, 18 * k } })
            {
                var bas = Gauss(a, fw[0]); var d = new Img(w, h, 3); for (int i = 0; i < d.D.Length; i++) d.D[i] = a.D[i] - bas.D[i]; var e = Energy(d, fw[1]); double goal = Quantile(e.D, .6); var bg = bas.Gray(); var have = new double[w * h]; for (int i = 0; i < have.Length; i++) have[i] = (double)e.D[i] * e.D[i];
                for (int t = 0; t < 4; t++, turn++)
                {
                    int sy = Shift[turn, 0] * h / 1024, sx = Shift[turn, 1] * w / 1024; Func<int, int> from = i => ((i / w - sy + h) % h) * w + (i % w - sx + w) % w; var g = new Img(w, h, 1);
                    for (int i = 0; i < have.Length; i++) { double eq = e.D[from(i)]; g.D[i] = eq > goal * .7 ? (float)Math.Min(Math.Sqrt(Math.Max(goal * goal - have[i], 0)) / eq, 1) : 0; }
                    g = Gauss(g, fw[1] / 3);
                    for (int i = 0; i < have.Length; i++) { int j = from(i); double tone = Math.Min(1.6, Math.Max(.4, (bg.D[i] + 12) / (bg.D[j] + 12))), f = g.D[i] * tone; for (int c = 0; c < 3; c++) a.D[i * 3 + c] += (float)(d.D[j * 3 + c] * f); have[i] += f * e.D[j] * f * e.D[j]; }
                }
            }
            Clip(a); return a;
        }
        public static Img Fit(Img a, int h) { return a.H == h ? a : a.H > h ? Down(a, a.H / h) : Up(a, h / a.H); }
    }

    /// Close-up grain (grass, rock, mud, lava ...) laid over pictures that a zone stretches very far. Picked by color.
    class Grain
    {
        class Kind { public double[] Color; public float Amount; public List<Img> Layers = new List<Img>(); }
        readonly List<Kind> kinds = new List<Kind>(); readonly int N;
        public Grain(int n) { N = n; }
        public void Add(Img a, double amount)
        {
            var k = new Kind { Color = a.Mean(), Amount = (float)amount };
            foreach (var l in new[] { new[] { 4, 0, 1.0 }, new[] { 16, 1, .55 } })
            {
                var q = Pic.Fit(a, Math.Max(N / (int)l[0], 64)); if (l[1] == 1) q = Turn(q); else q = q.Copy(); for (int i = 0; i < q.D.Length; i++) q.D[i] = (float)Math.Log(Math.Max(q.D[i], 6)); var g = Pic.Gauss(q, q.H / 28.0);
                for (int i = 0; i < q.D.Length; i += 3) { float r = q.D[i] - g.D[i], s = q.D[i + 1] - g.D[i + 1], t = q.D[i + 2] - g.D[i + 2], m = (r + s + t) / 3; q.D[i] = Lim((m + .5f * (r - m)) * (float)l[2]); q.D[i + 1] = Lim((m + .5f * (s - m)) * (float)l[2]); q.D[i + 2] = Lim((m + .5f * (t - m)) * (float)l[2]); }
                k.Layers.Add(q);
            }
            kinds.Add(k);
        }
        static float Lim(float v) { return v < -.9f ? -.9f : v > .7f ? .7f : v; }
        static Img Turn(Img a)
        {
            var o = new Img(a.W, a.H, 3); bool sq = a.W == a.H;
            for (int y = 0; y < a.H; y++) for (int x = 0; x < a.W; x++) { int s = sq ? (x * a.W + a.W - 1 - y) * 3 : ((a.H - 1 - y) * a.W + a.W - 1 - x) * 3, d = (y * a.W + x) * 3; o.D[d] = a.D[s]; o.D[d + 1] = a.D[s + 1]; o.D[d + 2] = a.D[s + 2]; }
            return o;
        }
        static double[] Hue(double r, double g, double b) { double s = r + g + b + 1; return new[] { r / s * 420, g / s * 420, b / s * 420, r * .22, g * .22, b * .22 }; }
        public Img Apply(Img a)
        {
            int n = kinds.Count; var b = Pic.Gauss(a, a.H / 170.0); var C = kinds.Select(k => Hue(k.Color[0], k.Color[1], k.Color[2])).ToArray(); var w = new Img(a.W, a.H, n); var d = new double[n];
            for (int i = 0; i < a.W * a.H; i++)
            {
                var h = Hue(b.D[i * 3], b.D[i * 3 + 1], b.D[i * 3 + 2]); double lo = double.MaxValue, sum = 0;
                for (int k = 0; k < n; k++) { d[k] = 0; for (int c = 0; c < 6; c++) d[k] += (h[c] - C[k][c]) * (h[c] - C[k][c]); lo = Math.Min(lo, d[k]); }
                for (int k = 0; k < n; k++) sum += d[k] = Math.Exp(-(d[k] - lo) / 90); for (int k = 0; k < n; k++) w.D[i * n + k] = (float)(d[k] / sum);
            }
            if (N > a.H) w = Pic.Up(w, N / a.H); var o = Pic.Fit(a, N); if (o == a) o = a.Copy(); for (int i = 0; i < o.D.Length; i++) o.D[i] = (float)Math.Log(Math.Max(o.D[i], 1));
            for (int k = 0; k < n; k++)
            {
                float top = 0; for (int i = k; i < w.D.Length; i += n) top = Math.Max(top, w.D[i]); if (top < .02) continue;
                foreach (var q in kinds[k].Layers) for (int y = 0; y < o.H; y++) for (int x = 0; x < o.W; x++) { int p = (y * o.W + x) * 3, s = (y % q.H * q.W + x % q.W) * 3; float f = kinds[k].Amount * w.D[(y * o.W + x) * n + k]; o.D[p] += f * q.D[s]; o.D[p + 1] += f * q.D[s + 1]; o.D[p + 2] += f * q.D[s + 2]; }
            }
            for (int i = 0; i < o.D.Length; i++) o.D[i] = (float)Math.Exp(o.D[i]); double[] was = a.Mean(), now = o.Mean(); for (int i = 0; i < o.D.Length; i++) o.D[i] = (float)Math.Min(255, Math.Max(0, o.D[i] * (was[i % 3] / now[i % 3]))); return o;      // same overall color as before
        }
    }

    static unsafe class Dxt
    {
        static void Un565(int c, int* o) { int r = c >> 11, g = (c >> 5) & 63, b = c & 31; o[0] = (r << 3) | (r >> 2); o[1] = (g << 2) | (g >> 4); o[2] = (b << 3) | (b >> 2); }
        static void Palette(int c0, int c1, bool four, int* p)
        {
            Un565(c0, p); Un565(c1, p + 3);
            for (int k = 0; k < 3; k++) if (four) { p[6 + k] = (2 * p[k] + p[3 + k]) / 3; p[9 + k] = (p[k] + 2 * p[3 + k]) / 3; } else { p[6 + k] = (p[k] + p[3 + k]) / 2; p[9 + k] = 0; }
        }
        public static void Decode(byte[] src, int at, int w, int h, bool five, byte[] dst)
        {
            int* p = stackalloc int[12]; int* al = stackalloc int[16]; int* a = stackalloc int[8];
            fixed (byte* s = src, o0 = dst)
            {
                byte* b = s + at;
                for (int y = 0; y < h; y += 4) for (int x = 0; x < w; x += 4)
                {
                    for (int i = 0; i < 16; i++) al[i] = 255;
                    if (five)
                    {
                        a[0] = b[0]; a[1] = b[1]; ulong bits = 0; for (int i = 0; i < 6; i++) bits |= (ulong)b[2 + i] << (8 * i);
                        if (a[0] > a[1]) for (int i = 1; i < 7; i++) a[i + 1] = ((7 - i) * a[0] + i * a[1]) / 7; else { for (int i = 1; i < 5; i++) a[i + 1] = ((5 - i) * a[0] + i * a[1]) / 5; a[6] = 0; a[7] = 255; }
                        for (int i = 0; i < 16; i++) al[i] = a[(int)(bits >> (3 * i)) & 7]; b += 8;
                    }
                    int c0 = b[0] | b[1] << 8, c1 = b[2] | b[3] << 8; bool four = five || c0 > c1; uint ix = b[4] | (uint)b[5] << 8 | (uint)b[6] << 16 | (uint)b[7] << 24; Palette(c0, c1, four, p); b += 8;
                    for (int i = 0; i < 16; i++) { int px = x + (i & 3), py = y + (i >> 2), k = (int)(ix >> (2 * i)) & 3; if (px >= w || py >= h) continue; byte* o = o0 + (py * w + px) * 4; o[0] = (byte)p[k * 3]; o[1] = (byte)p[k * 3 + 1]; o[2] = (byte)p[k * 3 + 2]; o[3] = (byte)(!four && k == 3 ? 0 : al[i]); }
                }
            }
        }
        static int Q(float v, int m) { int r = (int)(v * m / 255 + .5f); return r < 0 ? 0 : r > m ? m : r; }
        static int Q565(float* c) { return Q(c[0], 31) << 11 | Q(c[1], 63) << 5 | Q(c[2], 31); }
        static int Assign(byte* px, byte* solid, int c0, int c1, bool four, byte* ix)
        {
            int* p = stackalloc int[12]; int err = 0, n = four ? 4 : 3; Palette(c0, c1, four, p);
            for (int i = 0; i < 16; i++)
            {
                if (solid[i] == 0) { ix[i] = 3; continue; } int best = 1 << 30;
                for (int k = 0; k < n; k++) { int a = px[i * 4] - p[k * 3], b = px[i * 4 + 1] - p[k * 3 + 1], c = px[i * 4 + 2] - p[k * 3 + 2], e = 3 * a * a + 6 * b * b + c * c; if (e < best) { best = e; ix[i] = (byte)k; } }
                err += best;
            }
            return err;
        }
        static void Color(byte* px, bool cut, byte* o)
        {
            byte* solid = stackalloc byte[16]; byte* ix = stackalloc byte[16]; byte* bx = stackalloc byte[16]; int n = 0; float* m = stackalloc float[3]; float* C = stackalloc float[6]; float* v = stackalloc float[3]; float* e0 = stackalloc float[3]; float* e1 = stackalloc float[3]; float* ax = stackalloc float[3]; float* bb_ = stackalloc float[3];
            for (int k = 0; k < 3; k++) m[k] = 0; for (int k = 0; k < 6; k++) C[k] = 0; for (int i = 0; i < 16; i++) bx[i] = 0;
            for (int i = 0; i < 16; i++) { solid[i] = (byte)(!cut || px[i * 4 + 3] >= 128 ? 1 : 0); if (solid[i] != 0) { n++; for (int k = 0; k < 3; k++) m[k] += px[i * 4 + k]; } }
            if (n == 0) { for (int i = 0; i < 8; i++) o[i] = (byte)(i < 4 ? 0 : 255); return; }
            bool four = n == 16; for (int k = 0; k < 3; k++) m[k] /= n;
            for (int i = 0; i < 16; i++) if (solid[i] != 0) { float a = px[i * 4] - m[0], b = px[i * 4 + 1] - m[1], c = px[i * 4 + 2] - m[2]; C[0] += a * a; C[1] += a * b; C[2] += a * c; C[3] += b * b; C[4] += b * c; C[5] += c * c; }
            v[0] = v[1] = v[2] = .577f;
            for (int t = 0; t < 6; t++) { float a = C[0] * v[0] + C[1] * v[1] + C[2] * v[2], b = C[1] * v[0] + C[3] * v[1] + C[4] * v[2], c = C[2] * v[0] + C[4] * v[1] + C[5] * v[2], l = (float)Math.Sqrt(a * a + b * b + c * c); if (l < 1e-6f) break; v[0] = a / l; v[1] = b / l; v[2] = c / l; }
            float lo = 1e9f, hi = -1e9f; for (int i = 0; i < 16; i++) if (solid[i] != 0) { float d = (px[i * 4] - m[0]) * v[0] + (px[i * 4 + 1] - m[1]) * v[1] + (px[i * 4 + 2] - m[2]) * v[2]; if (d < lo) lo = d; if (d > hi) hi = d; }
            float inn = (hi - lo) / 32; lo += inn; hi -= inn; for (int k = 0; k < 3; k++) { e0[k] = m[k] + hi * v[k]; e1[k] = m[k] + lo * v[k]; }
            int b0 = 0, b1 = 0, be = 1 << 30;
            for (int it = 0; it < 3; it++)
            {
                int c0 = Q565(e0), c1 = Q565(e1); if (four ? c0 < c1 : c0 > c1) { int t = c0; c0 = c1; c1 = t; }
                bool f4 = four && c0 != c1; int e = Assign(px, solid, c0, c1, f4, ix); if (e < be) { be = e; b0 = c0; b1 = c1; for (int i = 0; i < 16; i++) bx[i] = ix[i]; }
                float aa = 0, bb = 0, ab = 0; for (int k = 0; k < 3; k++) ax[k] = bb_[k] = 0;
                for (int i = 0; i < 16; i++) if (solid[i] != 0) { int q = ix[i]; float a = q == 0 ? 1 : q == 1 ? 0 : f4 ? (q == 2 ? 2 / 3f : 1 / 3f) : q == 2 ? .5f : 0, b = 1 - a; aa += a * a; bb += b * b; ab += a * b; for (int k = 0; k < 3; k++) { ax[k] += a * px[i * 4 + k]; bb_[k] += b * px[i * 4 + k]; } }
                float det = aa * bb - ab * ab; if (Math.Abs(det) < 1e-4f) break; for (int k = 0; k < 3; k++) { e0[k] = (ax[k] * bb - bb_[k] * ab) / det; e1[k] = (bb_[k] * aa - ax[k] * ab) / det; }
            }
            uint bits = 0; for (int i = 0; i < 16; i++) bits |= (uint)bx[i] << (2 * i); o[0] = (byte)b0; o[1] = (byte)(b0 >> 8); o[2] = (byte)b1; o[3] = (byte)(b1 >> 8); *(uint*)(o + 4) = bits;
        }
        static void Alpha(byte* px, byte* o)
        {
            int hi = 0, lo = 255; for (int i = 0; i < 16; i++) { int v = px[i * 4 + 3]; if (v > hi) hi = v; if (v < lo) lo = v; }
            ulong bits = 0; if (hi > lo)
            {
                int* a = stackalloc int[8]; a[0] = hi; a[1] = lo; for (int i = 1; i < 7; i++) a[i + 1] = ((7 - i) * hi + i * lo) / 7;
                for (int i = 0; i < 16; i++) { int b = 999, k = 0; for (int j = 0; j < 8; j++) { int d = Math.Abs(px[i * 4 + 3] - a[j]); if (d < b) { b = d; k = j; } } bits |= (ulong)k << (3 * i); }
            }
            o[0] = (byte)hi; o[1] = (byte)lo; for (int i = 0; i < 6; i++) o[2 + i] = (byte)(bits >> (8 * i));
        }
        public static byte[] Encode(byte[] rgba, int w, int h, int mode)
        {
            var r = new byte[(w + 3) / 4 * ((h + 3) / 4) * (mode == 5 ? 16 : 8)]; byte* px = stackalloc byte[64];
            fixed (byte* s = rgba, o0 = r)
            {
                byte* o = o0;
                for (int y = 0; y < h; y += 4) for (int x = 0; x < w; x += 4)
                {
                    for (int i = 0; i < 16; i++) { int sx = Math.Min(x + (i & 3), w - 1), sy = Math.Min(y + (i >> 2), h - 1); *(uint*)(px + i * 4) = *(uint*)(s + (sy * w + sx) * 4); }
                    if (mode == 5) { Alpha(px, o); o += 8; } Color(px, mode == 1, o); o += 8;
                }
            }
            return r;
        }
    }
}
