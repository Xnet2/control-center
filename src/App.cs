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
            get { var v = Assembly.GetExecutingAssembly().GetName().Version; return v.Build > 0 ? v.ToString(3) : v.ToString(2); }
        }
        public static App App;

        [STAThread]
        static int Main(string[] args)
        {
            Func<string, bool> has = a => args.Any(x => string.Equals(x, a, StringComparison.OrdinalIgnoreCase));
            if (args.Length >= 2 && args[0] == "/check") return Check(args[1]);
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            if (args.Length >= 2 && args[0] == "/shot") { new App(true).Shot(args[1], args.Length > 2 ? args[2] : ""); return 0; }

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
            App = new App(false);
            App.Start(has("/boot"), has("/boot") || (updated && !has("/show")), show);
            try { mutex.ReleaseMutex(); } catch { }
            return 0;
        }

        /// <summary>בדיקת תקינות של services.json (רצה גם בגיטהאב לפני כל פרסום).</summary>
        static int Check(string file)
        {
            try { Catalog.Parse(File.ReadAllText(file, Encoding.UTF8), new Settings()); File.WriteAllText(file + ".check", "OK"); return 0; }
            catch (Exception e) { File.WriteAllText(file + ".check", e.Message); return 1; }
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
            // אם גרסה קודמת רצה: סוגרים אותה (השירותים עצמם ממשיכים לרוץ)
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
                try
                {
                    var json = Web.Get("https://raw.githubusercontent.com/" + Program.Repo + "/main/services.json?t=" + DateTime.UtcNow.Ticks, 20000);
                    if (app.Cat.TryUpdate(json)) { app.Cat.Adopt(); app.Rebuild(); }
                    FetchIcons();
                }
                catch (Exception e) { ok = false; Log.Add("עדכון רשימת השירותים נכשל: " + e.Message); }
                try { CheckExe(manual); }
                catch (Exception e) { ok = false; Log.Add("בדיקת גרסה חדשה נכשלה: " + e.Message); }
                State = ok ? "מעודכן" : "אין חיבור לעדכונים";
                Interlocked.Exchange(ref running, 0);
                app.Dirty();
                if (Ready != "") app.Ui(() => app.UpdateReady());
            }, TaskCreationOptions.LongRunning);
        }

        void FetchIcons()
        {
            foreach (var s in app.Cat.Services)
            {
                if (s.Icon == "" || s.Icon != Path.GetFileName(s.Icon) || !s.Icon.EndsWith(".png") || App.HasIcon(s.Icon)) continue;
                try
                {
                    Directory.CreateDirectory(Paths.In("icons"));
                    File.WriteAllBytes(Path.Combine(Paths.In("icons"), s.Icon), Web.Bytes("https://raw.githubusercontent.com/" + Program.Repo + "/main/icons/" + s.Icon, 20000));
                    app.Rebuild();
                }
                catch (Exception e) { Log.Add("האייקון " + s.Icon + " לא ירד: " + e.Message); }
            }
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
            var asset = (Json.Get(d, "assets") as object[] ?? new object[0]).OfType<Dictionary<string, object>>().FirstOrDefault(a => Json.Str(a, "name") == "ControlCenter.exe");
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

        /// <summary>מחליף את התוכנה ומפעיל אותה מחדש. השירותים ממשיכים לרוץ בלי הפסקה.</summary>
        public void Apply(bool show)
        {
            try
            {
                app.Set.TriedUpdate = Ready; app.Set.Save();
                Install.Swap(NewExe, false);
                Log.Add("עובר לגרסה " + Ready);
                using (Process.Start(new ProcessStartInfo(Paths.Exe, show ? "/updated /show" : "/updated") { UseShellExecute = true })) { }
                app.Quit();
            }
            catch (Exception e) { Ready = ""; Log.Add("ההחלפה לגרסה החדשה נכשלה: " + e.Message); app.Dirty(); }
        }
    }

    // ---------------------------------------------------------------- החלון והאייקון

    class App
    {
        public readonly Settings Set;
        public readonly Catalog Cat;
        readonly Application wpf = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        readonly Updater updater;
        readonly Window win;
        readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
        WF.NotifyIcon tray;
        bool loading;
        static FontFamily Rubik;

        class Row { public CheckBox Switch; public TextBlock Status; public Ellipse2 Dot; public Button Open; }
        class Ellipse2 : Border { public Ellipse2() { Width = Height = 8; CornerRadius = new CornerRadius(4); Margin = new Thickness(0, 1, 6, 0); VerticalAlignment = VerticalAlignment.Center; } }

        public App(bool shot)
        {
            Set = Settings.Load();
            Cat = new Catalog(Set);
            Cat.Load();
            updater = new Updater(this);
            wpf.DispatcherUnhandledException += (s, e) => { Log.Add("תקלה: " + e.Exception); e.Handled = true; };
            Rubik = new FontFamily(new Uri("pack://application:,,,/"), "./fonts/#Rubik");
            win = (Window)XamlReader.Parse(Catalog.Embedded("Main.xaml"));
            win.FontFamily = Rubik;
            win.Icon = Img("app.png");
            E<Image>("Logo").Source = Img("app.png");
            E<Button>("CloseBtn").Click += (s, e) => win.Hide();
            E<DockPanel>("Head").MouseLeftButtonDown += (s, e) => { try { win.DragMove(); } catch { } };
            win.KeyDown += (s, e) => { if (e.Key == Key.Escape) win.Hide(); };
            win.Closing += (s, e) => { e.Cancel = true; win.Hide(); };
            E<Button>("AllOn").Click += (s, e) => All(true);
            E<Button>("AllOff").Click += (s, e) => All(false);
            BootRadio("BootAuto", "auto"); BootRadio("BootAsk", "ask"); BootRadio("BootOff", "off");
            E<Button>("MoreBtn").Click += (s, e) => { var m = E<StackPanel>("More"); m.Visibility = m.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; };
            E<Button>("CheckBtn").Click += (s, e) => updater.Check(true);
            E<Button>("UpdateBtn").Click += (s, e) => updater.Apply(true);
            E<Button>("RemoveBtn").Click += (s, e) => Remove();
            win.SizeChanged += (s, e) => { if (win.IsVisible && !placedByUser) Place(); };
            win.LocationChanged += (s, e) => { if (Mouse.LeftButton == MouseButtonState.Pressed) placedByUser = true; };
            BuildRows();
        }

        bool placedByUser;
        T E<T>(string n) where T : class { return win.FindName(n) as T; }
        public void Ui(Action a) { win.Dispatcher.BeginInvoke(a); }
        public void Dirty() { Ui(Render); }
        public void Rebuild() { Ui(() => { BuildRows(); Render(); }); }

        static Stream Res(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }
        public static bool HasIcon(string n) { return Assembly.GetExecutingAssembly().GetManifestResourceNames().Contains("icons/" + n) || File.Exists(Path.Combine(Paths.In("icons"), n)); }

        static ImageSource Img(string res)
        {
            try
            {
                using (var s = Res(res) ?? (File.Exists(Path.Combine(Paths.Home, res)) ? File.OpenRead(Path.Combine(Paths.Home, res)) : null))
                {
                    if (s == null) return null;
                    var b = new BitmapImage();
                    b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = s; b.EndInit(); b.Freeze();
                    return b;
                }
            }
            catch { return null; }
        }

        static Brush C(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }

        // ---- שורות השירותים ----

        void BuildRows()
        {
            var list = E<StackPanel>("List");
            list.Children.Clear(); rows.Clear();
            foreach (var svc in Cat.Services)
            {
                var s = svc;
                var r = new Row();
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var img = new Image { Source = Img("icons/" + Path.GetFileName(s.Icon)), Width = 42, Height = 42, FlowDirection = FlowDirection.LeftToRight };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                img.Clip = new RectangleGeometry(new Rect(0, 0, 42, 42), 10, 10);
                g.Children.Add(img);
                var t = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                t.Children.Add(new TextBlock { Text = s.Name, FontSize = 16, FontWeight = FontWeights.Bold });
                t.Children.Add(new TextBlock { Text = s.About, FontSize = 13, Foreground = C("#69718A"), TextWrapping = TextWrapping.Wrap });
                r.Dot = new Ellipse2();
                r.Status = new TextBlock { FontSize = 13 };
                var st = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
                st.Children.Add(r.Dot); st.Children.Add(r.Status);
                t.Children.Add(st);
                Grid.SetColumn(t, 1); g.Children.Add(t);
                r.Open = new Button { Style = (Style)win.Resources["Link"], Content = "פתיחה", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                AutomationProperties.SetName(r.Open, "פתיחת החלון של " + s.Name);
                r.Open.Click += (o, e) => Task.Factory.StartNew(s.Open);
                Grid.SetColumn(r.Open, 2); g.Children.Add(r.Open);
                r.Switch = new CheckBox { Style = (Style)win.Resources["Switch"], VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(r.Switch, s.Name);
                r.Switch.Checked += (o, e) => { if (!loading) Toggle(s, true); };
                r.Switch.Unchecked += (o, e) => { if (!loading) Toggle(s, false); };
                Grid.SetColumn(r.Switch, 3); g.Children.Add(r.Switch);
                list.Children.Add(new Border { Background = Brushes.White, CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 11, 12, 11), Margin = new Thickness(0, 0, 0, 8), Child = g });
                rows[s.Id] = r;
            }
        }

        void Render()
        {
            foreach (var s in Cat.Services)
            {
                Row r;
                if (!rows.TryGetValue(s.Id, out r)) continue;
                bool on = s.Busy == Busy.Starting || (s.Running && s.Busy == Busy.None);
                loading = true; r.Switch.IsChecked = on; loading = false;
                r.Switch.IsEnabled = s.Busy == Busy.None && (s.Installed || s.Running);
                r.Open.Visibility = s.CanOpen && s.Running && s.Busy == Busy.None ? Visibility.Visible : Visibility.Collapsed;
                string text, color;
                if (s.Busy == Busy.Starting) { text = "מפעיל…"; color = "#C77700"; }
                else if (s.Busy == Busy.Stopping) { text = "עוצר…"; color = "#C77700"; }
                else if (s.Error != "") { text = s.Error; color = "#B3261E"; }
                else if (s.Running) { text = "פועל"; color = "#17803F"; }
                else if (!s.Installed) { text = "לא מותקן במחשב הזה"; color = "#7B839B"; }
                else { text = "מנותק"; color = "#7B839B"; }
                r.Status.Text = text; r.Status.Foreground = C(color); r.Dot.Background = C(color);
            }
            int n = Cat.Services.Count(x => x.Running), all = Cat.Services.Count;
            var sum = n == 0 ? "כל השירותים מנותקים" : n == all ? "כל השירותים פועלים" : n + " מתוך " + all + " פועלים";
            E<TextBlock>("Sum").Text = sum;
            bool busy = Cat.Services.Any(x => x.Busy != Busy.None);
            E<Button>("AllOn").IsEnabled = !busy && Cat.Services.Any(x => x.Installed && !x.Running);
            E<Button>("AllOff").IsEnabled = !busy && n > 0;
            if (tray != null) tray.Text = Program.Name + " — " + sum;

            loading = true;
            E<RadioButton>("BootAuto").IsChecked = Set.Boot == "auto";
            E<RadioButton>("BootAsk").IsChecked = Set.Boot == "ask";
            E<RadioButton>("BootOff").IsChecked = Set.Boot == "off";
            loading = false;
            var names = OnNames();
            E<TextBlock>("BootText").Text = Set.Boot == "off" ? "שום שירות לא יעלה לבד. מפעילים מכאן."
                : names == "" ? "כרגע אין שירות שיעלה. מה שתדליק כאן יעלה גם בפעם הבאה."
                : (Set.Boot == "ask" ? "תופיע שאלה, ואם תאשר יעלו: " : "יעלו לבד: ") + names + ".";
            E<TextBlock>("Ver").Text = "גרסה " + Program.Version + (updater.State == "" ? "" : " · " + updater.State);
            E<Border>("UpdateBar").Visibility = updater.Ready == "" ? Visibility.Collapsed : Visibility.Visible;
            E<TextBlock>("UpdateText").Text = "יש גרסה חדשה: " + updater.Ready;
        }

        string OnNames() { return string.Join(", ", Cat.Services.Where(s => Set.On.Contains(s.Id)).Select(s => s.Name + "\u200F")); }

        // ---- פעולות ----

        void BootRadio(string name, string mode)
        {
            E<RadioButton>(name).Checked += (s, e) => { if (loading) return; Set.Boot = mode; Set.Save(); Boot.Apply(mode); Render(); };
        }

        void Toggle(Service s, bool on)
        {
            if (on) Set.On.Add(s.Id); else Set.On.Remove(s.Id);
            Set.Save();
            s.Busy = on ? Busy.Starting : Busy.Stopping;
            Render();
            Task.Factory.StartNew(() => { if (on) s.Start(); else s.Stop(); Dirty(); }, TaskCreationOptions.LongRunning);
        }

        void All(bool on)
        {
            foreach (var s in Cat.Services.Where(x => x.Busy == Busy.None && (on ? x.Installed && !x.Running : x.Running)).ToList()) Toggle(s, on);
        }

        void Remove()
        {
            if (!Ask("להסיר את מרכז השליטה?", "השירותים שפועלים עכשיו ימשיכו לפעול, וכל אחד יחזור לעלות עם המחשב בנפרד, כמו קודם.", "הסרה", "ביטול", false)) return;
            foreach (var s in Cat.Services) s.GiveBackBoot();
            Install.Remove();
            Quit();
        }

        public void Quit() { Ui(() => { if (tray != null) { tray.Visible = false; tray.Dispose(); } wpf.Shutdown(); }); }

        public void UpdateReady()
        {
            // כשהחלון סגור מתעדכנים לבד; כשהוא פתוח מציגים כפתור
            if (updater.Ready == "" || Cat.Services.Any(x => x.Busy != Busy.None)) { Render(); return; }
            if (win.IsVisible) Render(); else updater.Apply(false);
        }

        // ---- הפעלה ----

        public void Start(bool boot, bool hidden, EventWaitHandle show)
        {
            Install.CleanOld();
            if (boot && Set.Boot == "off") return;
            if (boot && Set.Boot == "ask")
            {
                var names = OnNames();
                if (!Ask("להפעיל את השירותים?", names == "" ? "מרכז השליטה יעלה ליד השעון." : "יופעלו: " + names + ".", "הפעלה", "לא עכשיו", true)) return;
            }
            Boot.Apply(Set.Boot);

            tray = new WF.NotifyIcon { Text = Program.Name, Visible = true };
            using (var s = Res("app.ico")) tray.Icon = new System.Drawing.Icon(s, WF.SystemInformation.SmallIconSize);
            tray.MouseUp += (s, e) =>
            {
                if (e.Button == WF.MouseButtons.Left) { if (win.IsVisible && win.IsActive) win.Hide(); else ShowWin(); }
                else if (e.Button == WF.MouseButtons.Right) Menu();
            };

            new Thread(() => { while (true) { show.WaitOne(); Ui(ShowWin); } }) { IsBackground = true }.Start();
            new Thread(() =>
            {
                try { Cat.Adopt(); } catch (Exception e) { Log.Add(e.ToString()); }
                Dirty();
                if (boot)
                    foreach (var x in Cat.Services.Where(x => Set.On.Contains(x.Id) && x.Installed && !x.Running)) { x.Busy = Busy.Starting; Dirty(); x.Start(); Dirty(); }
                updater.Check(false);
                var last = Stopwatch.StartNew();
                while (true)
                {
                    Thread.Sleep(visible ? 2000 : 6000);
                    try { foreach (var x in Cat.Services) if (x.Busy == Busy.None) x.Refresh(); } catch (Exception e) { Log.Add(e.Message); }
                    Dirty();
                    if (last.Elapsed.TotalHours >= 3) { last.Restart(); updater.Check(false); }
                }
            }) { IsBackground = true }.Start();
            win.IsVisibleChanged += (s, e) => visible = win.IsVisible;
            Render();
            if (!hidden) ShowWin();
            wpf.Run();
        }
        volatile bool visible;

        void ShowWin()
        {
            placedByUser = false;
            Render();
            win.Show();
            win.UpdateLayout();
            Place();
            win.Activate();
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        struct RECT { public int L, T, R, B; }

        /// <summary>החלון נפתח בצד של השעון (ב-Windows בעברית השעון בצד שמאל).</summary>
        void Place()
        {
            var a = SystemParameters.WorkArea;
            bool left = false;
            RECT r;
            var n = FindWindowEx(FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null), IntPtr.Zero, "TrayNotifyWnd", null);
            if (n != IntPtr.Zero && GetWindowRect(n, out r)) left = (r.L + r.R) / 2 < WF.Screen.PrimaryScreen.Bounds.Width / 2;
            win.Left = left ? a.Left : a.Right - win.ActualWidth;
            win.Top = Math.Max(a.Top, a.Bottom - win.ActualHeight);
        }

        void Menu()
        {
            var m = new ContextMenu { FlowDirection = FlowDirection.RightToLeft, FontFamily = Rubik, FontSize = 14, Placement = PlacementMode.MousePoint };
            Action<string, Action, bool, bool> add = (t, a, en, ch) =>
            {
                var i = new MenuItem { Header = t, IsEnabled = en, IsChecked = ch, Padding = new Thickness(6, 5, 6, 5) };
                i.Click += (s, e) => a();
                m.Items.Add(i);
            };
            add("פתיחת מרכז השליטה", ShowWin, true, false);
            m.Items.Add(new Separator());
            foreach (var svc in Cat.Services) { var s = svc; add(s.Name, () => Toggle(s, !s.Running), s.Busy == Busy.None && (s.Installed || s.Running), s.Running); }
            m.Items.Add(new Separator());
            add("להפעיל הכול", () => All(true), Cat.Services.Any(x => x.Installed && !x.Running), false);
            add("לנתק הכול", () => All(false), Cat.Services.Any(x => x.Running), false);
            m.Items.Add(new Separator());
            add("יציאה (השירותים ימשיכו לפעול)", Quit, true, false);
            m.Opened += (s, e) => { var h = PresentationSource.FromVisual(m) as HwndSource; if (h != null) SetForegroundWindow(h.Handle); };
            m.IsOpen = true;
        }

        // ---- חלונית שאלה ----

        Window AskWindow(string title, string body, string yes, string no, Action<bool> done)
        {
            var w = new Window { Title = Program.Name, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.None,
                AllowsTransparency = true, Background = Brushes.Transparent, FlowDirection = FlowDirection.RightToLeft, FontFamily = Rubik, Icon = win.Icon,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Foreground = C("#1D2130"), UseLayoutRounding = true };
            TextOptions.SetTextFormattingMode(w, TextFormattingMode.Display);
            var p = new StackPanel { Margin = new Thickness(26, 24, 26, 22) };
            p.Children.Add(new Image { Source = Img("app.png"), Width = 60, Height = 60 });
            p.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 6) });
            p.Children.Add(new TextBlock { Text = body, FontSize = 14.5, Foreground = C("#69718A"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
            var g = new UniformGrid { Rows = 1, Margin = new Thickness(-5, 20, -5, 0) };
            var y = new Button { Content = yes, Style = (Style)win.Resources["Main"], Margin = new Thickness(5, 0, 5, 0), IsDefault = true };
            var n = new Button { Content = no, Style = (Style)win.Resources["Btn"], Margin = new Thickness(5, 0, 5, 0), IsCancel = true };
            y.Click += (s, e) => done(true);
            n.Click += (s, e) => done(false);
            g.Children.Add(y); g.Children.Add(n);
            p.Children.Add(g);
            w.Content = new Border { Margin = new Thickness(14), CornerRadius = new CornerRadius(20), Background = Brushes.White, Child = p,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.25 } };
            return w;
        }

        bool Ask(string title, string body, string yes, string no, bool top)
        {
            bool r = false;
            Window w = null;
            w = AskWindow(title, body, yes, no, v => { r = v; w.Close(); });
            w.Topmost = top;
            w.Loaded += (s, e) => w.Activate();
            w.ShowDialog();
            return r;
        }

        // ---- צילום לבדיקה: ‎/shot out.png [ask|more]‎ ----

        public void Shot(string file, string what)
        {
            foreach (var s in Cat.Services) s.Refresh();
            var w = win;
            if (what == "ask") w = AskWindow("להפעיל את השירותים?", "יופעלו: " + string.Join(", ", Cat.Services.Select(s => s.Name + "\u200F")) + ".", "הפעלה", "לא עכשיו", v => { });
            if (what == "more") E<StackPanel>("More").Visibility = Visibility.Visible;
            Render();
            w.ShowInTaskbar = false; w.ShowActivated = false; w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -5000; w.Top = 0;
            w.Show(); w.UpdateLayout();
            w.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            var b = new RenderTargetBitmap((int)(w.ActualWidth * 1.5), (int)(w.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            b.Render(w);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b));
            using (var f = File.Create(file)) enc.Save(f);
        }
    }
}
