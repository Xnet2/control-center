// מרכז השליטה — החלון, האייקון ליד השעון, ההתקנה והעדכון העצמי.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace ControlCenter
{
    static class Program
    {
        public const string Name = "מרכז השליטה";
        public const string Repo = "Xnet2/control-center";
        public static string Version
        {
            get { var v = Assembly.GetExecutingAssembly().GetName().Version; return v.ToString(3); }
        }
        public static App App;

        [STAThread]
        static int Main(string[] args)
        {
            Func<string, bool> has = a => args.Any(x => string.Equals(x, a, StringComparison.OrdinalIgnoreCase));
            if (args.Length >= 2 && args[0] == "/check") return Check(args[1]);
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            if (args.Length >= 2 && args[0] == "/shot") { new App().Shot(args[1], args.Length > 2 ? args[2] : ""); return 0; }

            if (args.Length >= 3 && args[0] == "/try") return Try(args[1], args[2]);

            bool updated = has("/updated");
            if (!Install.Here)
            {
                // הופעל מתיקיית ההורדות: מתקינים במקום קבוע וממשיכים משם
                try { Install.Run(); return 0; }
                catch (Exception e)
                {
                    Log.Add("ההתקנה נכשלה: " + e);
                    MessageBox.Show("ההתקנה לא הצליחה:\n" + e.Message, Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
                    return 1;
                }
            }
            bool mine;
            var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\ControlCenter-Show");
            var mutex = new Mutex(false, "Local\\ControlCenter");
            try { mine = mutex.WaitOne(updated ? 15000 : 0); } catch (AbandonedMutexException) { mine = true; }
            if (!mine) { if (!has("/boot")) show.Set(); return 0; }
            var up = Stopwatch.StartNew();
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                Log.Add("נפילה: " + e.ExceptionObject);
                // עולים מחדש לבד, אבל לא בלולאה
                if (up.Elapsed.TotalMinutes > 2) try { Process.Start(new ProcessStartInfo(Paths.Exe, "/updated") { UseShellExecute = true }); Environment.Exit(1); } catch { }
            };
            App = new App();
            App.Start(has("/boot"), has("/boot") || (updated && !has("/show")), show);
            try { mutex.ReleaseMutex(); } catch { }
            return 0;
        }

        /// <summary>מפעיל מנוע אחד לחצי דקה, בלי להתקין, וכותב מה קרה. עוצר קודם את התוכנה הישנה של אותו שירות.</summary>
        static int Try(string id, string file)
        {
            var e = new Catalog(new Settings()).Engines.First(x => x.Id == id);
            var sb = new StringBuilder();
            e.Start();
            for (int i = 0; i < 6 && e.Running; i++) { Thread.Sleep(5000); e.Poll(); sb.AppendLine(e.Running + " | " + e.Linked + " | " + e.Summary); }
            sb.AppendLine("error: " + e.Error);
            e.Stop();
            sb.AppendLine("stopped: " + !e.Running);
            File.WriteAllText(file, sb.ToString(), Encoding.UTF8);
            return 0;
        }

        /// <summary>בדיקה של הבנייה: הקבצים הארוזים קיימים ו-services.json תקין.</summary>
        static int Check(string file)
        {
            try
            {
                if (new Catalog(new Settings()).Engines.Count != 4) throw new Exception("engines");
                foreach (var r in new[] { "engines.zip", "Main.xaml", "app.ico" }) using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(r)) if (s == null) throw new Exception(r);
                File.WriteAllText(file, "OK"); return 0;
            }
            catch (Exception e) { File.WriteAllText(file, e.Message); return 1; }
        }
    }

    // ---------------------------------------------------------------- התקנה

    static class Install
    {
        public static bool Here
        {
            get { return string.Equals(Path.GetFullPath(Assembly.GetExecutingAssembly().Location), Path.GetFullPath(Paths.Exe), StringComparison.OrdinalIgnoreCase); }
        }

        static string Link(Environment.SpecialFolder f) { return Path.Combine(Environment.GetFolderPath(f), Program.Name + ".lnk"); }

        public static void Run()
        {
            Directory.CreateDirectory(Paths.Home);
            Swap(Assembly.GetExecutingAssembly().Location, true);
            Shortcut(Link(Environment.SpecialFolder.DesktopDirectory));
            Shortcut(Link(Environment.SpecialFolder.Programs));
            // אם גרסה קודמת רצה: סוגרים אותה. השירותים יעלו מיד מהגרסה החדשה
            foreach (var p in Process.GetProcessesByName("ControlCenter"))
                try
                {
                    if (p.Id == Process.GetCurrentProcess().Id) continue;
                    if (p.MainModule.FileName.StartsWith(Paths.Home, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); }
                }
                catch { }
            using (Process.Start(new ProcessStartInfo(Paths.Exe, "/updated /show") { UseShellExecute = true })) { }
        }

        /// <summary>מחליף את הקובץ המותקן. אפשר גם כשהוא רץ: קודם משנים לו את השם.</summary>
        public static void Swap(string from, bool copy)
        {
            var old = Paths.Exe + ".old";
            try { if (File.Exists(old)) File.Delete(old); } catch { old = Paths.Exe + "." + DateTime.Now.Ticks + ".old"; }
            bool had = File.Exists(Paths.Exe);
            if (had) File.Move(Paths.Exe, old);
            try { if (copy) File.Copy(from, Paths.Exe); else File.Move(from, Paths.Exe); }
            catch { if (had && !File.Exists(Paths.Exe)) File.Move(old, Paths.Exe); throw; }
        }

        public static void CleanOld()
        {
            try { foreach (var f in Directory.GetFiles(Paths.Home, "*.old")) try { File.Delete(f); } catch { } } catch { }
        }

        public static void Remove()
        {
            Boot.Apply("off");
            foreach (var f in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs })
                try { File.Delete(Link(f)); } catch { }
            // התיקייה נמחקת אחרי שהתוכנה נסגרת
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"%LOCALAPPDATA%\\ControlCenter\"") {
                UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetTempPath() });
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath(IntPtr a, int b, IntPtr c, uint d); void GetIDList(out IntPtr a); void SetIDList(IntPtr a);
            void GetDescription(IntPtr a, int b); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string a);
            void GetWorkingDirectory(IntPtr a, int b); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string a);
            void GetArguments(IntPtr a, int b); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string a);
            void GetHotkey(out short a); void SetHotkey(short a); void GetShowCmd(out int a); void SetShowCmd(int a);
            void GetIconLocation(IntPtr a, int b, out int c); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string a, int b);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string a, uint b); void Resolve(IntPtr a, uint b);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string a);
        }

        static void Shortcut(string file)
        {
            try
            {
                var l = (IShellLinkW)new ShellLink();
                l.SetPath(Paths.Exe); l.SetWorkingDirectory(Paths.Home); l.SetIconLocation(Paths.Exe, 0);
                ((IPersistFile)l).Save(file, true);
            }
            catch (Exception e) { Log.Add("יצירת הקיצור נכשלה: " + e.Message); }
        }
    }

    // ---------------------------------------------------------------- עדכון

    class Updater
    {
        readonly App app;
        public string Ready = "";      // גרסה שהורדה ומחכה להחלפה
        public string State = "";
        int running;
        static string NewExe { get { return Paths.In("new.exe"); } }

        public Updater(App a) { app = a; }

        public void Check(bool manual)
        {
            if (Interlocked.Exchange(ref running, 1) == 1) return;
            Task.Factory.StartNew(() =>
            {
                bool ok = true;
                State = "בודק…"; app.Dirty();
                try { CheckExe(manual); }
                catch (Exception e) { ok = false; Log.Add("בדיקת גרסה חדשה נכשלה: " + e.Message); }
                State = ok ? "מעודכן" : "אין חיבור לעדכונים";
                Interlocked.Exchange(ref running, 0);
                app.Dirty();
                if (Ready != "") app.Ui(() => app.UpdateReady());
            }, TaskCreationOptions.LongRunning);
        }

        void CheckExe(bool manual)
        {
            if (Ready != "") return;
            var d = Json.Parse(Web.Get("https://api.github.com/repos/" + Program.Repo + "/releases/latest", 20000));
            var tag = Json.Str(d, "tag_name").TrimStart('v');
            Version latest;
            if (!Version.TryParse(tag, out latest) || latest <= Version.Parse(Program.Version)) return;
            // גרסה שכבר הוחלפה ובכל זאת לא תפסה: לא נכנסים ללולאה, רק בבקשה מפורשת
            if (!manual && app.Set.TriedUpdate == tag) return;
            var assets = (Json.Get(d, "assets") as object[] ?? new object[0]).OfType<Dictionary<string, object>>().ToList();
            // מי שכבר יש לו Node מתאים מוריד קובץ קטן; אחרת את הקובץ המלא
            var small = Payload.HasNode ? "ControlCenter-update-node" + Payload.NodeVersion + ".exe" : "";
            var asset = assets.FirstOrDefault(a => Json.Str(a, "name") == small) ?? assets.FirstOrDefault(a => Json.Str(a, "name") == "ControlCenter.exe");
            var digest = Json.Str(asset, "digest");
            if (asset == null || !digest.StartsWith("sha256:")) throw new Exception("הקובץ של גרסה " + tag + " חסר");
            var bytes = Web.Bytes(Json.Str(asset, "browser_download_url"), 120000);
            string sum;
            using (var h = SHA256.Create()) sum = BitConverter.ToString(h.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            if (sum != digest.Substring(7).ToLowerInvariant()) throw new Exception("הקובץ שירד לא תקין");
            File.WriteAllBytes(NewExe, bytes);
            Ready = tag;
            Log.Add("ירדה גרסה " + tag);
        }

        /// <summary>מחליף את התוכנה ומפעיל אותה מחדש. השירותים נעצרים לרגע ועולים מיד בגרסה החדשה. לא לקרוא מלולאת החלון.</summary>
        public void Apply(bool show)
        {
            bool stopped = false;
            try
            {
                app.Set.TriedUpdate = Ready; app.Set.Save();
                stopped = true; app.StopAll();
                Install.Swap(NewExe, false);
                Log.Add("עובר לגרסה " + Ready);
                using (Process.Start(new ProcessStartInfo(Paths.Exe, show ? "/updated /show" : "/updated") { UseShellExecute = true })) { }
                app.Quit();
            }
            catch (Exception e) { Ready = ""; Log.Add("ההחלפה לגרסה החדשה נכשלה: " + e.Message); app.Dirty(); if (stopped) app.StartOn(); }
        }
    }

}
