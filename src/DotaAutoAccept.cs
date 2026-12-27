// Dota Auto Accept
// Watches Dota 2's console.log (needs the -condebug launch option). When a match is found
// and you haven't accepted yet, it brings Dota to the front and presses Enter, then checks
// the log to confirm the accept went through. No screen reading, no calibration.
//
// Built with the .NET Framework C# compiler (C# 5), see build.ps1.
// Test switches: --log <file>   use this log instead of Dota's
//                --target <name> process to bring forward instead of dota2 (e.g. notepad)
//                --tray          start hidden in the tray (used by "Start with Windows")

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Dota Auto Accept")]
[assembly: System.Reflection.AssemblyProduct("Dota Auto Accept")]
[assembly: System.Reflection.AssemblyVersion("1.1.3.0")]
[assembly: System.Reflection.AssemblyCompany("小象最牛逼")]
[assembly: System.Reflection.AssemblyCopyright("作者 小象最牛逼")]

namespace DotaAutoAccept
{
    // The whole window, drawn by hand: header, gold author box, the accept bar
    // (status + on/off switch, Dota's ACCEPT-bar look) and the bottom row.
    class Canvas : Control
    {
        static readonly Color Bg = Color.FromArgb(13, 14, 15);
        static readonly Color Text1 = Color.FromArgb(236, 236, 232);
        static readonly Color Text2 = Color.FromArgb(140, 143, 140);
        static readonly Color Live = Color.FromArgb(108, 214, 150);
        static readonly Color Warn = Color.FromArgb(230, 160, 70);
        static readonly RectangleF Bar = new RectangleF(20, 130, 380, 84);
        static readonly RectangleF Switch = new RectangleF(342, 144, 40, 22);
        static readonly Rectangle StartupHit = new Rectangle(16, 242, 160, 26);

        readonly Image icon;
        readonly string author;
        readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer { Interval = 33 };
        readonly Font fTitle = new Font("Segoe UI Semibold", 15f);
        readonly Font fCaption = new Font("Segoe UI Semibold", 8.5f);
        readonly Font fStatus = new Font("Segoe UI Semibold", 16f);
        readonly Font fNote = new Font("Segoe UI", 8.5f);
        readonly Font fTime = new Font("Segoe UI", 9f);
        readonly Font fRow = new Font("Segoe UI", 9.5f);
        readonly Font fChip = new Font("Segoe UI", 8.5f);
        readonly Font fGoldS = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
        readonly Font fGoldB = new Font("Microsoft YaHei UI", 20f, FontStyle.Bold);
        readonly Bitmap barOn, barOff;
        float clock, shine = -0.3f, knob, level, textAlpha = 1f;

        // What to show; set by MainForm, then call Invalidate
        public bool On, Found, Calm, StartWithWindows, LogWarn, LogLive;
        public string Status = "", Note = "", Time = "", LogText = "";
        public string Pill = "";        // version / update status by the title
        public bool PillAccent, PillClickable;
        public event EventHandler ToggleClicked, StartupClicked, PillClicked;
        RectangleF pillRect;

        public Canvas(Image icon, string author, bool on)
        {
            this.icon = icon;
            this.author = author;
            On = on;
            knob = on ? 1f : 0f;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            barOn = BarBitmap(true);
            barOff = BarBitmap(false);
            anim.Tick += delegate { Step(); };
        }

        // Runs the shine/glow animation only while the window can be seen
        public void Animate(bool on)
        {
            if (on) anim.Start(); else anim.Stop();
        }

        public void SetStatus(string status, string note)
        {
            if (status != Status) textAlpha = 0f;
            Status = status;
            Note = note;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                anim.Dispose(); barOn.Dispose(); barOff.Dispose();
                foreach (var f in new[] { fTitle, fCaption, fStatus, fNote, fTime, fRow, fChip, fGoldS, fGoldB }) f.Dispose();
            }
            base.Dispose(disposing);
        }

        void Step()
        {
            clock += 0.033f;
            shine += 0.01f; if (shine > 1.6f) shine = -0.3f;
            knob = Approach(knob, On ? 1f : 0f, 0.2f);
            level = Approach(level, Found ? 1f : 0f, Found ? 0.033f / 0.35f : 0.033f / 1.6f);
            textAlpha = Math.Min(1f, textAlpha + 0.11f);
            if (Visible) Invalidate();
        }

