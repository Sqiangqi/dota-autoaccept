// Test versions only (a letter in Program.Version): for matches whose Skill Balance was read as
// Perfect, records what Dota's log said and what the app did, so a glitch can be traced afterwards.
// Lines are held in memory from the pop on. The first Perfect look writes them to a text file, with
// pictures of the popup, in %APPDATA%\DotaAutoAccept\matches; any other match leaves nothing.
// Nothing leaves the PC. With Skip Perfect off, it does nothing and keeps nothing in memory.
//
// Files are written on a separate thread and every error is ignored, so recording can't hold up
// or break accepting. All methods are called from the window's thread.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DotaAutoAccept
{
    static class MatchLog
    {
        const int LinesBefore = 60, MaxDotaLines = 1000, SecondsAfter = 30, KeepMatches = 30;

        public static readonly bool Enabled = Regex.IsMatch(Program.Version, "[a-z]");
        public static string Dir { get { return Path.Combine(Settings.Dir, "matches"); } }

        static readonly Queue<string> before = new Queue<string>();     // the last lines, already formatted
        static readonly Dictionary<string, int> pictures = new Dictionary<string, int>();
        static BlockingCollection<Action> work;
        static string file;             // path without extension; null while no match is followed
        static List<string> held;       // the match's lines until it is read as Perfect, then null
        static int dotaLines;
        static bool on;
        static DateTime? stopAt;        // set once the match has an outcome

        // On with Skip Perfect; turning it off forgets what was held
        public static void Use(bool skipPerfect)
        {
            on = Enabled && skipPerfect;
            if (on) return;
            before.Clear();
            file = null;
            held = null;
        }

        // A match popped: starts holding its lines, with the ones before it
        public static void Start()
        {
            if (!on) return;
            file = Path.Combine(Dir, DateTime.Now.ToString("yyyy-MM-dd_HHmm-ss"));
            held = new List<string>(before);
            dotaLines = before.Count;
            stopAt = null;
            pictures.Clear();
        }

        // A look said Perfect. The first time, writes what was held and keeps recording to the file.
        public static void Perfect(Bitmap bmp)
        {
            if (file == null || held == null) return;
            string dir = Dir, lines = string.Join("\r\n", held);
            held = null;
            Do(delegate { Directory.CreateDirectory(dir); });
            Write(lines);
            Picture(bmp, "popup");
            Do(delegate { DeleteOld(dir); });
        }

        // Every line of Dota's log goes through here
        public static void Dota(string line)
        {
            if (!on) return;
            string text = Format("DOTA", line);
            before.Enqueue(text);
            if (before.Count > LinesBefore) before.Dequeue();
            if (file == null || dotaLines > MaxDotaLines) return;
            if (dotaLines++ < MaxDotaLines) Write(text);
            else App("more than " + MaxDotaLines + " Dota lines, leaving out the rest");
        }

        public static void App(string text)
        {
            if (file != null) Write(Format("APP ", text));
        }

        public static void Error(string what, Exception ex)
        {
            App(what + " failed: " + ex.GetType().Name + ": " + ex.Message);
        }

        // Saves a copy of the picture as <match>-<kind>.png, then -<kind>-2.png and so on
        public static void Picture(Bitmap bmp, string kind)
        {
            if (file == null || held != null || bmp == null) return;
            try
            {
                int n;
                pictures.TryGetValue(kind, out n);
                pictures[kind] = ++n;
                string path = file + "-" + kind + (n > 1 ? "-" + n : "") + ".png";
                var copy = (Bitmap)bmp.Clone();
                Do(delegate { using (copy) copy.Save(path, ImageFormat.Png); });
                App("picture: " + Path.GetFileName(path));
            }
            catch (Exception ex) { Error("saving a picture", ex); }
        }

        // Called on every tick: after the outcome, drops a match that wasn't Perfect at once, and
        // stops recording a Perfect one a while later
        public static void Tick(bool waitingForAccept)
        {
            if (file == null) return;
            if (held != null) { if (!waitingForAccept) { file = null; held = null; } }
            else if (stopAt == null) { if (!waitingForAccept) stopAt = DateTime.Now.AddSeconds(SecondsAfter); }
            else if (DateTime.Now >= stopAt.Value)
                End("end of recording");
        }

        // Drops the match, or closes its file if it was read as Perfect
        public static void End(string why)
        {
            if (held == null) App(why);
            file = null;
            held = null;
        }

        // Before the app quits: gives the last lines a moment to be written
        public static void Flush()
        {
            if (work == null) return;
            var done = new ManualResetEvent(false);
            Do(delegate { done.Set(); });
            done.WaitOne(1000);
        }

        static string Format(string who, string text)
        {
            return DateTime.Now.ToString("HH:mm:ss.fff") + "  " + who + "  " + text;
        }

        static void Write(string line)
        {
            if (held != null) { held.Add(line); return; }
            string path = file + ".txt";
            Do(delegate { File.AppendAllText(path, HideAddresses(line) + "\r\n", Encoding.UTF8); });
        }

        // IPv4 (with port) and IPv6
        public static string HideAddresses(string s)
        {
            s = Regex.Replace(s, @"(?<![\d.])\d{1,3}(?:\.\d{1,3}){3}(?::\d+)?(?![\d.]*\d)", "[ip]");
            return Regex.Replace(s, @"(?<![\w:])[0-9a-fA-F]{0,4}(?::[0-9a-fA-F]{0,4}){3,7}(?![\w:])", "[ip]");
        }

        // Keeps the newest matches. Only touches files named the way this class names them.
        static void DeleteOld(string dir)
        {
            var names = new List<string>();
            foreach (var f in Directory.GetFiles(dir))
            {
                var m = Regex.Match(Path.GetFileName(f), @"^(\d{4}-\d\d-\d\d_\d{4}-\d\d)(\.txt|-(popup|after)(-\d+)?\.png)$");
                if (m.Success && !names.Contains(m.Groups[1].Value)) names.Add(m.Groups[1].Value);
            }
            names.Sort(StringComparer.Ordinal);
            for (int i = 0; i < names.Count - KeepMatches; i++)
                foreach (var f in Directory.GetFiles(dir, names[i] + "*"))
                    if (Regex.IsMatch(Path.GetFileName(f), @"^.{18}(\.txt|-(popup|after)(-\d+)?\.png)$")) File.Delete(f);
        }

        static void Do(Action action)
        {
            if (work == null)
            {
                work = new BlockingCollection<Action>();
                var t = new Thread(() =>
                {
                    foreach (var a in work.GetConsumingEnumerable())
                        try { a(); } catch { }
                });
                t.IsBackground = true;
                t.Start();
            }
            work.Add(action);
        }
    }
}
