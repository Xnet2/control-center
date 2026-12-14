// מרכז השליטה — המנוע: קריאת services.json, זיהוי, הפעלה ועצירה של השירותים, והפעלה עם המחשב.
// נבנה עם csc של ‎.NET Framework 4 (C# 5), בלי ספריות חיצוניות.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace ControlCenter
{
    static class Json
    {
        static JavaScriptSerializer Js { get { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; } }
        public static string Ser(object o) { return Js.Serialize(o); }
        public static Dictionary<string, object> Parse(string s)
        {
            var d = Js.DeserializeObject(s.TrimStart('﻿')) as Dictionary<string, object>;
            if (d == null) throw new FormatException("not a JSON object");
            return d;
        }
        public static object Get(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) ? v : null;
        }
        public static Dictionary<string, object> Obj(Dictionary<string, object> d, string k) { return Get(d, k) as Dictionary<string, object>; }
        public static string Str(Dictionary<string, object> d, string k) { return Get(d, k) as string ?? ""; }
        public static List<string> List(Dictionary<string, object> d, string k)
        {
            var v = Get(d, k);
            if (v is string) return new List<string> { (string)v };
            var e = v as IEnumerable;
            return e == null ? new List<string>() : e.OfType<string>().ToList();
        }
    }

    static class Paths
    {
        public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ControlCenter");
        public static string Exe { get { return Path.Combine(Home, "ControlCenter.exe"); } }
        public static string In(string name) { return Path.Combine(Home, name); }
        public static string Startup(string name) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), Path.GetFileName(name)); }
        public static string Expand(string s)
        {
            return Environment.ExpandEnvironmentVariables(s.Replace("{documents}", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
        }
    }

    static class Log
    {
        static readonly object gate = new object();
        public static void Add(string s)
        {
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(Paths.Home);
                    var f = Paths.In("log.txt");
                    if (File.Exists(f) && new FileInfo(f).Length > 300000) File.Delete(f);
                    File.AppendAllText(f, DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss") + "  " + s + "\r\n", Encoding.UTF8);
                }
                catch { }
            }
        }
    }

    /// <summary>ההגדרות שנשמרות בין הפעלות.</summary>
    class Settings
    {
        static readonly object gate = new object();
        public string Boot = "auto";                  // auto / ask / off
        public HashSet<string> On = new HashSet<string>();       // שירותים שיופעלו עם המחשב
        public HashSet<string> Known = new HashSet<string>();    // שירותים שכבר נקלטו
        public Dictionary<string, object> Taken = new Dictionary<string, object>();  // רישומי הפעלה שהועברו לכאן, כדי שאפשר יהיה להחזיר
        public string TriedUpdate = "";

        static string FilePath { get { return Paths.In("settings.json"); } }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                var d = Json.Parse(File.ReadAllText(FilePath, Encoding.UTF8));
                var b = Json.Str(d, "boot");
                if (b == "auto" || b == "ask" || b == "off") s.Boot = b;
                s.On = new HashSet<string>(Json.List(d, "on"));
                s.Known = new HashSet<string>(Json.List(d, "known"));
                s.Taken = Json.Obj(d, "taken") ?? s.Taken;
                s.TriedUpdate = Json.Str(d, "triedUpdate");
            }
            catch (Exception e) { Log.Add("קריאת ההגדרות נכשלה: " + e.Message); }
            return s;
        }

        public void Save()
        {
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(Paths.Home);
                    var d = new Dictionary<string, object> {
                        { "boot", Boot }, { "on", On.ToArray() }, { "known", Known.ToArray() }, { "taken", Taken }, { "triedUpdate", TriedUpdate } };
                    var tmp = FilePath + ".tmp";
                    File.WriteAllText(tmp, Json.Ser(d), new UTF8Encoding(false));
                    if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
                }
                catch (Exception e) { Log.Add("שמירת ההגדרות נכשלה: " + e.Message); }
            }
        }
    }

    enum Busy { None, Starting, Stopping }

    class Service
    {
        readonly Dictionary<string, object> d;
        readonly Settings settings;
        readonly object gate = new object();
        readonly Regex cmd;
        readonly string procName;
        public readonly string Id, Name, About, Icon;
        public volatile bool Running, Installed;
        public volatile Busy Busy;
        public volatile string Error = "";

        public Service(Dictionary<string, object> d, Settings settings)
        {
            this.d = d; this.settings = settings;
            Id = Json.Str(d, "id"); Name = Json.Str(d, "name"); About = Json.Str(d, "about"); Icon = Json.Str(d, "icon");
            var p = Json.Obj(d, "process");
            procName = Json.Str(p, "name");
            if (!Regex.IsMatch(Id, "^[a-z0-9-]+$")) throw new FormatException("id: " + Id);
            if (Name == "") throw new FormatException(Id + ": name");
            if (!Regex.IsMatch(procName, @"^[^\\/:*?""<>|]+\.exe$")) throw new FormatException(Id + ": process.name");
            if (Json.List(d, "file").Count == 0) throw new FormatException(Id + ": file");
            var c = Json.Str(p, "cmd");
            if (c != "") cmd = new Regex(c, RegexOptions.IgnoreCase);
            // תוכנה כללית כמו node.exe חייבת גם תבנית לשורת הפקודה, אחרת נעצור תהליכים שאינם שלנו
            else if (Regex.IsMatch(procName, "^(node|python|pythonw|powershell|pwsh|cmd|java|javaw|wscript|chrome|msedge|explorer)\\.exe$", RegexOptions.IgnoreCase))
                throw new FormatException(Id + ": process.cmd is required for " + procName);
            var how = Json.Str(Json.Obj(d, "stop"), "how");
            if (how != "quit" && how != "kill") throw new FormatException(Id + ": stop.how");
            foreach (var k in new[] { "ask", "status" }) CheckLocal(Json.Str(Json.Obj(d, "stop"), k));
            CheckLocal(Json.Str(Json.Obj(d, "open"), "url"));
            var also = Json.Obj(d, "closeAlso");
            if (also != null && (Json.Str(also, "name") == "" || Json.Str(also, "cmd") == "")) throw new FormatException(Id + ": closeAlso");
        }

        void CheckLocal(string url)
        {
            if (url != "" && !url.StartsWith("http://127.0.0.1:")) throw new FormatException(Id + ": only http://127.0.0.1 addresses are allowed");
        }

        public bool CanOpen { get { return Json.Obj(d, "open") != null; } }

        // ---- קבצים ----

        string BootRun { get { return Json.Str(Json.Obj(d, "boot"), "run"); } }
        string BootFile { get { return Json.Str(Json.Obj(d, "boot"), "startup"); } }

        string FindFile()
        {
            foreach (var need in Json.List(d, "needs")) if (!File.Exists(Paths.Expand(need))) return null;
            foreach (var f in Json.List(d, "file"))
            {
                string p;
                if (f == "{boot}")
                {
                    // המקום שבו התוכנה רשמה את עצמה להפעלה עם המחשב
                    var v = settings.Taken.ContainsKey("run:" + BootRun) ? settings.Taken["run:" + BootRun] as string : Boot.RunValue(BootRun);
                    var m = Regex.Match(v ?? "", "^\\s*\"([^\"]+)\"");
                    if (!m.Success) continue;
                    p = m.Groups[1].Value;
                    if (!string.Equals(Path.GetFileName(p), procName, StringComparison.OrdinalIgnoreCase)) continue;
                }
                else p = Paths.Expand(f);
                if (File.Exists(p)) return p;
            }
            return null;
        }

        // ---- מצב ----

        public List<Process> Find() { return Procs.Find(procName, cmd); }

        public void Refresh()
        {
            Installed = FindFile() != null;
            Running = Find().Count > 0;
            if (Running) Error = "";
        }

        // ---- הפעלה ----

        public void Start()
        {
            lock (gate)
            {
                Error = "";
                Busy = Busy.Starting;
                try
                {
                    if (Find().Count > 0) return;
                    var file = FindFile();
                    if (file == null) { Error = "לא מותקן במחשב הזה"; return; }
                    Before();
                    var si = new ProcessStartInfo(file, Paths.Expand(Json.Str(d, "args"))) {
                        UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetDirectoryName(file) };
                    using (Process.Start(si)) { }
                    // לוודא שהוא באמת עלה ונשאר
                    var sw = Stopwatch.StartNew();
                    bool up = false;
                    while (sw.ElapsedMilliseconds < 10000)
                    {
                        Thread.Sleep(400);
                        bool now = Find().Count > 0;
                        if (up && !now) break;
                        if (now) up = true;
                        if (up && sw.ElapsedMilliseconds > 2500) { Log.Add(Name + " הופעל"); return; }
                    }
                    Error = "לא הצליח לעלות";
                    Log.Add(Name + ": לא עלה");
                }
                catch (Exception e) { Error = "לא הצליח לעלות"; Log.Add(Name + ": ההפעלה נכשלה: " + e.Message); }
                finally { Running = Find().Count > 0; Busy = Busy.None; }
            }
        }

        /// <summary>שינוי הגדרה של התוכנה לפני ההפעלה (בביטיצ'אט: ביטול השאלה שלו, כי השאלה עברה לכאן).</summary>
        void Before()
        {
            var b = Json.Obj(d, "before");
            if (b == null) return;
            try
            {
                var f = Paths.Expand(Json.Str(b, "file"));
                var key = Json.Str(b, "key");
                if (!File.Exists(f)) return;
                var st = Json.Parse(File.ReadAllText(f, Encoding.UTF8));
                var old = Json.Get(st, key);
                var val = Json.Get(b, "value");
                if (Equals(old, val)) return;
                if (!settings.Taken.ContainsKey("set:" + Id)) { settings.Taken["set:" + Id] = old; settings.Save(); }
                st[key] = val;
                File.WriteAllText(f, Json.Ser(st), Encoding.UTF8);
            }
            catch (Exception e) { Log.Add(Name + ": " + e.Message); }
        }

        void UndoBefore()
        {
            var b = Json.Obj(d, "before");
            if (b == null || !settings.Taken.ContainsKey("set:" + Id)) return;
            try
            {
                var f = Paths.Expand(Json.Str(b, "file"));
                var st = Json.Parse(File.ReadAllText(f, Encoding.UTF8));
                var old = settings.Taken["set:" + Id];
                if (old == null) st.Remove(Json.Str(b, "key")); else st[Json.Str(b, "key")] = old;
                File.WriteAllText(f, Json.Ser(st), Encoding.UTF8);
            }
            catch (Exception e) { Log.Add(Name + ": " + e.Message); }
        }

        // ---- עצירה ----

        public void Stop()
        {
            lock (gate)
            {
                Error = "";
                Busy = Busy.Stopping;
                try
                {
                    var ps = Find();
                    if (ps.Count == 0) return;
                    var stop = Json.Obj(d, "stop");
                    WaitNotBusy(stop);
                    if (Json.Str(stop, "how") == "quit")
                    {
                        foreach (var p in ps) Procs.Quit(p.Id);
                        WaitGone(12000);
                        if (Find().Count > 0) Log.Add(Name + " לא יצא לבד, נסגר בכוח");
                    }
                    foreach (var p in Find()) Procs.KillTree(p);
                    WaitGone(4000);
                    if (Find().Count > 0) { Error = "לא הצליח להיעצר"; Log.Add(Name + ": לא נעצר"); return; }
                    var also = Json.Obj(d, "closeAlso");
                    if (also != null)
                        foreach (var p in Procs.Find(Json.Str(also, "name"), new Regex(Json.Str(also, "cmd"), RegexOptions.IgnoreCase))) Procs.CloseWindows(p.Id);
                    Log.Add(Name + " נעצר");
                }
                catch (Exception e) { Error = "לא הצליח להיעצר"; Log.Add(Name + ": העצירה נכשלה: " + e.Message); }
                finally { Running = Find().Count > 0; Busy = Busy.None; }
            }
        }

        void WaitGone(int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms && Find().Count > 0) Thread.Sleep(200);
        }

        /// <summary>אם השירות באמצע העתקה: מבקשים ממנו לעצור, ומחכים שיסיים את הקובץ שבעבודה.</summary>
        void WaitNotBusy(Dictionary<string, object> stop)
        {
            var status = Json.Str(stop, "status");
            if (status == "") return;
            int wait = 30;
            try { wait = Convert.ToInt32(Json.Get(stop, "wait") ?? 30); } catch { }
            var sw = Stopwatch.StartNew();
            bool asked = false;
            while (sw.Elapsed.TotalSeconds < wait)
            {
                try
                {
                    var st = Json.Parse(Web.Get(status, 3000));
                    if (!Equals(Json.Get(st, Json.Str(stop, "busy")), true)) return;
                    if (!asked && Json.Str(stop, "ask") != "") { asked = true; Web.Post(Json.Str(stop, "ask")); }
                }
                catch { return; }
                Thread.Sleep(700);
            }
        }

        // ---- פתיחת החלון של השירות ----

        public void Open()
        {
            try
            {
                var o = Json.Obj(d, "open");
                var url = Json.Str(o, "url");
                if (url != "") Process.Start(url);
                else { var f = FindFile(); if (f != null) using (Process.Start(new ProcessStartInfo(f) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(f) })) { } }
            }
            catch (Exception e) { Log.Add(Name + ": " + e.Message); }
        }

        // ---- הפעלה עם המחשב ----

        /// <summary>מעביר לכאן את ההפעלה האוטומטית שהשירות רשם לעצמו, כדי שלא יעלה פעמיים.</summary>
        public void TakeBoot()
        {
            try
            {
                if (BootRun != "")
                {
                    var v = Boot.RunValue(BootRun);
                    if (v != null) { settings.Taken["run:" + BootRun] = v; settings.Save(); Boot.SetRun(BootRun, null); Log.Add("ההפעלה של " + Name + " עם המחשב עברה לכאן"); }
                }
                if (BootFile != "")
                {
                    var f = Paths.Startup(BootFile);
                    if (File.Exists(f))
                    {
                        Directory.CreateDirectory(Paths.In("backup"));
                        File.Copy(f, Path.Combine(Paths.In("backup"), Path.GetFileName(f)), true);
                        settings.Taken["file:" + Path.GetFileName(f)] = true; settings.Save();
                        File.Delete(f);
                        Log.Add("ההפעלה של " + Name + " עם המחשב עברה לכאן");
                    }
                }
            }
            catch (Exception e) { Log.Add(Name + ": " + e.Message); }
        }

        public void GiveBackBoot()
        {
            try
            {
                if (BootRun != "" && settings.Taken.ContainsKey("run:" + BootRun)) Boot.SetRun(BootRun, settings.Taken["run:" + BootRun] as string);
                var f = BootFile == "" ? "" : Path.Combine(Paths.In("backup"), Path.GetFileName(BootFile));
                if (f != "" && File.Exists(f)) File.Copy(f, Paths.Startup(BootFile), true);
            }
            catch (Exception e) { Log.Add(Name + ": " + e.Message); }
            UndoBefore();
        }
    }

    static class Boot
    {
        const string Key = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        public const string Mine = "ControlCenter";

        public static string RunValue(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            using (var k = Registry.CurrentUser.OpenSubKey(Key)) return k == null ? null : k.GetValue(name) as string;
        }

        public static void SetRun(string name, string value)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (value != null) k.SetValue(name, value);
                else if (k.GetValue(name) != null) k.DeleteValue(name);
            }
        }

        public static void Apply(string mode)
        {
            try { SetRun(Mine, mode == "off" ? null : "\"" + Paths.Exe + "\" /boot"); }
            catch (Exception e) { Log.Add("רישום ההפעלה עם המחשב נכשל: " + e.Message); }
        }
    }

    static class Procs
    {
        static readonly Dictionary<string, string> cmds = new Dictionary<string, string>();
        static readonly int session = Process.GetCurrentProcess().SessionId;

        public static List<Process> Find(string exe, Regex cmd)
        {
            var r = new List<Process>();
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
            {
                try
                {
                    if (p.SessionId != session || p.HasExited) continue;
                    if (cmd == null || cmd.IsMatch(CommandLine(p))) r.Add(p);
                }
                catch { }
            }
            return r;
        }

        static string CommandLine(Process p)
        {
            var key = p.Id + "|" + p.StartTime.Ticks;
            lock (cmds)
            {
                string c;
                if (cmds.TryGetValue(key, out c)) return c;
                c = "";
                using (var s = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId=" + p.Id))
                using (var res = s.Get())
                    foreach (ManagementBaseObject o in res) c = o["CommandLine"] as string ?? "";
                if (cmds.Count > 500) cmds.Clear();
                if (c != "") cmds[key] = c;
                return c;
            }
        }

        public static void KillTree(Process p)
        {
            var kids = new List<Process>();
            try
            {
                var born = p.StartTime;
                using (var s = new ManagementObjectSearcher("SELECT ProcessId FROM Win32_Process WHERE ParentProcessId=" + p.Id))
                using (var res = s.Get())
                    foreach (ManagementBaseObject o in res)
                    {
                        var k = Process.GetProcessById(Convert.ToInt32(o["ProcessId"]));
                        if (k.StartTime >= born) kids.Add(k);   // מספרי תהליכים ממוחזרים: רק ילדים אמיתיים
                    }
            }
            catch { }
            try { p.Kill(); p.WaitForExit(3000); } catch { }
            foreach (var k in kids) try { if (!k.HasExited && k.ProcessName.ToLowerInvariant() == "powershell") k.Kill(); } catch { }
        }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint tid, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

        /// <summary>יציאה מסודרת של תוכנת חלונות: לולאת ההודעות מסתיימת, והתוכנה שומרת וסוגרת לבד.</summary>
        public static void Quit(int pid)
        {
            var tids = new HashSet<uint>();
            EnumWindows((h, l) => { uint p; uint t = GetWindowThreadProcessId(h, out p); if (p == pid) tids.Add(t); return true; }, IntPtr.Zero);
            foreach (var t in tids) PostThreadMessage(t, 0x0012, IntPtr.Zero, IntPtr.Zero);   // WM_QUIT
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);

        public static void CloseWindows(int pid)
        {
            EnumWindows((h, l) =>
            {
                uint p; GetWindowThreadProcessId(h, out p);
                if (p == pid)
                {
                    var c = new StringBuilder(64); GetClassName(h, c, 64);
                    if (c.ToString().StartsWith("Chrome_WidgetWin")) PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero);   // WM_CLOSE
                }
                return true;
            }, IntPtr.Zero);
        }
    }

    static class Web
    {
        static HttpWebRequest Req(string url, int timeout)
        {
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "ControlCenter";
            r.Timeout = timeout; r.ReadWriteTimeout = timeout;
            r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            if (url.StartsWith("http://127.0.0.1")) r.Proxy = null;
            return r;
        }

        public static byte[] Bytes(string url, int timeout)
        {
            using (var res = Req(url, timeout).GetResponse())
            using (var s = res.GetResponseStream())
            using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
        }

        public static string Get(string url, int timeout) { return Encoding.UTF8.GetString(Bytes(url, timeout)); }

        public static void Post(string url)
        {
            var r = Req(url, 5000);
            r.Method = "POST"; r.ContentLength = 0;
            using (r.GetResponse()) { }
        }
    }

    /// <summary>רשימת השירותים: מה שהגיע מגיטהאב, ואם אין — מה שארוז בתוך התוכנה.</summary>
    class Catalog
    {
        public readonly Settings Settings;
        public volatile List<Service> Services = new List<Service>();
        string current = "";

        public Catalog(Settings s) { Settings = s; }

        public static string Embedded(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
        }

        public static List<Service> Parse(string json, Settings s)
        {
            var d = Json.Parse(json);
            if (!Equals(Json.Get(d, "schema"), 1)) throw new FormatException("schema");
            var arr = Json.Get(d, "services") as object[];
            if (arr == null || arr.Length == 0) throw new FormatException("services");
            var list = arr.Select(o => new Service((Dictionary<string, object>)o, s)).ToList();
            if (list.Select(x => x.Id).Distinct().Count() != list.Count) throw new FormatException("duplicate id");
            return list;
        }

        public void Load()
        {
            var f = Paths.In("services.json");
            try { if (File.Exists(f)) { Use(File.ReadAllText(f, Encoding.UTF8)); return; } }
            catch (Exception e) { Log.Add("רשימת השירותים השמורה לא תקינה: " + e.Message); }
            Use(Embedded("services.json"));
        }

        void Use(string json) { Services = Parse(json, Settings); current = json; }

        /// <summary>רשימה חדשה מגיטהאב. רשימה לא תקינה נדחית, והקודמת נשארת.</summary>
        public bool TryUpdate(string json)
        {
            if (json == current) return false;
            Parse(json, Settings);
            if (Services.Any(x => x.Busy != Busy.None)) return false;   // בפעם הבאה
            Use(json);
            File.WriteAllText(Paths.In("services.json"), json, new UTF8Encoding(false));
            Log.Add("רשימת השירותים התעדכנה מגיטהאב");
            return true;
        }

        /// <summary>קולט שירותים: מעביר לכאן את ההפעלה שלהם עם המחשב. בפעם הראשונה, מה שרץ עכשיו נשאר דלוק.</summary>
        public void Adopt()
        {
            foreach (var s in Services)
            {
                s.Refresh();
                if (Settings.Known.Add(s.Id)) { if (s.Running) Settings.On.Add(s.Id); Settings.Save(); }
                s.TakeBoot();
            }
        }
    }
}
