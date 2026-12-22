// Command-line version, for testing only. hdtool.exe <folder> [undo|look] [zones=a,b] [ai=<folder with saved AI pictures>] [noinstall] [offline] [list=<address of a zone list>]
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace CrystalQuestHD
{
    static class Cli
    {
        static int Main(string[] a)
        {
            var stop = new CancellationTokenSource(); Console.CancelKeyPress += (s, x) => { x.Cancel = true; stop.Cancel(); }; string last = "";
            var e = new Engine(a[0]) { Log = Console.WriteLine, Stop = stop.Token, Upscaler = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "upscaler") }; e.Progress = (p, s) => { string t = (int)(p * 20) * 5 + "%"; if (t != last) Console.WriteLine("  " + (last = t) + " " + s); };
            foreach (var x in a.Skip(1)) { if (x.StartsWith("zones=")) e.OnlyZones = new HashSet<string>(x.Substring(6).Split(',')); if (x == "offline") ZoneList.Url = null; if (x.StartsWith("list=")) ZoneList.Url = x.Substring(5); if (x.StartsWith("threads=")) e.Threads = int.Parse(x.Substring(8)); if (x.StartsWith("ai=")) e.AiCache = x.Substring(3); if (x.StartsWith("stopafter=")) stop.CancelAfter(int.Parse(x.Substring(10)) * 1000); }
            try
            {
                Console.WriteLine("zone list {0}: {1} files. {2}", ZoneList.Current().Number, ZoneList.Current().Files.Count, ZoneList.Note); if (a.Contains("undo")) e.Undo(); else if (a.Contains("look")) { var s = e.Look(); Console.WriteLine("ready {0}, done {1}, unknown {2}, missing {3}; 4GB flag {4}, EQ running {5}, free {6:0} GB", s.Ready.Count, s.Done.Count, s.Unknown.Count, s.Missing.Count, e.HasLargeMemory(), e.EqIsRunning(), e.FreeSpace() / 1e9); }
                else e.Run(!a.Contains("noinstall")); Console.WriteLine(e.OffStats()); Console.WriteLine("most memory used: " + (System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 >> 20) + " MB"); return 0;
            }
            catch (OperationCanceledException) { Console.WriteLine("stopped"); return 2; } catch (UserError x) { Console.WriteLine("PROBLEM: " + x.Message); return 1; } catch (AggregateException x) { Console.WriteLine(x.Flatten().InnerExceptions[0]); return 3; } catch (Exception x) { Console.WriteLine(x); return 3; }
        }
    }
}
