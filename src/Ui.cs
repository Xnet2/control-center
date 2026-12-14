// מרכז השליטה — החלון הראשי: רשימת השירותים, האייקון ליד השעון וההפעלה עם המחשב.
// המסך של כל שירות נמצא ב-Pages.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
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
    partial class App
    {
        public readonly Settings Set;
        public readonly Catalog Cat;
        readonly Application wpf = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        readonly Updater updater;
        readonly Window win;
        readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
        readonly Dictionary<string, Page> pages = new Dictionary<string, Page>();
        Page page;                  // המסך הפתוח; null = הרשימה הראשית
        WF.NotifyIcon tray;
        bool loading, placedByUser;
        volatile bool visible;
        int dirty;
        static FontFamily Rubik;

        const string Green = "#17803F", Amber = "#B86E00", Red = "#B3261E", Gray = "#7B839B", Sub = "#69718A", Accent = "#5B4FE9", Ink = "#1D2130";

        class Row { public CheckBox Switch; public TextBlock Status; public Dot Dot; }
        class Dot : Border
        {
            public Dot() { Width = Height = 8; CornerRadius = new CornerRadius(4); Margin = new Thickness(0, 1, 6, 0); VerticalAlignment = VerticalAlignment.Center; }
        }

        public App()
        {
            Set = Settings.Load();
            Cat = new Catalog(Set);
            updater = new Updater(this);
            wpf.DispatcherUnhandledException += (s, e) => { Log.Add("תקלה: " + e.Exception); e.Handled = true; };
            Rubik = new FontFamily(new Uri("pack://application:,,,/"), "./fonts/#Rubik");
            win = (Window)XamlReader.Parse(Catalog.Embedded("Main.xaml"));
            win.FontFamily = Rubik;
            win.Icon = Img("app.png");
            El<Button>("CloseBtn").Click += (s, e) => win.Hide();
            El<Button>("BackBtn").Click += (s, e) => Home();
            El<DockPanel>("Head").MouseLeftButtonDown += (s, e) => { try { win.DragMove(); placedByUser = true; } catch { } };
            win.KeyDown += (s, e) => { if (e.Key == Key.Escape) { if (page != null) Home(); else win.Hide(); } };
            win.Closing += (s, e) => { e.Cancel = true; win.Hide(); };
            win.IsVisibleChanged += (s, e) => visible = win.IsVisible;
            El<Button>("AllOn").Click += (s, e) => All(true);
            El<Button>("AllOff").Click += (s, e) => All(false);
            BootRadio("BootAuto", "auto"); BootRadio("BootAsk", "ask"); BootRadio("BootOff", "off");
            El<Button>("MoreBtn").Click += (s, e) => { var m = El<StackPanel>("More"); m.Visibility = m.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; };
            El<Button>("CheckBtn").Click += (s, e) => updater.Check(true);
            El<Button>("UpdateBtn").Click += (s, e) =>
            {
                if (Cat.Engines.Any(x => x.Working)) Ask("רגע, יש העתקה לנגן", "אפשר לעדכן כשההעתקה תסתיים.", "הבנתי", null, false);
                else Bg(() => updater.Apply(true));
            };
            El<Button>("RemoveBtn").Click += (s, e) => Remove();
            win.SizeChanged += (s, e) => { if (win.IsVisible && !placedByUser) Place(); };
            foreach (var x in Cat.Engines)
            {
                var en = x;
                BuildRow(en);
                pages[en.Id] = BuildPage(en);
                en.Changed = Dirty;
                en.Attention = () => Ui(() => { Open(en); ShowWin(); });
            }
            Header();
        }

        // ---- עזרים ----

        T El<T>(string n) where T : class { return win.FindName(n) as T; }
        public void Ui(Action a) { win.Dispatcher.BeginInvoke(a); }
        /// <summary>מבקש ציור מחדש. הרבה בקשות רצופות מתאחדות לאחת.</summary>
        public void Dirty() { if (Interlocked.Exchange(ref dirty, 1) == 0) Ui(() => { Interlocked.Exchange(ref dirty, 0); Render(); }); }
        static void Bg(Action a)
        {
            Task.Factory.StartNew(() => { try { a(); } catch (Exception e) { Log.Add(e.Message); } }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        static Stream Res(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

        static readonly Dictionary<string, ImageSource> images = new Dictionary<string, ImageSource>();
        static ImageSource Img(string res)
        {
            ImageSource known;
            if (images.TryGetValue(res, out known)) return known;
            using (var s = Res(res))
            {
                if (s == null) return null;
                var b = new BitmapImage();
                b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = s; b.EndInit(); b.Freeze();
                return images[res] = b;
            }
        }

        static readonly Dictionary<string, Brush> brushes = new Dictionary<string, Brush>();
        static Brush C(string hex)
        {
            Brush b;
            if (!brushes.TryGetValue(hex, out b)) { b = (Brush)new BrushConverter().ConvertFromString(hex); b.Freeze(); brushes[hex] = b; }
            return b;
        }

        static TextBlock Txt(string t, double size = 14, bool bold = false, string color = null)
        {
            var x = new TextBlock { Text = t, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            if (bold) x.FontWeight = FontWeights.Bold;
            if (color != null) x.Foreground = C(color);
            return x;
        }

        Button Btn(string text, string style, Action click)
        {
            var b = new Button { Content = text, Style = (Style)win.Resources[style] };
            b.Click += (s, e) => click();
            return b;
        }

        // ---- הרשימה הראשית ----

        CheckBox Switch(Engine e)
        {
            var c = new CheckBox { Style = (Style)win.Resources["Switch"], VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(c, e.Name);
            c.Checked += (o, a) => { if (!loading) Toggle(e, true); };
            c.Unchecked += (o, a) => { if (!loading) Toggle(e, false); };
            return c;
        }

        void BuildRow(Engine e)
        {
            var r = new Row { Dot = new Dot(), Status = Txt("", 13), Switch = Switch(e) };
            var img = new Image { Source = Img("icons/" + e.Icon), Width = 42, Height = 42, FlowDirection = FlowDirection.LeftToRight, Clip = new RectangleGeometry(new Rect(0, 0, 42, 42), 10, 10) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var t = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            t.Children.Add(Txt(e.Name, 16, true));
            t.Children.Add(Txt(e.About, 13, false, Sub));
            var st = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
            st.Children.Add(r.Dot); st.Children.Add(r.Status);
            t.Children.Add(st);
            var inner = new DockPanel { Background = Brushes.Transparent };
            inner.Children.Add(img);
            var go = Txt("›", 22, false, Gray);
            DockPanel.SetDock(go, Dock.Right);
            go.Margin = new Thickness(0, 0, 10, 0);
            inner.Children.Add(go); inner.Children.Add(t);
            // לחיצה על השורה פותחת את המסך של השירות
            var open = new Button { Style = (Style)win.Resources["Plain"], Content = inner };
            AutomationProperties.SetName(open, "פתיחת " + e.Name);
            open.Click += (s, a) => Open(e);
            var d = new DockPanel();
            DockPanel.SetDock(r.Switch, Dock.Right);
            d.Children.Add(r.Switch); d.Children.Add(open);
            El<StackPanel>("List").Children.Add(new Border { Background = Brushes.White, CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 11, 12, 11), Margin = new Thickness(0, 0, 0, 8), Child = d });
            rows[e.Id] = r;
        }

        void Open(Engine e)
        {
            page = pages[e.Id];
            var b = El<StackPanel>("PageBox");
            b.Children.Clear(); b.Children.Add(page.Body);
            b.Visibility = Visibility.Visible;
            El<StackPanel>("HomeBox").Visibility = Visibility.Collapsed;
            El<ScrollViewer>("Scroll").ScrollToTop();
            Header();
            if (page.Opened != null && e.Running) page.Opened();
            Render();
        }

        void Home()
        {
            page = null;
            El<StackPanel>("PageBox").Children.Clear();
            El<StackPanel>("PageBox").Visibility = Visibility.Collapsed;
            El<StackPanel>("HomeBox").Visibility = Visibility.Visible;
            El<ScrollViewer>("Scroll").ScrollToTop();
            Header(); Render();
        }

        void Header()
        {
            El<Image>("Logo").Source = page == null ? Img("app.png") : Img("icons/" + page.E.Icon);
            El<TextBlock>("Title").Text = page == null ? Program.Name : page.E.Name;
            El<Button>("BackBtn").Visibility = page == null ? Visibility.Collapsed : Visibility.Visible;
        }

        static void State(Engine e, Dot dot, TextBlock t)
        {
            string text, color;
            if (e.Busy == Busy.Starting) { text = "מפעיל…"; color = Amber; }
            else if (e.Busy == Busy.Stopping) { text = "עוצר…"; color = Amber; }
            else if (e.Error != "") { text = e.Error; color = Red; }
            else if (e.Running) { text = e.Summary; color = e.Linked ? Green : Amber; }
            else { text = "מנותק"; color = Gray; }
            t.Text = text; t.Foreground = C(color); dot.Background = C(color);
        }

        void Render()
        {
            int n = Cat.Engines.Count(x => x.Running), all = Cat.Engines.Count;
            var sum = n == 0 ? "כל השירותים מנותקים" : n == all ? "כל השירותים פועלים" : n + " מתוך " + all + " פועלים";
            if (tray != null) tray.Text = Program.Name + " — " + sum;
            if (!win.IsVisible) return;
            El<TextBlock>("Sum").Text = page == null ? sum : page.E.About;
            loading = true;
            try
            {
                foreach (var e in Cat.Engines)
                {
                    bool idle = e.Busy == Busy.None, on = e.Busy == Busy.Starting || (e.Running && idle);
                    var r = rows[e.Id];
                    r.Switch.IsChecked = on; r.Switch.IsEnabled = idle;
                    State(e, r.Dot, r.Status);
                    if (page == null || page.E != e) continue;
                    page.Switch.IsChecked = on; page.Switch.IsEnabled = idle;
                    State(e, page.Dot, page.Status);
                    bool live = e.Running && idle;
                    if (live && page.Live.Visibility != Visibility.Visible && page.Opened != null) page.Opened();
                    page.Live.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
                    page.Off.Visibility = on || !idle ? Visibility.Collapsed : Visibility.Visible;
                    if (live) page.Refresh();
                }
                El<RadioButton>("BootAuto").IsChecked = Set.Boot == "auto";
                El<RadioButton>("BootAsk").IsChecked = Set.Boot == "ask";
                El<RadioButton>("BootOff").IsChecked = Set.Boot == "off";
            }
            finally { loading = false; }
            bool busy = Cat.Engines.Any(x => x.Busy != Busy.None);
            El<Button>("AllOn").IsEnabled = !busy && n < all;
            El<Button>("AllOff").IsEnabled = !busy && n > 0;
            var names = OnNames();
            El<TextBlock>("BootText").Text = Set.Boot == "off" ? "שום שירות לא יעלה לבד. מפעילים מכאן."
                : names == "" ? "כרגע אין שירות שיעלה. מה שנדלק כאן יעלה גם בפעם הבאה."
                : (Set.Boot == "ask" ? "תופיע שאלה, ואחרי אישור יעלו: " : "יעלו לבד: ") + names + ".";
            El<TextBlock>("Ver").Text = "גרסה " + Program.Version + (updater.State == "" ? "" : " · " + updater.State);
            El<Border>("UpdateBar").Visibility = updater.Ready == "" ? Visibility.Collapsed : Visibility.Visible;
            El<TextBlock>("UpdateText").Text = "יש גרסה חדשה: " + updater.Ready;
        }

        string OnNames() { return string.Join(", ", Cat.Engines.Where(s => Set.On.Contains(s.Id)).Select(s => s.Name + "‏")); }

        // ---- פעולות ----

        void BootRadio(string name, string mode)
        {
            El<RadioButton>(name).Checked += (s, e) => { if (loading) return; Set.Boot = mode; Set.Save(); Boot.Apply(mode); Render(); };
        }

        void Toggle(Engine e, bool on)
        {
            if (on) Set.On.Add(e.Id); else Set.On.Remove(e.Id);
            Set.Save();
            e.Busy = on ? Busy.Starting : Busy.Stopping;
            Render();
            Bg(() => { if (on) e.Start(); else e.Stop(); });
        }

        void All(bool on) { foreach (var e in Cat.Engines.Where(x => x.Busy == Busy.None && x.Running != on).ToList()) Toggle(e, on); }

        /// <summary>עוצר את כל השירותים בלי לשנות מה יעלה בפעם הבאה. לא לקרוא מלולאת החלון.</summary>
        public void StopAll()
        {
            Task.WaitAll(Cat.Engines.Select(e => Task.Factory.StartNew(e.Stop, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray(), 45000);
        }

        /// <summary>מפעיל את השירותים שדלוקים בהגדרות.</summary>
        public void StartOn()
        {
            foreach (var x in Cat.Engines.Where(x => Set.On.Contains(x.Id))) { var e = x; e.Busy = Busy.Starting; Bg(e.Start); }
            Dirty();
        }

        void Remove()
        {
            if (!Ask("להסיר את מרכז השליטה?", "כל השירותים ייעצרו. ההגדרות והחשבונות נשמרים. תוכנות נפרדות שעוד נמצאות במחשב יחזרו לעלות איתו.", "הסרה", "ביטול", false)) return;
            Bg(() => { StopAll(); foreach (var e in Cat.Engines) e.Old.GiveBackBoot(); Install.Remove(); Quit(); });
        }

        void Exit()
        {
            if (Cat.Engines.Any(x => x.Running) && !Ask("לצאת ממרכז השליטה?", "השירותים ייעצרו עד שהוא ייפתח שוב.", "יציאה", "ביטול", true)) return;
            win.Hide();
            Bg(() => { StopAll(); Quit(); });
        }

        public void Quit() { Ui(() => { if (tray != null) { tray.Visible = false; tray.Dispose(); } wpf.Shutdown(); }); }

        public void UpdateReady()
        {
            // כשהחלון סגור ואין העתקה באמצע מתעדכנים לבד; אחרת מציגים כפתור
            if (updater.Ready == "") return;
            if (win.IsVisible || Cat.Engines.Any(x => x.Busy != Busy.None || x.Working)) Render(); else Bg(() => updater.Apply(false));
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
                try { Cat.Adopt(); Payload.Ensure(); Payload.CleanOld(); } catch (Exception e) { Log.Add(e.ToString()); }
                // השירותים הם חלק מהתוכנה: מה שדלוק עולה איתה
                StartOn();
                updater.Check(false);
                var last = Stopwatch.StartNew();
                while (true)
                {
                    Thread.Sleep(visible ? 1000 : 3000);
                    foreach (var x in Cat.Engines) try { x.Poll(); } catch (Exception e) { Log.Add(e.Message); }
                    if (last.Elapsed.TotalHours >= 3) { last.Restart(); if (updater.Ready != "") Ui(UpdateReady); else updater.Check(false); }
                }
            }) { IsBackground = true }.Start();
            if (!hidden) ShowWin();
            wpf.Run();
        }

        void ShowWin()
        {
            placedByUser = false;
            win.Show();
            Render();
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
            El<ScrollViewer>("Scroll").MaxHeight = Math.Max(300, a.Height - 130);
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
            foreach (var x in Cat.Engines) { var e = x; add(e.Name, () => Toggle(e, !e.Running), e.Busy == Busy.None, e.Running); }
            m.Items.Add(new Separator());
            add("להפעיל הכול", () => All(true), Cat.Engines.Any(x => !x.Running), false);
            add("לנתק הכול", () => All(false), Cat.Engines.Any(x => x.Running), false);
            m.Items.Add(new Separator());
            add("יציאה", Exit, true, false);
            m.Opened += (s, e) => { var h = PresentationSource.FromVisual(m) as HwndSource; if (h != null) SetForegroundWindow(h.Handle); };
            m.IsOpen = true;
        }

        // ---- חלונית שאלה ----

        Window AskWindow(string title, string body, string yes, string no, Action<bool> done)
        {
            var w = new Window { Title = Program.Name, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.None,
                AllowsTransparency = true, Background = Brushes.Transparent, FlowDirection = FlowDirection.RightToLeft, FontFamily = Rubik, Icon = win.Icon,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Foreground = C(Ink), UseLayoutRounding = true };
            TextOptions.SetTextFormattingMode(w, TextFormattingMode.Display);
            var p = new StackPanel { Margin = new Thickness(26, 24, 26, 22) };
            p.Children.Add(new Image { Source = Img("app.png"), Width = 60, Height = 60 });
            p.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 6) });
            p.Children.Add(new TextBlock { Text = body, FontSize = 14.5, Foreground = C(Sub), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
            var g = new UniformGrid { Rows = 1, Margin = new Thickness(-5, 20, -5, 0) };
            var y = Btn(yes, "Main", () => done(true)); y.Margin = new Thickness(5, 0, 5, 0); y.IsDefault = true; y.IsCancel = no == null;
            g.Children.Add(y);
            if (no != null) { var n = Btn(no, "Btn", () => done(false)); n.Margin = new Thickness(5, 0, 5, 0); n.IsCancel = true; g.Children.Add(n); }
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

        // ---- צילום לבדיקה: /shot out.png [ask|more|מזהה של שירות] ----

        public void Shot(string file, string what)
        {
            var w = win;
            if (what == "ask") w = AskWindow("להפעיל את השירותים?", "יופעלו: " + string.Join(", ", Cat.Engines.Select(s => s.Name + "‏")) + ".", "הפעלה", "לא עכשיו", v => { });
            if (what == "more") El<StackPanel>("More").Visibility = Visibility.Visible;
            w.ShowInTaskbar = false; w.ShowActivated = false; w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -5000; w.Top = 0;
            w.Show();
            var en = Cat.Engines.FirstOrDefault(x => x.Id == what);
            if (en != null) { en.Demo(); Open(en); }
            placedByUser = true;
            Render(); w.UpdateLayout();
            w.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            var b = new RenderTargetBitmap((int)(w.ActualWidth * 1.5), (int)(w.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            b.Render(w);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b));
            using (var f = File.Create(file)) enc.Save(f);
        }
    }
}