        static float Approach(float v, float target, float step)
        {
            return v < target ? Math.Min(target, v + step) : Math.Max(target, v - step);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool pill = PillClickable && pillRect.Contains(e.Location);
            Cursor = pill || Bar.Contains(e.Location) || StartupHit.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (Bar.Contains(e.Location)) { if (ToggleClicked != null) ToggleClicked(this, EventArgs.Empty); }
            else if (StartupHit.Contains(e.Location)) { if (StartupClicked != null) StartupClicked(this, EventArgs.Empty); }
            else if (PillClickable && pillRect.Contains(e.Location)) { if (PillClicked != null) PillClicked(this, EventArgs.Empty); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            // Match found: soft green light behind the bar, pulsing gently; fades out after
            float boost = level * (Found ? 0.78f + 0.22f * (float)Math.Sin(clock * 2 * Math.PI / 0.9) : 1f);
            if (boost > 0.01f)
                using (var p = new GraphicsPath())
                {
                    p.AddEllipse(RectangleF.Inflate(Bar, 70, 46));
                    using (var b = new PathGradientBrush(p))
                    {
                        b.CenterColor = Color.FromArgb((int)(95 * boost), 70, 200, 120);
                        b.SurroundColors = new[] { Color.FromArgb(0, 70, 200, 120) };
                        g.FillPath(b, p);
                    }
                }

            g.DrawImage(icon, 20, 16, 40, 40);
            using (var b = new SolidBrush(Text1)) g.DrawString(Program.AppName, fTitle, b, 68, 20);
            DrawPill(g);
            DrawGold(g, 20, 66, 50);

            // The bar
            float breathe = 0.38f + 0.08f * (float)Math.Sin(clock * 2 * Math.PI / 2.6);
            float edge = !On ? 0f : (Calm && boost < 0.01f ? 0.22f : breathe + (1f - breathe) * boost);
            if (edge > 0) GlowEdge(g, Bar, 3, edge);
            g.DrawImage(On ? barOn : barOff, Bar.X - 2, Bar.Y - 2);
            if (On && boost > 0.01f)
                using (var p = Round(Bar, 3))
                using (var b = new LinearGradientBrush(Bar, Color.FromArgb((int)(70 * boost), 140, 240, 175), Color.FromArgb((int)(35 * boost), 90, 200, 130), 90f))
                    g.FillPath(b, p);

            Spaced(g, On ? "AUTO ACCEPT  ON" : "AUTO ACCEPT  OFF", fCaption, On ? Color.FromArgb(200, 232, 214) : Text2, Bar.X + 20, Bar.Y + 14, 1.8f, 1f);
            string status = On ? Status : "Off", note = On ? Note : "click to turn on";
            float a = On ? textAlpha : 1f;
            Spaced(g, status.ToUpper(), fStatus, Color.White, Bar.X + 20, Bar.Y + 31, 1.6f, a);
            using (var b = new SolidBrush(Color.FromArgb((int)(255 * a), On ? Color.FromArgb(215, 236, 224) : Text2)))
                g.DrawString("(" + note + ")", fNote, b, Bar.X + 19, Bar.Y + 60);
            if (On)
                using (var b = new SolidBrush(Color.FromArgb(185, 215, 198)))
                {
                    var sz = g.MeasureString(Time, fTime);
                    g.DrawString(Time, fTime, b, Switch.X + Switch.Width / 2f - sz.Width / 2f, Bar.Y + 50);
                }
            DrawSwitch(g);

            // Bottom row: Start with Windows, and whether Dota's log is being read
            using (var p = new Pen(Color.FromArgb(36, 38, 40), 1f)) g.DrawLine(p, 20, 234, 400, 234);
            using (var p = new Pen(Color.FromArgb(110, 112, 114), 1.3f)) g.DrawRectangle(p, 20, 249, 13, 13);
            if (StartWithWindows)
                using (var p = new Pen(Live, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(p, new[] { new PointF(23, 255.5f), new PointF(26, 258.5f), new PointF(31, 252f) });
            using (var b = new SolidBrush(Text2)) g.DrawString("Start with Windows", fRow, b, 38, 246);
            var tsz = g.MeasureString(LogText, fChip);
            float tx = 400 - tsz.Width;
            using (var b = new SolidBrush(LogWarn ? Warn : LogLive ? Live : Text2)) g.FillEllipse(b, tx - 9, 247 + tsz.Height / 2f - 3, 6, 6);
            using (var b = new SolidBrush(LogWarn ? Warn : Text2)) g.DrawString(LogText, fChip, b, tx, 247);
        }

        void DrawSwitch(Graphics g)
        {
            using (var p = Round(Switch, Switch.Height / 2f))
            {
                using (var b = new SolidBrush(Mix(Color.FromArgb(48, 50, 52), Color.FromArgb(24, 62, 42), knob))) g.FillPath(b, p);
                using (var pen = new Pen(Mix(Color.FromArgb(120, 122, 125), Color.FromArgb(220, 255, 255, 255), knob), 1.4f)) g.DrawPath(pen, p);
            }
            float k = Switch.Height - 7, kx = Switch.X + 3.5f + (Switch.Width - k - 7) * knob;
            using (var b = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillEllipse(b, kx, Switch.Y + 4.5f, k, k);
            using (var b = new SolidBrush(Mix(Color.FromArgb(175, 176, 178), Color.White, knob))) g.FillEllipse(b, kx, Switch.Y + 3.5f, k, k);
        }

        static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        // Dota's ACCEPT bar: muted teal-green, faint grain, light bevel on top (grey when off)
        static Bitmap BarBitmap(bool on)
        {
            var bmp = new Bitmap((int)Bar.Width + 4, (int)Bar.Height + 4);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new RectangleF(2, 2, Bar.Width, Bar.Height);
                using (var p = Round(r, 3))
                {
                    using (var b = new LinearGradientBrush(r, on ? Color.FromArgb(73, 118, 96) : Color.FromArgb(52, 54, 56), on ? Color.FromArgb(49, 79, 66) : Color.FromArgb(36, 37, 39), 90f))
                        g.FillPath(b, p);
                    using (var b = new LinearGradientBrush(r, Color.Black, Color.Black, 0f))
                    {
                        var bl = new ColorBlend(3);
                        bl.Colors = new[] { Color.FromArgb(55, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(55, 0, 0, 0) };
                        bl.Positions = new[] { 0f, 0.5f, 1f };
                        b.InterpolationColors = bl;
                        g.FillPath(b, p);
                    }
                    g.SetClip(p);
                    var rnd = new Random(7);
                    using (var lb = new SolidBrush(Color.FromArgb(9, 255, 255, 255)))
                    using (var db = new SolidBrush(Color.FromArgb(16, 0, 0, 0)))
                        for (int i = 0; i < (int)(r.Width * r.Height / 80); i++)
                        {
                            float s = 0.6f + (float)rnd.NextDouble() * 1.6f;
                            g.FillEllipse(rnd.Next(2) == 0 ? lb : db, r.X + (float)rnd.NextDouble() * r.Width, r.Y + (float)rnd.NextDouble() * r.Height, s, s);
                        }
                    using (var hi = new Pen(on ? Color.FromArgb(150, 140, 205, 170) : Color.FromArgb(60, 255, 255, 255), 1.2f)) g.DrawLine(hi, r.X + 3, r.Y + 1.2f, r.Right - 3, r.Y + 1.2f);
                    using (var lo = new Pen(Color.FromArgb(110, 10, 22, 16), 1.2f)) g.DrawLine(lo, r.X + 3, r.Bottom - 1.2f, r.Right - 3, r.Bottom - 1.2f);
                    g.ResetClip();
                    using (var pen = new Pen(on ? Color.FromArgb(104, 160, 132) : Color.FromArgb(78, 80, 83), 1.3f)) g.DrawPath(pen, p);
                }
            }
            return bmp;
        }

        // Soft green glow around a rounded rect (strength 0..1)
        static void GlowEdge(Graphics g, RectangleF r, float rad, float strength)
        {
            for (int i = 12; i >= 1; i--)
                using (var p = Round(RectangleF.Inflate(r, i, i), rad + i))
                using (var pen = new Pen(Color.FromArgb((int)(strength * (13 - i) * 4.2f), 80, 220, 140), 2f))
                    g.DrawPath(pen, p);
        }

        // Letter-spaced text with a soft shadow; returns the x after the last letter
        static float Spaced(Graphics g, string s, Font f, Color col, float x, float y, float track, float alpha)
        {
            using (var fmt = new StringFormat(StringFormat.GenericTypographic))
            using (var b = new SolidBrush(Color.FromArgb((int)(col.A * alpha), col)))
            using (var sh = new SolidBrush(Color.FromArgb((int)(120 * alpha), 0, 0, 0)))
            {
                fmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                foreach (char ch in s)
                {
                    string t = ch.ToString();
                    g.DrawString(t, f, sh, x + 0.8f, y + 1f, fmt);
                    g.DrawString(t, f, b, x, y, fmt);
                    x += g.MeasureString(t, f, PointF.Empty, fmt).Width + track;
                }
            }
            return x;
        }

        // Gold author box: sized to the text, glowing gold letters with a moving shine
        // Small pill at the right of the title row: dim grey, or gold-outlined for an update
        void DrawPill(Graphics g)
        {
            if (Pill == "") return;
            var sz = g.MeasureString(Pill, fChip);
            pillRect = new RectangleF(400 - sz.Width - 14, 26, sz.Width + 14, 21);
            Color gold = Color.FromArgb(232, 184, 72);
            using (var p = Round(pillRect, 10.5f))
            {
                using (var b = new SolidBrush(PillAccent ? Color.FromArgb(40, 32, 12) : Color.FromArgb(24, 25, 27))) g.FillPath(b, p);
                using (var pen = new Pen(PillAccent ? Color.FromArgb(170, gold) : Color.FromArgb(52, 54, 56), 1f)) g.DrawPath(pen, p);
            }
            using (var b = new SolidBrush(PillAccent ? gold : Color.FromArgb(105, 108, 106))) g.DrawString(Pill, fChip, b, pillRect.X + 7, pillRect.Y + 2.5f);
        }

        void DrawGold(Graphics g, float x, float y, float h)
        {
            const string label = "作者  ·  ";
            using (var fmt = new StringFormat(StringFormat.GenericTypographic))
            {
                SizeF ls = g.MeasureString(label, fGoldS, PointF.Empty, fmt), bs = g.MeasureString(author, fGoldB, PointF.Empty, fmt);
                var box = new RectangleF(x + 1.5f, y + 1.5f, 18 + ls.Width + bs.Width + 22 - 3, h - 3);
                Color goldHi = Color.FromArgb(255, 236, 150), gold = Color.FromArgb(245, 190, 60), goldLo = Color.FromArgb(160, 105, 20);
                using (var plate = Round(box, 10))
                {
                    using (var bg = new LinearGradientBrush(box, Color.FromArgb(48, 32, 10), Color.FromArgb(20, 14, 6), 90f)) g.FillPath(bg, plate);
                    using (var fr = new LinearGradientBrush(box, goldHi, goldLo, 45f)) using (var pen = new Pen(fr, 2f)) g.DrawPath(pen, plate);
                }
                float em = g.DpiY / 72f;
                using (var tp = new GraphicsPath())
                {
                    tp.AddString(label, fGoldS.FontFamily, (int)FontStyle.Bold, fGoldS.SizeInPoints * em, new PointF(x + 18, y + (h - ls.Height) / 2f + 2), fmt);
                    tp.AddString(author, fGoldB.FontFamily, (int)FontStyle.Bold, fGoldB.SizeInPoints * em, new PointF(x + 18 + ls.Width, y + (h - bs.Height) / 2f), fmt);
                    for (int i = 6; i >= 1; i--)
                        using (var gp = new Pen(Color.FromArgb(18 + (6 - i) * 6, 255, 190, 40), i * 2.2f) { LineJoin = LineJoin.Round }) g.DrawPath(gp, tp);
                    var tb = tp.GetBounds();
                    using (var fill = new LinearGradientBrush(new RectangleF(tb.X - 1, tb.Y - 1, tb.Width + 2, tb.Height + 2), gold, gold, 20f))
                    {
                        var blend = new ColorBlend(5);
                        float s = Math.Max(0.02f, Math.Min(0.98f, shine));
                        float a = Math.Max(0.01f, s - 0.12f), b = Math.Min(0.99f, s + 0.12f);
                        if (a >= s) a = s - 0.005f;
                        if (b <= s) b = s + 0.005f;
                        blend.Positions = new[] { 0f, a, s, b, 1f };
                        blend.Colors = new[] { goldHi, gold, (shine > -0.05f && shine < 1.05f) ? Color.White : gold, gold, goldLo };
                        fill.InterpolationColors = blend;
                        g.FillPath(fill, tp);
                    }
                    using (var edge = new Pen(Color.FromArgb(200, 110, 70, 10), 1f)) g.DrawPath(edge, tp);
                }
            }
        }

        static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    static class Program
    {
        public const string AppName = "Dota Auto Accept";
        public const string Author = "小象最牛逼"; // 小象最牛逼
        static Mutex mutex;

        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            mutex = new Mutex(true, "DotaAutoAccept.SingleInstance", out created);
            if (!created && Array.IndexOf(args, "--updated") >= 0)
            {
                // Just updated: wait for the old copy to quit.
                try { created = mutex.WaitOne(10000); } catch (AbandonedMutexException) { created = true; }
            }
            if (!created)
            {
                // Already running: ask that copy to show its window.
                try { EventWaitHandle.OpenExisting("DotaAutoAccept.Show").Set(); } catch { }
                return;
            }

            string logOverride = null, target = "dota2";
            bool tray = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--log" && i + 1 < args.Length) logOverride = args[++i];
                else if (args[i] == "--target" && i + 1 < args.Length) target = args[++i];
                else if (args[i] == "--tray") tray = true;
            }

            try { File.Delete(Application.ExecutablePath + ".old"); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(logOverride, target, tray));
            GC.KeepAlive(mutex);
        }
    }

    // ---------------------------------------------------------------- settings
    class Settings
    {
        public bool Enabled = true;
        public bool FirstCloseHintShown = false;

        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DotaAutoAccept"); } }
        static string FilePath { get { return Path.Combine(Dir, "settings.ini"); } }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    bool b = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
                    if (k == "Enabled") s.Enabled = b;
                    else if (k == "FirstCloseHintShown") s.FirstCloseHintShown = b;
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(FilePath,
                    "Enabled=" + (Enabled ? "1" : "0") + "\r\n" +
                    "FirstCloseHintShown=" + (FirstCloseHintShown ? "1" : "0") + "\r\n");
            }
            catch { }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool StartWithWindows
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(Program.AppName) != null;
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue(Program.AppName, "\"" + Application.ExecutablePath + "\" --tray");
                    else k.DeleteValue(Program.AppName, false);
                }
            }
        }
    }

    // ---------------------------------------------------------------- finding Dota's log
    static class DotaPaths
    {
        public static string FindConsoleLog()
        {
            foreach (var lib in SteamLibraries())
            {
                string p = Path.Combine(lib, @"steamapps\common\dota 2 beta\game\dota\console.log");
                string dir = Path.GetDirectoryName(p);
                if (Directory.Exists(dir)) return p;
            }
            return null;
        }

        static IEnumerable<string> SteamLibraries()
        {
            var list = new List<string>();
            string steam = null;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                    if (k != null) steam = k.GetValue("SteamPath") as string;
            }
            catch { }
            if (string.IsNullOrEmpty(steam)) steam = @"C:\Program Files (x86)\Steam";
            steam = steam.Replace('/', '\\');
            list.Add(steam);
            try
            {
                string vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    {
                        string lib = m.Groups[1].Value.Replace("\\\\", "\\");
                        if (!list.Exists(x => x.Equals(lib, StringComparison.OrdinalIgnoreCase))) list.Add(lib);
                    }
            }
            catch { }
            return list;
        }
    }

    // ---------------------------------------------------------------- reading new log lines
    class LogTail
    {
        public readonly string Path;
        long pos = -1;
        string partial = "";

        public LogTail(string path) { Path = path; }

        // Returns lines written since the last call. The first call skips what is already there.
        public List<string> ReadNew()
        {
            var lines = new List<string>();
            if (Path == null) return lines;
            try
            {
                var info = new FileInfo(Path);
                if (!info.Exists || info.Length == pos) return lines;
                using (var fs = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long len = fs.Length;
                    if (pos < 0) { pos = len; return lines; }
                    if (len < pos) { pos = 0; partial = ""; }   // Dota restarted and started a new log
                    if (len == pos) return lines;
                    fs.Seek(pos, SeekOrigin.Begin);
                    var buf = new byte[len - pos];
                    int read = 0;
                    while (read < buf.Length)
                    {
                        int n = fs.Read(buf, read, buf.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    pos += read;
                    string text = partial + Encoding.UTF8.GetString(buf, 0, read);
                    string[] parts = text.Split('\n');
                    for (int i = 0; i < parts.Length - 1; i++) lines.Add(parts[i].TrimEnd('\r'));
                    partial = parts[parts.Length - 1];
                }
            }
            catch { }
            return lines;
        }
    }

    // ---------------------------------------------------------------- bringing Dota forward + Enter
    static class Win
    {
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
        [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] public static extern bool FlashWindow(IntPtr h, bool invert);

        const int SW_RESTORE = 9;
        const byte VK_MENU = 0x12, VK_RETURN = 0x0D, SC_RETURN = 0x1C;
        const uint KEYUP = 0x0002;

        public static IntPtr FindWindow(string processName)
        {
            foreach (var p in Process.GetProcessesByName(processName))
            {
                try { if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle; }
                catch { }
            }
            return IntPtr.Zero;
        }

        // Windows normally stops background apps from taking focus; these are the usual ways round it.
        public static bool BringToFront(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            if (IsIconic(h)) ShowWindow(h, SW_RESTORE);
            if (GetForegroundWindow() == h) return true;

            // A synthetic Alt tap lets this process set the foreground window.
            keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
            keybd_event(VK_MENU, 0, KEYUP, UIntPtr.Zero);

            uint fgThread = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
            uint me = GetCurrentThreadId();
            bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
            BringWindowToTop(h);
            SetForegroundWindow(h);
            if (attached) AttachThreadInput(me, fgThread, false);

            for (int i = 0; i < 10 && GetForegroundWindow() != h; i++) Thread.Sleep(30);
            return GetForegroundWindow() == h;
        }

        public static void PressEnter()
        {
            keybd_event(VK_RETURN, SC_RETURN, 0, UIntPtr.Zero);
            Thread.Sleep(40);
            keybd_event(VK_RETURN, SC_RETURN, KEYUP, UIntPtr.Zero);
        }
    }

    // ---------------------------------------------------------------- window
    // ---------------------------------------------------------------- updates from GitHub releases
    static class Updater
    {
        const string Api = "https://api.github.com/repos/Sqiangqi/dota-autoaccept/releases/latest";

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            var wc = new WebClient();
            wc.Headers[HttpRequestHeader.UserAgent] = "DotaAutoAccept";
            return wc;
        }

        public static string Version
        {
            get { var v = typeof(Updater).Assembly.GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }

        // The latest release's version and exe link if it is newer than this copy, else null.
        // Throws if GitHub can't be reached.
        public static string[] Newer()
        {
            string json;
            using (var wc = Client()) json = wc.DownloadString(Api);
            var tag = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?([0-9.]+)\"");
            var url = Regex.Match(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+/DotaAutoAccept\\.exe)\"");
            if (!tag.Success || !url.Success) throw new InvalidDataException();
            if (new System.Version(tag.Groups[1].Value) <= new System.Version(Version)) return null;
            return new[] { tag.Groups[1].Value, url.Groups[1].Value };
        }

        // Downloads the new exe, swaps it in and starts it. The caller then quits.
        public static void Install(string url)
        {
            string exe = Application.ExecutablePath, fresh = exe + ".new", old = exe + ".old";
            using (var wc = Client()) wc.DownloadFile(url, fresh);
            var head = new byte[2];
            using (var fs = File.OpenRead(fresh)) fs.Read(head, 0, 2);
            if (head[0] != 'M' || head[1] != 'Z') { File.Delete(fresh); throw new InvalidDataException(); }
            if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);    // a running exe can be renamed, not overwritten
            try { File.Move(fresh, exe); }
            catch { File.Move(old, exe); throw; }
            Process.Start(exe, "--updated");
        }
    }

    class MainForm : Form
    {
        static readonly Color Bg = Color.FromArgb(13, 14, 15);

        const int FirstPressDelayMs = 350;
        const int RetryEveryMs = 1500;
        const int MaxPresses = 6;

        readonly Settings settings = Settings.Load();
        readonly string targetProcess;
        readonly LogTail tail;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly NotifyIcon trayIcon = new NotifyIcon();
        readonly EventWaitHandle showSignal;
        bool startHidden, quitting;

        // match state
        bool waitingForAccept;      // accept window is open and we haven't accepted yet
        bool acceptedThisLobby;
        DateTime foundAt, lastPress;
        int presses;
        string updateVersion, updateUrl;
        DateTime lastHealthCheck = DateTime.MinValue;

        Canvas view;
        const string StStarted = "Started", StQueuing = "Queuing", StFound = "Match found",
                     StAccepted = "Accepted", StInGame = "In game", StEnded = "Game ended";
        string stage = "";
        DateTime stageAt;

        public MainForm(string logOverride, string target, bool tray)
        {
            targetProcess = target;
            startHidden = tray;
            tail = new LogTail(logOverride ?? DotaPaths.FindConsoleLog());

            Text = Program.AppName;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor = Bg;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(420, 278);
            BuildUi();

            trayIcon.Icon = Icon;
            trayIcon.Text = Program.AppName;
            trayIcon.Visible = true;
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open", null, delegate { ShowFromTray(); });
            menu.Items.Add("Turn on / off", null, delegate { SetEnabled(!settings.Enabled); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quit", null, delegate { Quit(); });
            trayIcon.ContextMenuStrip = menu;
            trayIcon.DoubleClick += delegate { ShowFromTray(); };
            trayIcon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowFromTray(); };

            showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "DotaAutoAccept.Show");
            var t = new Thread(() =>
            {
                while (true)
                {
                    showSignal.WaitOne();
                    try { BeginInvoke((MethodInvoker)ShowFromTray); } catch { return; }
                }
            });
            t.IsBackground = true;
            t.Start();

            timer.Interval = 3000;
            timer.Tick += delegate { Tick(); };
            timer.Start();
            tail.ReadNew(); // skip old lines
            SetStage(StStarted, "waiting for Dota 2");
            RefreshUi();
        }

        protected override void SetVisibleCore(bool value)
        {
            if (startHidden) { startHidden = false; if (!IsHandleCreated) CreateHandle(); value = false; }
            base.SetVisibleCore(value);
        }

        void BuildUi()
        {
            view = new Canvas(Icon.ToBitmap(), Program.Author, settings.Enabled) { Dock = DockStyle.Fill, StartWithWindows = Settings.StartWithWindows };
            view.ToggleClicked += delegate { SetEnabled(!settings.Enabled); };
            view.PillClicked += delegate { InstallUpdate(); };
            view.StartupClicked += delegate
            {
                try { Settings.StartWithWindows = !Settings.StartWithWindows; } catch { }
                view.StartWithWindows = Settings.StartWithWindows;
            };
            Controls.Add(view);
        }

        void SetEnabled(bool on)
        {
            settings.Enabled = on;
            settings.Save();
            if (!on) waitingForAccept = false;
            RefreshUi();
        }

        // Current status in the bar, e.g. "Queuing (watching Dota's log)"
        void SetStage(string stage, string note)
        {
            if (stage != this.stage) stageAt = DateTime.Now;
            this.stage = stage;
            view.SetStatus(stage, note);
            view.Time = stageAt.ToString("HH:mm");
        }

        void RefreshUi()
        {
            bool dotaRunning = Win.FindWindow(targetProcess) != IntPtr.Zero;
            if (!dotaRunning && stage != StStarted) SetStage(StStarted, "waiting for Dota 2");
            else if (dotaRunning && stage == StStarted) SetStage(StQueuing, "watching Dota's log");

            view.On = settings.Enabled;
            view.Found = settings.Enabled && waitingForAccept;
            view.Calm = stage == StStarted || stage == StInGame;
            trayIcon.Text = Program.AppName + (settings.Enabled ? " (on)" : " (off)");

            view.LogWarn = tail.Path == null || NeedsCondebugWarning();
            view.LogLive = !view.LogWarn && File.Exists(tail.Path);
            view.LogText = tail.Path == null ? "Dota 2 not found"
                         : view.LogWarn ? "Add -condebug to Dota's launch options"
                         : view.LogLive ? "Reading Dota log" : "Waiting for Dota's log";
        }

        // Dota has been open a while but the log hasn't been touched since it started.
        bool NeedsCondebugWarning()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(targetProcess))
                {
                    DateTime started = p.StartTime;
                    if ((DateTime.Now - started).TotalSeconds < 90) return false;
                    return !File.Exists(tail.Path) || File.GetLastWriteTime(tail.Path) < started;
                }
            }
            catch { }
            return false;
        }

        void Tick()
        {
            foreach (var line in tail.ReadNew()) HandleLine(line);

            if (waitingForAccept && settings.Enabled)
            {
                var now = DateTime.Now;
                bool due = presses == 0 ? (now - foundAt).TotalMilliseconds >= FirstPressDelayMs
                                        : (now - lastPress).TotalMilliseconds >= RetryEveryMs;
                if (due)
                {
                    if (presses >= MaxPresses)
                    {
                        waitingForAccept = false;
                        SetStage(StFound, "click Accept yourself");
                        Notify("Couldn't accept", "Please click Accept in Dota yourself.");
                    }
                    else
                    {
                        Press();
                    }
                    RefreshUi();
                }
            }

            if ((DateTime.Now - lastHealthCheck).TotalSeconds >= 3)
            {
                lastHealthCheck = DateTime.Now;
                RefreshUi();
            }
            // Every 3 s is plenty; while a match waits for accept, check often so pressing stops
            // as soon as the log confirms the accept.
            timer.Interval = waitingForAccept ? 250 : 3000;
        }

        void HandleLine(string line)
        {
            if (line.Contains("CGCSOCacheSubscribedJob(owner=<Lobby:") ||
                line.Contains("CGCSOCacheUnsubscribedJob(owner=<Lobby:"))
            {
                // A new match lobby, or the last one fell apart: start fresh.
                if (line.Contains("Unsubscribed"))
                {
                    if (stage == StInGame) SetStage(StEnded, "ready for the next queue");
                    else if (stage == StFound || stage == StAccepted) SetStage(StQueuing, "match cancelled");
                }
                waitingForAccept = false;
                acceptedThisLobby = false;
                RefreshUi();
            }
            else if (line.Contains("k_EMsgGCReadyUpStatus"))
            {
                if (!acceptedThisLobby && !waitingForAccept && settings.Enabled)
                {
                    waitingForAccept = true;
                    foundAt = DateTime.Now;
                    presses = 0;
                    SetStage(StFound, "accepting…");
                    RefreshUi();
                }
            }
            else if (line.Contains("k_EMsgGCReadyUp)") && line.Contains("Send msg"))
            {
                if (!acceptedThisLobby)
                {
                    SetStage(StAccepted, waitingForAccept ? "pressed Enter" : "by you");
                    if (waitingForAccept) Notify("Match accepted", "Good luck, have fun.");
                }
                acceptedThisLobby = true;
                waitingForAccept = false;
                RefreshUi();
            }
            else if (line.Contains("LOBBY STATE RUN"))
            {
                waitingForAccept = false;
                SetStage(StInGame, "paused until it ends");
                RefreshUi();
            }
        }

        void Press()
        {
            presses++;
            lastPress = DateTime.Now;
            IntPtr h = Win.FindWindow(targetProcess);
            if (h == IntPtr.Zero) return;
            if (!Win.BringToFront(h))
            {
                Win.FlashWindow(h, true);
                return;
            }
            Win.PressEnter();
        }

        // Checks GitHub once, when the app opens; the result shows in the pill by the title
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetPill("v" + Updater.Version + "  \u00B7  checking\u2026", false, false);
            var t = new Thread(() =>
            {
                string[] found = null;
                bool failed = false;
                try { found = Updater.Newer(); } catch { failed = true; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (failed) SetPill("v" + Updater.Version + "  \u00B7  couldn't check", false, false);
                        else if (found == null) SetPill("v" + Updater.Version + "  \u2713", false, false);
                        else
                        {
                            updateVersion = found[0];
                            updateUrl = found[1];
                            SetPill("Update to v" + updateVersion, true, true);
                        }
                    });
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void SetPill(string text, bool accent, bool clickable)
        {
            view.Pill = text;
            view.PillAccent = accent;
            view.PillClickable = clickable;
            view.Invalidate();
        }

        // Pill clicked: download the new exe, swap it in, restart
        void InstallUpdate()
        {
            SetPill("Updating to v" + updateVersion + "\u2026", true, false);
            string url = updateUrl;
            var t = new Thread(() =>
            {
                bool ok = true;
                try { Updater.Install(url); } catch { ok = false; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (ok) Quit();
                        else SetPill("Update failed \u00B7 retry", true, true);
                    });
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            SyncAnimation();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            SyncAnimation();
        }

        void SyncAnimation()
        {
            if (view != null) view.Animate(Visible && WindowState != FormWindowState.Minimized);
        }

        void Notify(string title, string text)
        {
            if (Visible && WindowState != FormWindowState.Minimized) return;
            trayIcon.ShowBalloonTip(3000, title, text, ToolTipIcon.None);
        }

        void ShowFromTray()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        void Quit()
        {
            quitting = true;
            trayIcon.Visible = false;
            Application.Exit();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!quitting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                if (!settings.FirstCloseHintShown)
                {
                    trayIcon.ShowBalloonTip(4000, Program.AppName,
                        "Still running here. Right-click the icon to quit.", ToolTipIcon.None);
                    settings.FirstCloseHintShown = true;
                    settings.Save();
                }
                return;
            }
            trayIcon.Visible = false;
            base.OnFormClosing(e);
        }
    }
}
