// Dota Auto Accept
// Watches Dota 2's console.log (needs the -condebug launch option). When a match is found
// and you haven't accepted yet, it brings Dota to the front and presses Enter, then checks
// the log to confirm the accept went through. No calibration.
// With "Skip Perfect" on, it first reads the popup (see PopupReader.cs) and clicks Queue Again
// instead when Dota Plus rates the Skill Balance "Perfect". Otherwise it never reads the screen.
//
// Built with the .NET Framework C# compiler (C# 5), see build.ps1.
// Test switches: --log <file>   use this log instead of Dota's
//                --target <name> process to bring forward instead of dota2 (e.g. notepad)
//                --tray          start hidden in the tray (used by "Start with Windows")
//                --updated       wait for the old version to quit (used after an update)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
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
[assembly: System.Reflection.AssemblyVersion("1.2.0.1")]
[assembly: System.Reflection.AssemblyInformationalVersion(DotaAutoAccept.Program.Version)]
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
        static readonly Rectangle StartupHit = new Rectangle(16, 268, 160, 24);
        static readonly Rectangle SkipHit = new Rectangle(16, 244, 230, 24);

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
        public bool On, SkipPerfect, Found, Calm, StartWithWindows, LogWarn, LogLive;
        public string Status = "", Note = "", Time = "", LogText = "";
        public string Pill = "";        // version / update status by the title
        public bool PillAccent, PillClickable;
        public event EventHandler ToggleClicked, SkipClicked, StartupClicked, PillClicked;
        RectangleF pillRect;

        public Canvas(Image icon, string author, bool on, bool skipPerfect)
        {
            this.icon = icon;
            this.author = author;
            On = on;
            knob = on ? 1f : 0f;
            SkipPerfect = skipPerfect;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            barOn = BarBitmap(true);
            barOff = BarBitmap(false);
            anim.Tick += delegate { Step(); };
        }

        // The shine/glow animation runs while the window is active and Dota is open. Otherwise it only
        // runs for a moment after a change, so fades finish; hidden or minimised, not at all.
        bool seen, active;
        DateTime runUntil;
        string shown = "";

        public void Animate(bool seen, bool active)
        {
            if (seen == this.seen && active == this.active) return;
            this.seen = seen;
            this.active = active;
            Run();
        }

        // Call after setting what to show
        public void Changed()
        {
            string now = string.Join("|", On, SkipPerfect, Found, Calm, StartWithWindows, LogWarn, LogLive, Status, Note, Time, LogText, Pill, PillAccent);
            if (now == shown) return;
            shown = now;
            Run();
        }

        void Run()
        {
            runUntil = DateTime.Now.AddSeconds(2);
            if (seen) anim.Start(); else anim.Stop();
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
            shine += 0.01f; if (shine > 1.6f || !active) shine = -0.3f;    // no shine left standing on the letters
            knob = Approach(knob, On ? 1f : 0f, 0.2f);
            level = Approach(level, Found ? 1f : 0f, Found ? 0.033f / 0.35f : 0.033f / 1.6f);
            textAlpha = Math.Min(1f, textAlpha + 0.11f);
            if (!active && DateTime.Now >= runUntil && knob == (On ? 1f : 0f) && level == (Found ? 1f : 0f) && textAlpha == 1f)
                anim.Stop();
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
            Cursor = pill || Bar.Contains(e.Location) || SkipHit.Contains(e.Location) || StartupHit.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (Bar.Contains(e.Location)) { if (ToggleClicked != null) ToggleClicked(this, EventArgs.Empty); }
            else if (SkipHit.Contains(e.Location)) { if (SkipClicked != null) SkipClicked(this, EventArgs.Empty); }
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

            // Bottom: the two checkboxes, and whether Dota's log is being read
            using (var p = new Pen(Color.FromArgb(36, 38, 40), 1f)) g.DrawLine(p, 20, 234, 400, 234);
            float next = DrawCheck(g, 249, SkipPerfect, "Skip Perfect");
            using (var b = new SolidBrush(Color.FromArgb(100, 103, 101))) g.DrawString("Needs Dota Plus", fChip, b, next + 5, 247);
            DrawCheck(g, 273, StartWithWindows, "Start with Windows");
            var tsz = g.MeasureString(LogText, fChip);
            float tx = 400 - tsz.Width;
            using (var b = new SolidBrush(LogWarn ? Warn : LogLive ? Live : Text2)) g.FillEllipse(b, tx - 9, 271 + tsz.Height / 2f - 3, 6, 6);
            using (var b = new SolidBrush(LogWarn ? Warn : Text2)) g.DrawString(LogText, fChip, b, tx, 271);
        }

        // A checkbox with its label; returns the x after the label
        float DrawCheck(Graphics g, float y, bool on, string label)
        {
            using (var p = new Pen(Color.FromArgb(110, 112, 114), 1.3f)) g.DrawRectangle(p, 20, y, 13, 13);
            if (on)
                using (var p = new Pen(Live, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(p, new[] { new PointF(23, y + 6.5f), new PointF(26, y + 9.5f), new PointF(31, y + 3f) });
            using (var b = new SolidBrush(Text2)) g.DrawString(label, fRow, b, 38, y - 3);
            return 38 + g.MeasureString(label, fRow).Width;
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
        public const string Version = "1.2a.1";     // the release's tag, without the v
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
        public bool SkipPerfect = false;
        public bool FirstCloseHintShown = false;

        public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DotaAutoAccept"); } }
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
                    else if (k == "SkipPerfect") s.SkipPerfect = b;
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
                    "SkipPerfect=" + (SkipPerfect ? "1" : "0") + "\r\n" +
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

        // The next read skips what is already there, as the first one does
        public void SkipToEnd() { pos = -1; partial = ""; }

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

    // ---------------------------------------------------------------- bringing Dota forward, Enter, reading and clicking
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

        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

        const uint LEFTDOWN = 0x0002, LEFTUP = 0x0004;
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

        // Takes a picture of the middle of a window, where the match popup is. `origin` is the
        // picture's top left corner on the screen. Null if there is nothing to take.
        public static Bitmap CaptureMiddle(IntPtr h, out Point origin)
        {
            origin = Point.Empty;
            IntPtr old = RealPixels();
            Bitmap bmp = null;
            try
            {
                RECT r;
                var p = new POINT();
                if (!GetClientRect(h, out r) || !ClientToScreen(h, ref p) || r.Bottom < 100 || r.Right < 100) return null;
                int w = Math.Min(r.Right, r.Bottom * 9 / 10);
                origin = new Point(p.X + (r.Right - w) / 2, p.Y);
                bmp = new Bitmap(w, r.Bottom, PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(origin, Point.Empty, bmp.Size);
                return bmp;
            }
            catch (Exception ex)
            {
                MatchLog.Error("taking the picture", ex);
                if (bmp != null) bmp.Dispose();
                return null;
            }
            finally { RestorePixels(old); }
        }

        // A window's size and position in real pixels, for the match log
        public static string Describe(IntPtr h)
        {
            IntPtr old = RealPixels();
            try
            {
                RECT r;
                var p = new POINT();
                if (!GetClientRect(h, out r) || !ClientToScreen(h, ref p)) return "unknown size";
                return r.Right + "x" + r.Bottom + " at " + p.X + "," + p.Y;
            }
            finally { RestorePixels(old); }
        }

        // Clicks a point on the screen, then puts the mouse back where it was.
        public static void Click(Point at)
        {
            IntPtr old = RealPixels();
            try
            {
                POINT before;
                bool known = GetCursorPos(out before);
                SetCursorPos(at.X, at.Y);
                Thread.Sleep(80);   // let Dota notice the mouse over the button
                mouse_event(LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
                Thread.Sleep(50);
                mouse_event(LEFTUP, 0, 0, 0, UIntPtr.Zero);
                Thread.Sleep(50);
                if (known) SetCursorPos(before.X, before.Y);
            }
            finally { RestorePixels(old); }
        }

        // With display scaling (125%, 150%...) Windows gives this app scaled coordinates. These two
        // switch the current thread to the screen's real pixels and back (Windows 10 1607 and later).
        static IntPtr RealPixels()
        {
            try { return SetThreadDpiAwarenessContext(new IntPtr(-4)); }
            catch (EntryPointNotFoundException) { return IntPtr.Zero; }
        }

        static void RestorePixels(IntPtr old)
        {
            if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old);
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

        // The latest release's version and exe link if it is newer than this copy, else null.
        // Throws if GitHub can't be reached.
        public static string[] Newer()
        {
            string json;
            using (var wc = Client()) json = wc.DownloadString(Api);
            var tag = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?([^\"]+)\"");
            var url = Regex.Match(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+/DotaAutoAccept\\.exe)\"");
            if (!tag.Success || !url.Success) throw new InvalidDataException();
            if (!IsNewer(tag.Groups[1].Value, Program.Version)) return null;
            return new[] { tag.Groups[1].Value, url.Groups[1].Value };
        }

        // 1.1.1 < 1.2a.1 < 1.2a.2 < 1.2b.1 < 1.2 (= 1.2.0) < 1.2.1. Anything else is never newer.
        public static bool IsNewer(string version, string than)
        {
            int[] a = Parse(version), b = Parse(than);
            if (a == null || b == null) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return a[i] > b[i];
            return false;
        }

        static int[] Parse(string v)
        {
            var m = Regex.Match(v, @"^(\d{1,6})\.(\d{1,6})([a-z]?)(?:\.(\d{1,6}))?$");
            if (!m.Success) return null;
            return new[] { int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value),
                           m.Groups[3].Length > 0 ? m.Groups[3].Value[0] : 'z' + 1,
                           m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 0 };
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

        const int ClosedMs = 10000;         // time between looks for Dota while it is closed
        const int IdleMs = 5000;            // time between reads of Dota's log when no match is waiting
        const int WaitingMs = 1000;         // the same while one is waiting, or sooner if a try is due
        const int FirstTryMs = 500;         // when 1.1.3 made its first try, checking every 250 ms
        const int FirstPressDelayMs = 350;
        const int RetryEveryMs = 1500;
        const int MaxPresses = 6;
        const int LookEveryMs = 1000;       // Skip Perfect: time between looks at the popup
        const int LookForMs = 3000;         // no Skill Balance row by then: accept
        const int AfterClickMs = 1000;
        const int MaxSkipClicks = 3;
        const int NewMatchAfterSkipMs = 10000;
        const int ShowSkippingMs = 3000;    // keep "Skipping" on screen long enough to read

        readonly Settings settings = Settings.Load();
        readonly string targetProcess;
        readonly LogTail tail;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly NotifyIcon trayIcon = new NotifyIcon();
        readonly EventWaitHandle showSignal;
        bool startHidden, quitting, active;
        bool dotaOpen;              // its process exists; while it doesn't, the log is left alone

        // match state
        bool waitingForAccept;      // accept window is open and we haven't accepted yet
        bool acceptedThisLobby;
        DateTime foundAt, lastPress;
        int presses;
        string updateVersion, updateUrl;

        // Skip Perfect, for the current match
        bool looking;               // still deciding between Accept and Queue Again
        DateTime nextLook, lookUntil;
        PopupReading lastLook;      // two looks in a row have to agree
        int skipClicks;
        string acceptReason;        // why it accepted although Skip Perfect is on
        DateTime? skippedAt;
        int loggedPresses;          // match log: tries already in it
        DateTime? pictureAt;        // match log: when to take the picture after a Queue Again click
        DateTime lastHealthCheck = DateTime.MinValue;

        Canvas view;
        const string StStarted = "Started", StQueuing = "Queuing", StFound = "Match found", StSkipping = "Skipping",
                     StAccepted = "Accepted", StInGame = "In game", StEnded = "Game ended";
        string stage = "";
        DateTime stageAt;

        public MainForm(string logOverride, string target, bool tray)
        {
            targetProcess = target;
            startHidden = tray;
            MatchLog.Use(settings.SkipPerfect);
            tail = new LogTail(logOverride ?? DotaPaths.FindConsoleLog());

            Text = Program.AppName;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor = Bg;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(420, 302);
            BuildUi();

            trayIcon.Icon = Icon;
            trayIcon.Text = Program.AppName;
            trayIcon.Visible = true;
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open", null, delegate { ShowFromTray(); });
            menu.Items.Add("Turn on / off", null, delegate { SetEnabled(!settings.Enabled); });
            menu.Items.Add("Skip Perfect on / off", null, delegate { ToggleSkipPerfect(); });
            if (MatchLog.Enabled) menu.Items.Add("Open match logs", null, delegate { OpenMatchLogs(); });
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

            dotaOpen = DotaRuns();
            timer.Interval = dotaOpen ? IdleMs : ClosedMs;
            timer.Tick += delegate { Tick(); };
            timer.Start();
            if (dotaOpen) tail.ReadNew(); // skip old lines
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
            view = new Canvas(Icon.ToBitmap(), Program.Author, settings.Enabled, settings.SkipPerfect) { Dock = DockStyle.Fill, StartWithWindows = Settings.StartWithWindows };
            view.ToggleClicked += delegate { SetEnabled(!settings.Enabled); };
            view.PillClicked += delegate { InstallUpdate(); };
            view.SkipClicked += delegate { ToggleSkipPerfect(); };
            view.StartupClicked += delegate
            {
                try { Settings.StartWithWindows = !Settings.StartWithWindows; } catch { }
                view.StartWithWindows = Settings.StartWithWindows;
                view.Changed();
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

        void ToggleSkipPerfect()
        {
            settings.SkipPerfect = !settings.SkipPerfect;
            settings.Save();
            MatchLog.Use(settings.SkipPerfect);
            if (!settings.SkipPerfect)
            {
                // Leave nothing behind that only Skip Perfect's code would clear
                looking = false;
                if (skippedAt != null) acceptedThisLobby = false;
                skippedAt = null;
                if (stage == StSkipping) SetStage(waitingForAccept ? StFound : StQueuing, waitingForAccept ? "accepting…" : "skipped a Perfect match");
            }
            RefreshUi();
        }

        // Current status in the bar, e.g. "Queuing (watching Dota's log)"
        void SetStage(string stage, string note)
        {
            if (stage != this.stage) stageAt = DateTime.Now;
            this.stage = stage;
            view.SetStatus(stage, note);
            MatchLog.App("status: " + stage + " (" + note + ")");
            view.Time = stageAt.ToString("HH:mm");
        }

        void RefreshUi()
        {
            bool dotaRunning = Win.FindWindow(targetProcess) != IntPtr.Zero;
            if (!dotaRunning && stage != StStarted) SetStage(StStarted, "waiting for Dota 2");
            else if (dotaRunning && stage == StStarted) SetStage(StQueuing, "watching Dota's log");

            view.On = settings.Enabled;
            view.SkipPerfect = settings.SkipPerfect;
            view.Found = settings.Enabled && (waitingForAccept || stage == StSkipping);
            view.Calm = stage == StStarted || stage == StInGame;
            trayIcon.Text = Program.AppName + (settings.Enabled ? " (on)" : " (off)");

            view.LogWarn = tail.Path == null || NeedsCondebugWarning();
            view.LogLive = dotaOpen && !view.LogWarn && File.Exists(tail.Path);
            view.LogText = tail.Path == null ? "Dota 2 not found"
                         : view.LogWarn ? "Add -condebug to Dota's launch options"
                         : view.LogLive ? "Reading Dota log" : "Waiting for Dota's log";
            view.Changed();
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

        bool DotaRuns()
        {
            var list = Process.GetProcessesByName(targetProcess);
            foreach (var p in list) p.Dispose();
            return list.Length > 0;
        }

        // Follows Dota opening and closing. False while it is closed: then this look is all the app does.
        bool DotaOpen()
        {
            bool runs = DotaRuns();
            if (runs == dotaOpen) return runs;
            dotaOpen = runs;
            if (runs) tail.SkipToEnd();
            else
            {
                foreach (var line in tail.ReadNew()) if (settings.SkipPerfect) SkipLine(line); else HandleLine(line);
                waitingForAccept = looking = false;
                pictureAt = null;
                MatchLog.End("Dota closed");
                SetStage(StStarted, "waiting for Dota 2");
                RefreshUi();
            }
            SyncAnimation();
            return runs;
        }

        void Tick()
        {
            if (!DotaOpen()) { timer.Interval = ClosedMs; return; }
            foreach (var line in tail.ReadNew()) if (settings.SkipPerfect) SkipLine(line); else HandleLine(line);
            if (settings.SkipPerfect) SkipTick();

            if (waitingForAccept && settings.Enabled && !(settings.SkipPerfect && SkipDeciding()))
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
            timer.Interval = NextTickMs();
        }

        // 5 s is plenty: the accept window stays open much longer. While a match waits, wake up for the
        // next try, or after 1 s; every tick reads the log first, so an accept in it stops the pressing.
        int NextTickMs()
        {
            if (!waitingForAccept) return stage == StSkipping ? WaitingMs : IdleMs;
            DateTime next = settings.SkipPerfect && looking ? nextLook
                          : presses == 0 ? foundAt.AddMilliseconds(FirstTryMs) : lastPress.AddMilliseconds(RetryEveryMs);
            return (int)Math.Max(10, Math.Min(WaitingMs, Math.Ceiling((next - DateTime.Now).TotalMilliseconds)));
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

        // ---- Skip Perfect: only called while it is on. The code above is the plain auto accept.

        // Handles a log line, then follows what the plain code made of it
        void SkipLine(string line)
        {
            LogTries();
            MatchLog.Dota(line);
            bool was = waitingForAccept;
            bool lobby = line.Contains("SubscribedJob(owner=<Lobby:") || line.Contains("UnsubscribedJob(owner=<Lobby:");
            bool accept = line.Contains("k_EMsgGCReadyUp)") && line.Contains("Send msg");

            // Declining may be logged as the same message, so after a Queue Again click it's a skip.
            if (was && looking && skipClicks > 0 && accept)
            {
                MatchLog.App("ended by: " + line);
                Skipped();
                return;
            }
            // Normally a lobby line comes between two matches. After a skip, don't count on it:
            // missing the next match would be worse.
            if (skippedAt != null && (lobby || (DateTime.Now - skippedAt.Value).TotalMilliseconds > NewMatchAfterSkipMs))
            {
                skippedAt = null;
                acceptedThisLobby = false;
            }

            HandleLine(line);

            if (!was && waitingForAccept)
            {
                looking = true;
                nextLook = DateTime.Now.AddMilliseconds(LookEveryMs);
                lookUntil = DateTime.MinValue;
                lastLook = null;
                skipClicks = loggedPresses = 0;
                acceptReason = null;
                MatchLog.Start();
                MatchLog.App("match popped; app " + Program.Version);
                SetStage(StFound, "checking Skill Balance…");
                RefreshUi();
            }
            else if (was && !waitingForAccept)
            {
                looking = false;
                MatchLog.App("ended by: " + line);
                if (stage == StAccepted) SetStage(StAccepted, presses == 0 ? "by you" : acceptReason ?? "pressed Enter");
                RefreshUi();
            }
        }

        // Things that happen a while after a match
        void SkipTick()
        {
            LogTries();
            if (pictureAt != null && DateTime.Now >= pictureAt.Value) PictureAfterClick();
            if (stage == StSkipping && !waitingForAccept && (DateTime.Now - stageAt).TotalMilliseconds >= ShowSkippingMs)
            {
                SetStage(StQueuing, "skipped a Perfect match");
                RefreshUi();
            }
            MatchLog.Tick(waitingForAccept && settings.Enabled);
        }

        void LogTries()
        {
            if (presses == loggedPresses) return;
            loggedPresses = presses;
            if (presses > 0) MatchLog.App("try " + presses + " of " + MaxPresses + " to accept, at " + lastPress.ToString("HH:mm:ss.fff"));
        }

        // True while the popup is being read or skipped. False: the plain code accepts (or gives up).
        bool SkipDeciding()
        {
            if (!looking || presses >= MaxPresses) return false;
            if (DateTime.Now < nextLook) return true;

            IntPtr h = Win.FindWindow(targetProcess);
            bool first = lookUntil == DateTime.MinValue;
            bool inFront = h != IntPtr.Zero && Win.GetForegroundWindow() == h;
            bool ok = h != IntPtr.Zero && Win.BringToFront(h);
            if (first || !inFront)
                MatchLog.App(h == IntPtr.Zero ? "Dota's window not found"
                    : "Dota's window " + Win.Describe(h) + ", " + (inFront ? "already in front" : ok ? "brought to the front" : "could NOT be brought to the front"));
            if (!ok)
            {
                presses++;          // counts as a try, so it gives up after as many
                lastPress = DateTime.Now;
                nextLook = lastPress.AddMilliseconds(RetryEveryMs);
                if (h != IntPtr.Zero) Win.FlashWindow(h, true);
                return true;
            }
            if (LookAndDecide(h)) looking = false;
            RefreshUi();
            return looking || !waitingForAccept;
        }

        // Reads the popup once. True: accept the match. False: not sure yet, or Queue Again was clicked.
        bool LookAndDecide(IntPtr h)
        {
            if (lookUntil == DateTime.MinValue) lookUntil = DateTime.Now.AddMilliseconds(LookForMs);
            nextLook = DateTime.Now.AddMilliseconds(LookEveryMs);

            Point origin;
            using (var bmp = Win.CaptureMiddle(h, out origin))
            {
                var took = Stopwatch.StartNew();
                var look = new PopupReading();
                try { if (bmp != null) look = PopupReader.Read(new GrayImage(bmp)); }
                catch (Exception ex) { MatchLog.Error("reading the popup", ex); }
                MatchLog.App(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "look: {0}, label {1:0.00}, value {2:0.00}, button {3:0.00}, {4} ms{5}", look.Skill, look.LabelScore, look.ValueScore,
                    look.ButtonScore, took.ElapsedMilliseconds, bmp == null ? ", no picture" : ""));
                if (look.Skill == SkillBalance.Perfect) MatchLog.Perfect(bmp);
                look.QueueAgain.Offset(origin);
                // The popup may still be moving into place: wait until two looks give the same answer.
                bool sure = lastLook != null && lastLook.Skill == look.Skill &&
                            Math.Abs(lastLook.QueueAgain.X - look.QueueAgain.X) <= 3 && Math.Abs(lastLook.QueueAgain.Y - look.QueueAgain.Y) <= 3;
                lastLook = look;

                if (sure && look.Skill == SkillBalance.Perfect && skipClicks < MaxSkipClicks)
                {
                    skipClicks++;
                    SetStage(StSkipping, "Skill Balance: Perfect (5) found");
                    Win.Click(look.QueueAgain);
                    MatchLog.App("decision: skip, Skill Balance is Perfect; clicked Queue Again at " + look.QueueAgain.X + "," + look.QueueAgain.Y +
                        ", " + skipClicks + " of " + MaxSkipClicks);
                    if (MatchLog.Enabled) pictureAt = DateTime.Now.AddMilliseconds(AfterClickMs);
                    lastLook = null;
                    nextLook = DateTime.Now.AddMilliseconds(AfterClickMs);
                    lookUntil = nextLook.AddMilliseconds(LookForMs);
                    return false;
                }
                if (sure && skipClicks > 0 && look.LabelScore < 0.5)
                {
                    MatchLog.App("the popup is gone, so the click worked");
                    Skipped();      // the popup is gone, so the click worked
                    return false;
                }

                if (sure && look.Skill == SkillBalance.Perfect) acceptReason = "Queue Again didn't respond";
                else if (sure && look.Skill == SkillBalance.NotPerfect) acceptReason = "Skill Balance isn't Perfect";
                else if (DateTime.Now >= lookUntil)
                    acceptReason = look.Skill == SkillBalance.Unreadable && look.ValueScore > 0 ? "couldn't find Queue Again" : "couldn't see Skill Balance";
                else return false;
                MatchLog.App("decision: accept, " + acceptReason);
                MatchLog.Picture(bmp, "popup");
                SetStage(StFound, acceptReason + ", accepting…");
                SavePopup(bmp);
                return true;
            }
        }

        void Skipped()
        {
            waitingForAccept = false;
            looking = false;
            acceptedThisLobby = true;   // done with this match
            skippedAt = DateTime.Now;
            Notify("Skipped a Perfect match", "Back in the queue.");
            RefreshUi();
        }

        // For the match log: what the screen shows about 1 s after clicking Queue Again
        void PictureAfterClick()
        {
            pictureAt = null;
            IntPtr h = Win.FindWindow(targetProcess);
            if (h == IntPtr.Zero || Win.GetForegroundWindow() != h)
            {
                MatchLog.App("no picture after the click: Dota isn't in front");
                return;
            }
            Point origin;
            using (var bmp = Win.CaptureMiddle(h, out origin)) MatchLog.Picture(bmp, "after");
        }

        static void OpenMatchLogs()
        {
            try
            {
                Directory.CreateDirectory(MatchLog.Dir);
                Process.Start("explorer.exe", "\"" + MatchLog.Dir + "\"");
            }
            catch { }
        }

        // Keeps the last popup that Skip Perfect let through, to check the reading if it seems wrong.
        static void SavePopup(Bitmap bmp)
        {
            if (bmp == null) return;
            try
            {
                Directory.CreateDirectory(Settings.Dir);
                bmp.Save(Path.Combine(Settings.Dir, "last-popup.png"), ImageFormat.Png);
            }
            catch { }
        }

        // Checks GitHub once, when the app opens; the result shows in the pill by the title
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetPill("v" + Program.Version + "  \u00B7  checking\u2026", false, false);
            var t = new Thread(() =>
            {
                string[] found = null;
                bool failed = false;
                try { found = Updater.Newer(); } catch { failed = true; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (failed) SetPill("v" + Program.Version + "  \u00B7  couldn't check", false, false);
                        else if (found == null) SetPill("v" + Program.Version + "  \u2713", false, false);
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
            view.Changed();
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

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            active = true;
            SyncAnimation();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            active = false;
            SyncAnimation();
        }

        void SyncAnimation()
        {
            if (view != null) view.Animate(Visible && WindowState != FormWindowState.Minimized, active && dotaOpen);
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
            MatchLog.Flush();
            base.OnFormClosing(e);
        }
    }
}
