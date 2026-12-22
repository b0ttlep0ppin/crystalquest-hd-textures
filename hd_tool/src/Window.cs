// The window players see.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Crystal Quest HD Textures")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace CrystalQuestHD
{
    class MainWindow : Form
    {
        readonly TextBox folder = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right, ReadOnly = true }, log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = SystemColors.Window };
        readonly Button browse = new Button { Text = "Browse...", AutoSize = true }, start = new Button { Text = "Make my textures HD", AutoSize = true, Enabled = false, Padding = new Padding(8, 4, 8, 4) }, undo = new Button { Text = "Put my old textures back", AutoSize = true, Enabled = false, Padding = new Padding(8, 4, 8, 4) };
        readonly Label status = new Label { AutoSize = true, Margin = new Padding(3, 6, 3, 6) }, step = new Label { AutoSize = true, Text = " " }; readonly ProgressBar bar = new ProgressBar { Dock = DockStyle.Fill, Maximum = 1000 };
        CancellationTokenSource stop; bool busy; Engine engine; int looks;

        MainWindow()
        {
            Text = "Crystal Quest HD Textures"; Font = new Font("Segoe UI", 9.75f); AutoScaleMode = AutoScaleMode.None; float z; using (var g = CreateGraphics()) z = g.DpiX / 96; ClientSize = new Size((int)(620 * z), (int)(500 * z)); MinimumSize = new Size((int)(480 * z), (int)(420 * z)); StartPosition = FormStartPosition.CenterScreen; try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            var about = new Label { AutoSize = true, Margin = new Padding(3, 0, 3, 10), Text = "This sharpens the zone textures in your own EverQuest folder, using AI on your graphics card. Nothing is uploaded, and your original files are kept so you can go back.\n\nWhen new zones open on Crystal Quest, run this again. It does only the zones you don't have yet.\n\nExpect about ten minutes on a fast graphics card, and longer on slower ones. You can stop at any time and carry on later." };
            var row = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) }; row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); row.Controls.Add(new Label { Text = "EverQuest folder:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0); row.Controls.Add(folder, 1, 0); row.Controls.Add(browse, 2, 0);
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 8) }; buttons.Controls.Add(start); buttons.Controls.Add(undo);
            var all = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding(12) }; all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); foreach (Control c in new Control[] { about, row, status, buttons, step, bar, log }) { all.RowStyles.Add(c == log ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize)); all.Controls.Add(c); }
            Controls.Add(all); Action wrap = () => { about.MaximumSize = status.MaximumSize = step.MaximumSize = new Size(Math.Max(200, all.ClientSize.Width - all.Padding.Horizontal - 8), 0); }; all.SizeChanged += (s, e) => wrap(); wrap(); browse.Click += (s, e) => { using (var d = new FolderBrowserDialog { Description = "Choose your EverQuest folder (the one with eqgame.exe in it)", ShowNewFolderButton = false, SelectedPath = folder.Text }) if (d.ShowDialog(this) == DialogResult.OK) Pick(d.SelectedPath); };
            start.Click += (s, e) => { if (busy) { if (stop != null) { stop.Cancel(); start.Enabled = false; step.Text = "Stopping..."; } } else Begin(false); }; undo.Click += (s, e) => { if (MessageBox.Show(this, "Put your original zone files back?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Begin(true); };
            FormClosing += (s, e) => { if (!busy) return; e.Cancel = true; if (MessageBox.Show(this, "It's still working. Stop now? You can carry on later from where it stopped.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes && stop != null) { closeAfter = true; stop.Cancel(); } };
            Shown += (s, e) => { string at = AppDomain.CurrentDomain.BaseDirectory; for (int i = 0; i < 3 && at != null; i++, at = Path.GetDirectoryName(at.TrimEnd('\\'))) if (Engine.IsEqFolder(at)) { Pick(at); return; } status.Text = "Choose your EverQuest folder to begin."; };
        }
        bool closeAfter;
        void Say(string s) { BeginInvoke((Action)(() => log.AppendText(s + "\r\n"))); }
        void Pick(string p)
        {
            folder.Text = p; start.Enabled = undo.Enabled = false; int mine = ++looks; if (!Engine.IsEqFolder(p)) { status.Text = "There's no eqgame.exe in that folder. Choose your EverQuest folder."; engine = null; return; }
            status.Text = "Checking your zone files..."; engine = new Engine(p) { Upscaler = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "upscaler") }; var e = engine;
            Task.Run(() => { try { var s = e.Look(); bool big = e.HasLargeMemory(), can = e.CanUndo(); string t = s.Ready.Count > 0 ? Engine.Files(s.Ready.Count, "is", "are") + " ready to upscale." : s.Done.Count > 0 ? "Your textures are already HD." : "None of the zone files here are the standard version, so there's nothing this can upscale."; if (s.Ready.Count > 0 && s.Done.Count > 0) t += " " + Engine.Files(s.Done.Count, "is", "are") + " already HD."; if (s.Ready.Count > 0 && s.Unknown.Count > 0) t += " " + s.Unknown.Count + " will be left alone (not the standard version)."; if (!big) t += "\nYour eqgame.exe needs the 4GB patch first. Without it, EverQuest can run out of memory and crash with HD textures. See \"Recommended Client Fixes\" on crystalquesteq.net."; if (ZoneList.Note != "") t += "\n" + ZoneList.Note; BeginInvoke((Action)(() => { if (mine != looks) return; status.Text = t; start.Enabled = s.Ready.Count > 0 && big; undo.Enabled = can; })); } catch (Exception x) { BeginInvoke((Action)(() => { if (mine == looks) status.Text = "Couldn't read that folder: " + x.Message; })); } });
        }
        void Begin(bool back)
        {
            busy = true; stop = new CancellationTokenSource(); browse.Enabled = undo.Enabled = false; start.Text = "Stop"; start.Enabled = !back; log.Clear(); var e = new Engine(folder.Text) { Upscaler = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "upscaler"), Stop = stop.Token, Log = Say, Progress = (p, s) => BeginInvoke((Action)(() => { if (stop != null && stop.IsCancellationRequested) return; bar.Value = (int)(Math.Max(0, Math.Min(1, p)) * 1000); step.Text = s; })) };
            Task.Run(() =>
            {
                string end; try { if (back) e.Undo(); else e.Run(true); end = back ? "Your old textures are back." : "Done. Start EverQuest and have a look."; }
                catch (Exception x) { var y = x is AggregateException ? ((AggregateException)x).Flatten().InnerExceptions.First() : x; if (stop.IsCancellationRequested) end = "Stopped. Your EverQuest files weren't changed. Start again to carry on."; else { end = "It couldn't finish."; Say(y is UnauthorizedAccessException ? "Windows won't let this program change files in that folder. Try right-clicking the program and choosing \"Run as administrator\"." : y.Message); } }
                BeginInvoke((Action)(() => { busy = false; stop = null; bar.Value = 0; step.Text = end; start.Text = "Make my textures HD"; browse.Enabled = true; if (closeAfter) Close(); else Pick(folder.Text); }));
            });
        }
        [STAThread] static void Main() { Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.Run(new MainWindow()); }
    }
}
