// מרכז השליטה — השירותים עצמם, בתוך התוכנה.
// ביטיצ'אט וביטיפוש: המנוע שלהם (Core) מקומפל לתוך התוכנה מהמאגרים btchat ו-btpush.
// VODOS ו-Pulse: הסקריפטים שלהם ו-Node ארוזים בתוך הקובץ, ורצים ברקע בלי חלון.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ControlCenter
{
    /// <summary>הקבצים הארוזים: נפרסים פעם אחת לכל גרסה לתיקייה של התוכנה.</summary>
    static class Payload
    {
        static readonly object gate = new object();
        public static string NodeVersion { get { return Catalog.Embedded("NODE_VERSION").Trim(); } }
        static string NodeDir { get { return Path.Combine(Paths.In("node"), NodeVersion); } }
        public static string Node { get { return Path.Combine(NodeDir, "node.exe"); } }
        static string EnginesDir { get { return Path.Combine(Paths.In("engines"), Program.Version); } }
        public static string Engine(string rel) { return Path.Combine(EnginesDir, rel); }
        public static bool HasNode { get { return File.Exists(Node); } }

        static void Extract(string res, string dir)
        {
            if (Directory.Exists(dir)) return;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(res))
            {
                if (s == null) return;
                var tmp = dir + ".tmp";
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                Directory.CreateDirectory(tmp);
                using (var z = new ZipArchive(s, ZipArchiveMode.Read))
                    foreach (var e in z.Entries)
                    {
                        if (e.Name == "") continue;
                        var f = Path.Combine(tmp, e.FullName.Replace('/', '\\'));
                        Directory.CreateDirectory(Path.GetDirectoryName(f));
                        using (var i = e.Open()) using (var o = File.Create(f)) i.CopyTo(o);
                    }
                Directory.Move(tmp, dir);
            }
        }

        public static void Ensure()
        {
            lock (gate)
            {
                Extract("engines.zip", EnginesDir);
                Extract("node.zip", NodeDir);
            }
        }

        public static void CleanOld()
        {
            foreach (var p in new[] { new { d = Paths.In("engines"), keep = Program.Version }, new { d = Paths.In("node"), keep = NodeVersion } })
                try { foreach (var x in Directory.GetDirectories(p.d)) if (Path.GetFileName(x) != p.keep) try { Directory.Delete(x, true); } catch { } } catch { }
        }
    }

    abstract class Engine
    {
        readonly object gate = new object();
        public readonly Service Old;          // התוכנה הנפרדת הישנה, אם היא מותקנת
        public string Id { get { return Old.Id; } }
        public string Name { get { return Old.Name; } }
        public string About { get { return Old.About; } }
        public string Icon { get { return Old.Icon; } }
        public volatile Busy Busy;
        public volatile bool Running;
        public volatile string Error = "";
        public Action Changed, Attention;     // Attention: יש משהו שדורש את המשתמש, פותחים את המסך

        protected Engine(Service old) { Old = old; }
        /// <summary>באמצע העתקה לנגן: לא מתעדכנים ולא יוצאים בלי לסיים.</summary>
        public virtual bool Working { get { return false; } }
        /// <summary>שורת מצב קצרה לרשימה הראשית.</summary>
        public abstract string Summary { get; }
        public virtual bool Linked { get { return false; } }
        protected abstract void OnStart();
        protected abstract void OnStop();
        public virtual void Poll() { }
        /// <summary>נתוני דוגמה לצילום מסך, בלי להפעיל את המנוע.</summary>
        public abstract void Demo();
        protected void Fire() { var c = Changed; if (c != null) c(); }

        public void Start()
        {
            lock (gate)
            {
                if (Running) { Busy = Busy.None; return; }
                Error = ""; Busy = Busy.Starting; Fire();
                try
                {
                    // שלא ירוצו שניים מול אותו נגן
                    Old.Stop();
                    if (Old.Error != "") throw new Exception("התוכנה הישנה עוד פועלת");
                    OnStart();
                    Running = true;
                    Log.Add(Name + " הופעל");
                }
                catch (Exception e) { Error = "לא הצליח לעלות"; Log.Add(Name + ": ההפעלה נכשלה: " + e); try { OnStop(); } catch { } }
                finally { Busy = Busy.None; Fire(); }
            }
        }

        public void Stop()
        {
            lock (gate)
            {
                if (!Running) { Busy = Busy.None; return; }
                Busy = Busy.Stopping; Fire();
                try { OnStop(); Log.Add(Name + " נעצר"); }
                catch (Exception e) { Log.Add(Name + ": העצירה נכשלה: " + e); }
                finally { Running = false; Busy = Busy.None; Fire(); }
            }
        }
    }

    /// <summary>מנוע שרץ בתוך התוכנה. תופס את השם של התוכנה הישנה, כך שאם מפעילים אותה בטעות נפתח המסך כאן.</summary>
    abstract class InnerEngine : Engine
    {
        readonly string mutexName;
        Mutex mutex;
        EventWaitHandle show;
        RegisteredWaitHandle wait;
        protected InnerEngine(Service old, string mutexName) : base(old) { this.mutexName = mutexName; }

        protected override void OnStart()
        {
            bool created;
            mutex = new Mutex(false, "Local\\" + mutexName, out created);
            if (!created) throw new Exception("התוכנה הישנה עוד פועלת");
            show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + mutexName + "-Show");
            wait = ThreadPool.RegisterWaitForSingleObject(show, (o, t) => { var a = Attention; if (a != null) a(); }, null, -1, false);
            Open();
        }

        protected override void OnStop()
        {
            Close();
            if (wait != null) { wait.Unregister(null); wait = null; }
            if (show != null) { show.Dispose(); show = null; }
            if (mutex != null) { mutex.Dispose(); mutex = null; }
        }
        /// <summary>חיבור בלוטות' שהיה באמצע יכול להצליח גם אחרי העצירה: בודקים חצי דקה, ואם התחבר מנתקים.</summary>
        protected static void Watch(Func<bool> connected, Action stop)
        {
            new Thread(() => { for (int i = 0; i < 60; i++) { Thread.Sleep(500); try { if (connected()) stop(); } catch { } } }) { IsBackground = true }.Start();
        }
        protected abstract void Open();
        protected abstract void Close();
    }

    class ChatEngine : InnerEngine
    {
        public volatile BTChat.Core Core;
        public ChatEngine(Service old) : base(old, "BTChat-PC") { }
        public override void Demo() { Core = new BTChat.Core { St = new BTChat.State(), GOk = true }; Running = true; }
        protected override void Open() { var c = new BTChat.Core(); c.Changed += Fire; c.Start(); Core = c; }
        protected override void Close()
        {
            var c = Core; Core = null;
            if (c == null) return;
            c.Stop();
            Watch(() => c.Connected, c.Stop);
            // החלון הנסתר של גוגל צ'אט נסגר יחד עם השירות
            foreach (var p in Procs.Find("chrome.exe", new Regex("\\\\BTChat\\\\chrome")).Concat(Procs.Find("msedge.exe", new Regex("\\\\BTChat\\\\chrome")))) Procs.CloseWindows(p.Id);
        }
        public override bool Linked { get { var c = Core; return c != null && c.Connected && c.GOk; } }
        public override string Summary
        {
            get { var c = Core; return c == null ? "" : !c.GOk ? c.GStatus : c.Connected ? "מחובר לנגן" : "ממתין לנגן"; }
        }
    }

    class PushEngine : InnerEngine
    {
        public volatile Pushim.Core Core;
        public PushEngine(Service old) : base(old, "Pushim-PC") { }
        public override void Demo() { Core = new Pushim.Core { St = new Pushim.State() }; Running = true; }
        protected override void Open() { var c = new Pushim.Core(); c.Changed += Fire; c.Start(); Core = c; }
        protected override void Close() { var c = Core; Core = null; if (c == null) return; c.Stop(); Watch(() => c.Connected, c.Stop); }
        public override bool Linked { get { var c = Core; return c != null && c.Connected; } }
        public override string Summary { get { var c = Core; return c == null ? "" : c.Connected ? "מחובר לנגן" : "ממתין לנגן"; } }
    }

    abstract class NodeEngine : Engine
    {
        Process proc;
        volatile bool want;
        int fails;
        DateTime started;
        protected NodeEngine(Service old) : base(old) { }
        protected abstract string Script { get; }
        protected virtual void Env(ProcessStartInfo si) { }

        protected override void OnStart()
        {
            Payload.Ensure();
            if (!Payload.HasNode) throw new Exception("node חסר");
            // מנוע שנשאר מהפעלה קודמת (התוכנה נסגרה בכוח) לא יעבוד במקביל לחדש
            foreach (var old in Procs.Find("node.exe", new Regex("ControlCenter\\\\engines\\\\.*" + Regex.Escape(Script), RegexOptions.IgnoreCase))) Procs.KillTree(old);
            want = true; fails = 0;
            Launch();
            Thread.Sleep(1500);
            if (proc == null || proc.HasExited) throw new Exception("המנוע נסגר מיד");
        }

        void Launch()
        {
            var si = new ProcessStartInfo(Payload.Node, "--require \"" + Payload.Engine("host.cjs") + "\" \"" + Payload.Engine(Script) + "\"") {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(Payload.Engine(Script)) };
            si.EnvironmentVariables["CC_PID"] = Process.GetCurrentProcess().Id.ToString();
            Env(si);
            var p = new Process { StartInfo = si, EnableRaisingEvents = true };
            p.Exited += (s, e) => Died(p);
            started = DateTime.UtcNow;
            proc = p;
            p.Start();
        }

        void Died(Process p)
        {
            if (!want || p != proc || Busy != Busy.None) return;
            fails = (DateTime.UtcNow - started).TotalMinutes > 5 ? 1 : fails + 1;
            Log.Add(Name + ": המנוע נסגר" + (fails > 5 ? "" : ", מפעיל שוב"));
            if (fails > 5) { want = false; Running = false; Error = "נעצר בגלל תקלה"; Fire(); return; }
            Thread.Sleep(3000);
            if (want && p == proc) try { Launch(); } catch (Exception e) { Log.Add(Name + ": " + e.Message); }
        }

        protected override void OnStop()
        {
            want = false;
            var p = proc; proc = null;
            if (p != null) try { if (!p.HasExited) Procs.KillTree(p); } catch { }
        }
    }

    class VodosEngine : NodeEngine
    {
        const string Url = "http://127.0.0.1:47800";
        public volatile Dictionary<string, object> State;
        bool was;
        public VodosEngine(Service old) : base(old) { }
        public override void Demo()
        {
            State = Json.Parse("{\"connected\":true,\"device\":\"Q6\",\"free\":13875806208,\"busy\":false,\"title\":\"\",\"likes\":3,\"watched\":21,\"settings\":{\"deviceGB\":8},\"channels\":[{\"id\":\"hagizra\",\"name\":\"הגיזרה\",\"count\":160},{\"id\":\"blackcat\",\"name\":\"החתול השחור\",\"count\":139},{\"id\":\"pargod\",\"name\":\"הפרגוד\",\"count\":232},{\"id\":\"musiconline\",\"name\":\"מיוזיק אונליין\",\"count\":35}],\"last\":{\"at\":\"2026-12-13T21:41:16Z\",\"copied\":226,\"videos\":310},\"log\":[\"מכשיר חובר: Q6\"]}");
            Running = true;
        }
        protected override string Script { get { return "vodos\\sync.mjs"; } }
        public bool Flag(string k) { return Equals(Json.Get(State, k), true); }
        public override bool Working { get { return Running && Flag("busy"); } }
        public override bool Linked { get { return Running && Flag("connected"); } }
        public override string Summary
        {
            get { var s = State; return s == null ? "עולה…" : Flag("busy") ? Json.Str(s, "title") : Flag("connected") ? "הנגן מחובר" : "ממתין לנגן בכבל"; }
        }

        public override void Poll()
        {
            if (!Running) return;
            try { State = Json.Parse(Web.Get(Url + "/status", 3000)); } catch { return; }
            bool now = Flag("connected");
            if (now && !was) { var a = Attention; if (a != null) a(); }
            was = now;
            Fire();
        }

        // src: מזהי ערוצים (ריק = כל הערוצים)
        public void Go(int days, IList<string> src)
        {
            var q = new List<string>();
            if (days > 0) q.Add("days=" + days);
            if (src != null && src.Count > 0) q.Add("src=" + Uri.EscapeDataString(string.Join(",", src)));
            Web.Post(Url + "/start" + (q.Count > 0 ? "?" + string.Join("&", q) : "")); Poll();
        }
        public void Halt() { Web.Post(Url + "/stop"); Poll(); }

        protected override void OnStop()
        {
            // באמצע העתקה: מבקשים לעצור ומחכים לסוף הקובץ
            if (Flag("busy"))
                try
                {
                    Halt();
                    var sw = Stopwatch.StartNew();
                    while (sw.Elapsed.TotalSeconds < 30 && Equals(Json.Get(Json.Parse(Web.Get(Url + "/status", 3000)), "busy"), true)) Thread.Sleep(700);
                }
                catch { }
            State = null; was = false;
            base.OnStop();
        }
    }

    class PulseEngine : NodeEngine
    {
        public volatile Dictionary<string, object> State;
        public DateTime Seen;
        static string StatusFile { get { return Paths.In("pulse-status.json"); } }
        public static string LogFile { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OfflinePlayer-Bridge\\log.txt"); } }
        public PulseEngine(Service old) : base(old) { }
        public override void Demo()
        {
            State = Json.Parse("{\"device\":\"Q6\",\"storages\":[{\"music\":[\"a\",\"b\"]}],\"jobs\":{\"s:1\":{\"st\":\"copying\"}},\"auto\":true,\"autoLeft\":4,\"autoNote\":\"\"}");
            Seen = DateTime.UtcNow; Running = true;
        }
        public volatile List<string> Tail = new List<string>();
        protected override string Script { get { return "pulse\\agent.js"; } }
        protected override void Env(ProcessStartInfo si) { try { File.Delete(StatusFile); } catch { } si.EnvironmentVariables["CC_STATUS"] = StatusFile; }
        public override bool Linked { get { return Running && State != null && (DateTime.UtcNow - Seen).TotalSeconds < 45; } }
        public List<string> Jobs(params string[] st)
        {
            var j = Json.Obj(State, "jobs");
            return j == null ? new List<string>() : j.Where(x => st.Contains(Json.Str(x.Value as Dictionary<string, object>, "st"))).Select(x => x.Key).ToList();
        }
        public override bool Working { get { return Linked && Jobs("downloading", "tagging", "copying").Count > 0; } }
        public override string Summary { get { return Working ? "מוריד שיר לנגן" : Linked ? "הנגן מחובר" : "ממתין לנגן בכבל"; } }
        public override void Poll()
        {
            if (!Running) return;
            try
            {
                var f = new FileInfo(StatusFile);
                if (f.Exists && f.LastWriteTimeUtc != Seen) { State = Json.Parse(File.ReadAllText(f.FullName, Encoding.UTF8)); Seen = f.LastWriteTimeUtc; }
            }
            catch { }
            Tail = LogTail(40);
            Fire();
        }
        protected override void OnStop() { base.OnStop(); State = null; }

        /// <summary>סוף היומן של Pulse, השורה החדשה למעלה.</summary>
        public static List<string> LogTail(int n)
        {
            try
            {
                using (var s = new FileStream(LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    s.Seek(Math.Max(0, s.Length - 16384), SeekOrigin.Begin);
                    using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd().Split('\n').Select(x => x.Trim()).Where(x => x != "").Reverse().Take(n).ToList();
                }
            }
            catch { return new List<string>(); }
        }
    }
}
