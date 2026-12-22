// EverQuest .s3d archives and the .wld name tables inside them.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace CrystalQuestHD
{
    class Entry { public uint Crc; public int Off, Size; public byte[] Packed; }

    class Archive
    {
        const uint DirCrc = 0x61580AC9;
        static readonly Encoding L1 = Encoding.GetEncoding(28591);
        static readonly uint[] Tab = MakeTab();
        uint ver; byte[] tail; List<Entry> items = new List<Entry>(), order; Entry dir;
        public List<string> Names = new List<string>();
        public Dictionary<string, Entry> By = new Dictionary<string, Entry>();

        static uint[] MakeTab()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++) { uint c = i << 24; for (int k = 0; k < 8; k++) c = (c & 0x80000000) != 0 ? (c << 1) ^ 0x04C11DB7 : c << 1; t[i] = c; }
            return t;
        }
        public static uint Crc(string n) { uint c = 0; foreach (byte x in L1.GetBytes(n + "\0")) c = (c << 8) ^ Tab[((c >> 24) ^ x) & 255]; return c; }
        static uint U(byte[] d, int p) { return BitConverter.ToUInt32(d, p); }

        public Archive(string path)
        {
            var d = File.ReadAllBytes(path); int off = (int)U(d, 0);
            if (d[4] != 'P' || d[5] != 'F' || d[6] != 'S' || d[7] != ' ') throw new InvalidDataException("not an EverQuest archive: " + path);
            ver = U(d, 8); int n = (int)U(d, off); int end = off + 4 + 12 * n; tail = d.Skip(end).ToArray();
            for (int i = 0; i < n; i++)
            {
                int q = off + 4 + 12 * i, o = (int)U(d, q + 4), size = (int)U(d, q + 8), p = o, got = 0;
                while (got < size) { int c = (int)U(d, p); got += (int)U(d, p + 4); p += 8 + c; }
                var b = new byte[p - o]; Buffer.BlockCopy(d, o, b, 0, b.Length); items.Add(new Entry { Crc = U(d, q), Off = o, Size = size, Packed = b });
            }
            dir = items.FirstOrDefault(e => e.Crc == DirCrc) ?? items.OrderByDescending(e => e.Off).First();
            var raw = Unpack(dir); int at = 4; int cnt = (int)U(raw, 0);
            for (int i = 0; i < cnt; i++) { int l = (int)U(raw, at); Names.Add(L1.GetString(raw, at + 4, l).TrimEnd('\0').ToLowerInvariant()); at += 4 + l; }
            order = items.Where(e => e != dir).OrderBy(e => e.Off).ToList();
            if (order.Count != Names.Count) throw new InvalidDataException("file list does not match: " + path);
            for (int i = 0; i < Names.Count; i++) By[Names[i]] = order[i];
        }
        public byte[] Get(string n) { return Unpack(By[n]); }
        public static byte[] Unpack(Entry e)
        {
            var o = new byte[e.Size]; int p = 0, at = 0;
            while (p < e.Packed.Length)
            {
                int c = (int)U(e.Packed, p), u = (int)U(e.Packed, p + 4);
                using (var z = new DeflateStream(new MemoryStream(e.Packed, p + 10, c - 6), CompressionMode.Decompress))
                    for (int got = 0; got < u;) { int r = z.Read(o, at + got, u - got); if (r <= 0) throw new InvalidDataException("damaged block"); got += r; }
                p += 8 + c; at += u;
            }
            return o;
        }
        public static byte[] Zlib(byte[] raw, int at, int len, CompressionLevel lv = CompressionLevel.Optimal)
        {
            var ms = new MemoryStream(len / 2 + 64); ms.WriteByte(0x78); ms.WriteByte(0x9C);
            using (var z = new DeflateStream(ms, lv, true)) z.Write(raw, at, len);
            uint a = 1, b = 0; for (int i = at, end = at + len; i < end;) { int stop = Math.Min(end, i + 3800); for (; i < stop; i++) { a += raw[i]; b += a; } a %= 65521; b %= 65521; }
            ms.WriteByte((byte)(b >> 8)); ms.WriteByte((byte)b); ms.WriteByte((byte)(a >> 8)); ms.WriteByte((byte)a); return ms.ToArray();
        }
        public static byte[] Pack(byte[] raw)
        {
            var ms = new MemoryStream(raw.Length / 2 + 64);
            for (int i = 0; i < raw.Length; i += 8192) { int n = Math.Min(8192, raw.Length - i); var c = Zlib(raw, i, n); ms.Write(BitConverter.GetBytes(c.Length), 0, 4); ms.Write(BitConverter.GetBytes(n), 0, 4); ms.Write(c, 0, c.Length); }
            return ms.ToArray();
        }
        public void Set(string n, byte[] raw) { SetPacked(n, Pack(raw), raw.Length); }
        public void SetPacked(string n, byte[] packed, int size) { var e = By[n]; e.Packed = packed; e.Size = size; }

        /// Rename files inside the archive (same length), fix their checksums and keep the list sorted the way EverQuest expects.
        public void Rename(Dictionary<string, string> ren)
        {
            var raw = Unpack(dir); int at = 4;
            for (int i = 0; i < Names.Count; i++)
            {
                int l = (int)U(raw, at); string n = Names[i], nn;
                if (ren.TryGetValue(n, out nn))
                {
                    if (nn.Length != n.Length || By.ContainsKey(nn)) throw new InvalidDataException("cannot rename " + n);
                    var b = L1.GetBytes(nn); Buffer.BlockCopy(b, 0, raw, at + 4, b.Length); var e = By[n]; e.Crc = Crc(nn); By.Remove(n); By[nn] = e; Names[i] = nn;
                }
                at += 4 + l;
            }
            dir.Packed = Pack(raw); dir.Size = raw.Length;
            var rest = items.Where(e => e != dir).OrderBy(e => e.Crc).ToList(); rest.Insert(rest.Count(e => e.Crc < dir.Crc), dir); items = rest;
        }
        public bool ListIsSound() { return Names.All(n => By[n].Crc == Crc(n)); }
        public bool ListIsSorted() { var k = items.Where(e => e != dir).Select(e => e.Crc).ToList(); for (int i = 1; i < k.Count; i++) if (k[i] < k[i - 1]) return false; return true; }
        public void Write(string path)
        {
            using (var f = new BinaryWriter(File.Create(path)))
            {
                int at = 12; foreach (var e in order.Concat(new[] { dir })) { e.Off = at; at += e.Packed.Length; }
                f.Write(at); f.Write(new[] { (byte)'P', (byte)'F', (byte)'S', (byte)' ' }); f.Write(ver);
                foreach (var e in order) f.Write(e.Packed); f.Write(dir.Packed);
                f.Write(items.Count); foreach (var e in items) { f.Write(e.Crc); f.Write(e.Off); f.Write(e.Size); }
                f.Write(tail);
            }
        }
        public static string Md5(byte[] b) { using (var m = MD5.Create()) return string.Concat(m.ComputeHash(b).Select(x => x.ToString("x2"))); }
        public static string Md5File(string p) { using (var m = MD5.Create()) using (var f = File.OpenRead(p)) return string.Concat(m.ComputeHash(f).Select(x => x.ToString("x2"))); }
    }

    /// The names inside a .wld file: which materials use which picture, and renaming either.
    class Wld
    {
        static readonly byte[] Key = { 0x95, 0x3A, 0xC5, 0x2A, 0x95, 0x7A, 0x95, 0x6A };
        static readonly Encoding L1 = Encoding.GetEncoding(28591);
        struct Frag { public int Type, Ref, At, End; }
        public byte[] D; List<Frag> frags = new List<Frag>(); int strLen;
        public Wld(byte[] d)
        {
            D = d; int n = BitConverter.ToInt32(d, 8); strLen = BitConverter.ToInt32(d, 20); int p = 28 + strLen;
            for (int i = 0; i < n; i++) { int size = BitConverter.ToInt32(d, p); int r = BitConverter.ToInt32(d, p + 8); frags.Add(new Frag { Type = BitConverter.ToInt32(d, p + 4), Ref = r < 0 ? -r : 0, At = p + 12, End = p + 8 + size }); p += 8 + size; }
        }
        int I(int p, int end) { if (p < 0 || p + 4 > end) throw new IndexOutOfRangeException(); return BitConverter.ToInt32(D, p); }
        string Text(int at, int len) { var b = new byte[len]; int n = 0; for (; n < len; n++) { b[n] = (byte)(D[at + n] ^ Key[n & 7]); if (b[n] == 0) break; } return L1.GetString(b, 0, n); }
        string TableName(int o) { var s = new StringBuilder(); for (; o < strLen; o++) { char c = (char)(D[28 + o] ^ Key[o & 7]); if (c == 0) break; s.Append(c); } return s.ToString(); }

        public void Materials(Dictionary<string, HashSet<int>> into)
        {
            foreach (var m in frags)
            {
                if (m.Type != 0x30) continue;
                try
                {
                    var b5 = frags[I(m.At + 20, m.End) - 1]; var b4 = frags[I(b5.At, b5.End) - 1]; if (b5.Type != 5 || b4.Type != 4) continue;
                    int fl = I(b4.At, b4.End), c = I(b4.At + 4, b4.End), q = b4.At + 8 + ((fl & 4) != 0 ? 4 : 0) + ((fl & 8) != 0 ? 4 : 0);
                    for (int i = 0; i < c; i++)
                    {
                        var b3 = frags[I(q + 4 * i, b4.End) - 1]; if (b3.At + 6 > b3.End) break; int l = Math.Min(BitConverter.ToUInt16(D, b3.At + 4), b3.End - b3.At - 6); string n = Text(b3.At + 6, l).ToLowerInvariant();
                        HashSet<int> set; if (!into.TryGetValue(n, out set)) into[n] = set = new HashSet<int>(); set.Add(I(m.At + 4, m.End) & 0xffff);
                    }
                }
                catch (IndexOutOfRangeException) { } catch (ArgumentOutOfRangeException) { }
            }
        }
        static string Base(string n) { int i = n.LastIndexOf('.'); return i > 0 ? n.Substring(0, i) : n; }
        /// Point materials at renamed picture files. ren: old name without ending -> new one
        public int RenamePictures(Dictionary<string, string> ren)
        {
            int hits = 0;
            foreach (var f in frags)
            {
                if (f.Type != 3) continue; int n = Math.Max(1, BitConverter.ToInt32(D, f.At)), o = f.At + 4;
                for (int i = 0; i < n && o + 2 <= f.End; i++)
                {
                    int l = BitConverter.ToUInt16(D, o); string s = Text(o + 2, Math.Min(l, f.End - o - 2)).ToLowerInvariant(), nn;
                    if (ren.TryGetValue(Base(s), out nn)) { for (int k = 0; k < nn.Length; k++) D[o + 2 + k] = (byte)((byte)nn[k] ^ Key[k & 7]); hits++; }
                    o += 2 + l;
                }
            }
            return hits;
        }
        /// Rename materials, sprites and bitmaps (same length). Returns how many of the names were found.
        public int RenameParts(Dictionary<string, string> ren)
        {
            var seen = new HashSet<int>(); var done = new HashSet<string>();
            foreach (var f in frags)
            {
                if (f.Ref == 0 || (f.Type != 3 && f.Type != 4 && f.Type != 0x30) || !seen.Add(f.Ref)) continue;
                string s = TableName(f.Ref), nn; if (!ren.TryGetValue(s, out nn)) continue;
                for (int k = 0; k < nn.Length; k++) D[28 + f.Ref + k] = (byte)((byte)nn[k] ^ Key[(f.Ref + k) & 7]); done.Add(s);
            }
            return done.Count;
        }
    }
}
