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
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Dota Auto Accept")]
[assembly: System.Reflection.AssemblyProduct("Dota Auto Accept")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace DotaAutoAccept
{
    static class Program
    {
        public const string AppName = "Dota Auto Accept";
        static Mutex mutex;

        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            mutex = new Mutex(true, "DotaAutoAccept.SingleInstance", out created);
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
        public bool Sound = false;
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
                    else if (k == "Sound") s.Sound = b;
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
                    "Sound=" + (Sound ? "1" : "0") + "\r\n" +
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
            if (Path == null || !File.Exists(Path)) return lines;
            try
            {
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
    class MainForm : Form
    {
        // Colours taken from Dota's own accept popup
        static readonly Color Bg = Color.FromArgb(22, 22, 23);
        static readonly Color PanelBg = Color.FromArgb(34, 36, 38);
        static readonly Color Text1 = Color.FromArgb(232, 230, 218);
        static readonly Color Text2 = Color.FromArgb(150, 152, 148);
        static readonly Color Green = Color.FromArgb(63, 102, 83);
        static readonly Color GreenHi = Color.FromArgb(94, 150, 122);
        static readonly Color Off = Color.FromArgb(70, 72, 74);
        static readonly Color Warn = Color.FromArgb(230, 160, 70);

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
        DateTime lastHealthCheck = DateTime.MinValue;

        Label statusBig, statusSmall, logInfo;
        ListBox history;
        Button toggle;
        CheckBox soundBox, startupBox;

        public MainForm(string logOverride, string target, bool tray)
        {
            targetProcess = target;
            startHidden = tray;
            tail = new LogTail(logOverride ?? DotaPaths.FindConsoleLog());

            Text = Program.AppName;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor = Bg;
            ForeColor = Text1;
            Font = new Font("Segoe UI", 10f);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(420, 520);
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

            timer.Interval = 200;
            timer.Tick += delegate { Tick(); };
            timer.Start();
            tail.ReadNew(); // skip old lines
            RefreshUi();
            AddHistory("App started" + (tail.Path == null ? " — Dota not found" : ""));
        }

        protected override void SetVisibleCore(bool value)
        {
            if (startHidden) { startHidden = false; if (!IsHandleCreated) CreateHandle(); value = false; }
            base.SetVisibleCore(value);
        }

        void BuildUi()
        {
            var header = new PictureBox
            {
                Image = Icon.ToBitmap(),
                SizeMode = PictureBoxSizeMode.Zoom,
                Bounds = new Rectangle(20, 18, 44, 44)
            };
            var title = new Label
            {
                Text = Program.AppName,
                Font = new Font("Segoe UI Semibold", 15f),
                AutoSize = true,
                Location = new Point(74, 20)
            };
            var sub = new Label
            {
                Text = "Presses Enter on \u201CYour game is ready\u201D",
                ForeColor = Text2,
                AutoSize = true,
                Location = new Point(76, 46)
            };

            var statusPanel = new Panel { BackColor = PanelBg, Bounds = new Rectangle(20, 80, 380, 92) };
            statusBig = new Label { Font = new Font("Segoe UI Semibold", 14f), AutoSize = false, Bounds = new Rectangle(14, 12, 352, 32) };
            statusSmall = new Label { ForeColor = Text2, AutoSize = false, Bounds = new Rectangle(14, 48, 352, 36) };
            statusPanel.Controls.Add(statusBig);
            statusPanel.Controls.Add(statusSmall);

            var histLabel = new Label { Text = "Today", ForeColor = Text2, AutoSize = true, Location = new Point(20, 184) };
            history = new ListBox
            {
                BackColor = PanelBg,
                ForeColor = Text1,
                BorderStyle = BorderStyle.None,
                Bounds = new Rectangle(20, 206, 380, 140),
                IntegralHeight = false,
                SelectionMode = SelectionMode.None
            };

            soundBox = new CheckBox { Text = "Play a sound when a match is found", AutoSize = true, Location = new Point(20, 356), Checked = settings.Sound };
            soundBox.CheckedChanged += delegate { settings.Sound = soundBox.Checked; settings.Save(); };
            startupBox = new CheckBox { Text = "Start with Windows (in the tray)", AutoSize = true, Location = new Point(20, 382), Checked = Settings.StartWithWindows };
            startupBox.CheckedChanged += delegate
            {
                try { Settings.StartWithWindows = startupBox.Checked; }
                catch { startupBox.Checked = Settings.StartWithWindows; }
            };

            logInfo = new Label { ForeColor = Text2, Font = new Font("Segoe UI", 8.5f), AutoSize = false, Bounds = new Rectangle(20, 408, 380, 34) };

            toggle = new Button
            {
                Bounds = new Rectangle(20, 448, 380, 56),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI Semibold", 14f),
                ForeColor = Text1,
                Cursor = Cursors.Hand
            };
            toggle.FlatAppearance.BorderSize = 2;
            toggle.Click += delegate { SetEnabled(!settings.Enabled); };

            Controls.AddRange(new Control[] { header, title, sub, statusPanel, histLabel, history, soundBox, startupBox, logInfo, toggle });
        }

        void SetEnabled(bool on)
        {
            settings.Enabled = on;
            settings.Save();
            if (!on) waitingForAccept = false;
            AddHistory(on ? "Turned on" : "Turned off");
            RefreshUi();
        }

        void RefreshUi()
        {
            bool dotaRunning = Win.FindWindow(targetProcess) != IntPtr.Zero;
            if (!settings.Enabled)
            {
                statusBig.Text = "Off";
                statusBig.ForeColor = Text2;
                statusSmall.Text = "Matches won't be accepted for you.";
            }
            else if (waitingForAccept)
            {
                statusBig.Text = "Match found \u2014 accepting\u2026";
                statusBig.ForeColor = GreenHi;
                statusSmall.Text = "Pressing Enter in Dota (try " + presses + " of " + MaxPresses + ").";
            }
            else
            {
                statusBig.Text = "On \u2014 waiting for a match";
                statusBig.ForeColor = GreenHi;
                statusSmall.Text = dotaRunning ? "Dota is running. Queue up and leave the rest to me."
                                               : "Dota isn't running yet. I'll be ready when it is.";
            }

            toggle.Text = settings.Enabled ? "ON  \u2014  click to turn off" : "OFF  \u2014  click to turn on";
            toggle.BackColor = settings.Enabled ? Green : Off;
            toggle.FlatAppearance.BorderColor = settings.Enabled ? GreenHi : Text2;
            trayIcon.Text = Program.AppName + (settings.Enabled ? " (on)" : " (off)");

            logInfo.ForeColor = Text2;
            if (tail.Path == null)
            {
                logInfo.Text = "Can't find Dota 2 in your Steam libraries.";
                logInfo.ForeColor = Warn;
            }
            else if (NeedsCondebugWarning())
            {
                logInfo.Text = "Dota isn't writing its log. In Steam: Dota 2 \u2192 Properties \u2192 Launch options, add -condebug, then restart Dota.";
                logInfo.ForeColor = Warn;
            }
            else
            {
                logInfo.Text = File.Exists(tail.Path)
                    ? "✓ Reading Dota's log (updated " + Ago(File.GetLastWriteTime(tail.Path)) + ")"
                    : "Dota's log will appear once Dota starts (needs -condebug).";
            }
        }

        static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            if (d.TotalMinutes < 1) return "just now";
            if (d.TotalHours < 1) return (int)d.TotalMinutes + " min ago";
            if (d.TotalDays < 1) return (int)d.TotalHours + " h ago";
            return t.ToString("d MMM");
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
                        AddHistory("Couldn't accept \u2014 please click Accept yourself");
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
        }

        void HandleLine(string line)
        {
            if (line.Contains("CGCSOCacheSubscribedJob(owner=<Lobby:") ||
                line.Contains("CGCSOCacheUnsubscribedJob(owner=<Lobby:"))
            {
                // A new match lobby, or the last one fell apart: start fresh.
                if (waitingForAccept && line.Contains("Unsubscribed"))
                    AddHistory("Match cancelled (someone didn't accept)");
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
                    AddHistory("Match found");
                    if (settings.Sound) SystemSounds.Exclamation.Play();
                    RefreshUi();
                }
            }
            else if (line.Contains("k_EMsgGCReadyUp)") && line.Contains("Send msg"))
            {
                if (!acceptedThisLobby)
                {
                    double secs = (DateTime.Now - foundAt).TotalSeconds;
                    AddHistory(waitingForAccept ? "Accepted \u2713  (" + secs.ToString("0.0") + " s)" : "Accepted (by you)");
                    if (waitingForAccept) Notify("Match accepted", "Good luck, have fun.");
                }
                acceptedThisLobby = true;
                waitingForAccept = false;
                RefreshUi();
            }
            else if (line.Contains("LOBBY STATE RUN"))
            {
                waitingForAccept = false;
                AddHistory("Game starting");
            }
        }

        void Press()
        {
            presses++;
            lastPress = DateTime.Now;
            IntPtr h = Win.FindWindow(targetProcess);
            if (h == IntPtr.Zero) { AddHistory("Dota window not found"); return; }
            if (!Win.BringToFront(h))
            {
                Win.FlashWindow(h, true);
                AddHistory("Windows didn't let me bring Dota forward (try " + presses + ")");
                return;
            }
            Win.PressEnter();
        }

        void AddHistory(string text)
        {
            history.Items.Insert(0, DateTime.Now.ToString("HH:mm:ss") + "   " + text);
            while (history.Items.Count > 200) history.Items.RemoveAt(history.Items.Count - 1);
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
