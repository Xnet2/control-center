// מרכז השליטה — המסך של כל שירות: כל מה שהיה בחלון של התוכנה הנפרדת.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ControlCenter
{
    partial class App
    {
        class Page
        {
            public Engine E;
            public readonly StackPanel Body = new StackPanel(), Live = new StackPanel();
            public CheckBox Switch; public TextBlock Status; public Dot Dot; public Border Off;
            public Action Refresh;   // מעדכן את הפקדים מהמנוע
            public Action Opened;    // כשנכנסים למסך
        }

        static Border Card(params UIElement[] items)
        {
            var p = new StackPanel();
            foreach (var i in items) p.Children.Add(i);
            return new Border { Background = Brushes.White, CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 0, 8), Child = p };
        }

        static FrameworkElement Top(FrameworkElement e, double m) { e.Margin = new Thickness(e.Margin.Left, m, e.Margin.Right, e.Margin.Bottom); return e; }
        static Visibility Vis(bool v) { return v ? Visibility.Visible : Visibility.Collapsed; }

        static UniformGrid Two(Button a, Button b)
        {
            var g = new UniformGrid { Rows = 1, Margin = new Thickness(-4, 12, -4, 0) };
            a.Margin = b.Margin = new Thickness(4, 0, 4, 0);
            g.Children.Add(a); g.Children.Add(b);
            return g;
        }

        static ProgressBar Bar()
        {
            return new ProgressBar { Height = 8, Margin = new Thickness(0, 12, 0, 4), Foreground = C(Accent), Background = C("#E6E9F3"), BorderThickness = new Thickness(0) };
        }

        /// <summary>"פעילות אחרונה", השורה החדשה למעלה. מתעדכן רק כשיש מה לשנות.</summary>
        Border LogCard(Func<List<string>> lines, out Action refresh)
        {
            var box = new TextBox { IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Height = 84, FontSize = 12.5, Foreground = C("#3C435A"),
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = Rubik, Padding = new Thickness(0) };
            AutomationProperties.SetName(box, "פעילות אחרונה");
            string last = null;
            refresh = () => { var t = string.Join("\n", lines().Take(60)); if (t != last) { last = t; box.Text = t; } };
            return Card(Txt("פעילות אחרונה", 15, true), Top(box, 6));
        }

        /// <summary>בחירת הנגן: זיהוי אוטומטי, או מכשיר בלוטות' מסוים.</summary>
        FrameworkElement DevicePicker(Func<List<KeyValuePair<string, string>>> paired, Func<string> current, Action<string> choose, Action reconnect, out Action load)
        {
            var box = new ComboBox { FontSize = 13.5, Padding = new Thickness(8, 6, 8, 6), DisplayMemberPath = "Value", VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(box, "בחירת הנגן");
            bool filling = false;
            Action fill = () => Bg(() =>
            {
                var list = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("", "זיהוי אוטומטי") };
                list.AddRange(paired());
                Ui(() =>
                {
                    filling = true;
                    box.ItemsSource = list;
                    var cur = current();
                    box.SelectedIndex = Math.Max(0, list.FindIndex(x => x.Key == cur));
                    filling = false;
                });
            });
            box.SelectionChanged += (s, e) =>
            {
                if (filling || box.SelectedItem == null) return;
                var k = ((KeyValuePair<string, string>)box.SelectedItem).Key;
                Bg(() => choose(k));
            };
            load = fill;
            var again = Btn("חיפוש מחדש", "Link", () => { fill(); Bg(reconnect); });
            again.VerticalAlignment = VerticalAlignment.Center;
            again.Margin = new Thickness(8, 0, 0, 0);
            var d = new DockPanel();
            DockPanel.SetDock(again, Dock.Right);
            d.Children.Add(again); d.Children.Add(box);
            return d;
        }

        Page BuildPage(Engine e)
        {
            var p = new Page { E = e, Dot = new Dot(), Status = Txt("", 15, true), Switch = Switch(e) };
            var line = new DockPanel();
            DockPanel.SetDock(p.Switch, Dock.Right);
            line.Children.Add(p.Switch); line.Children.Add(p.Dot); line.Children.Add(p.Status);
            p.Body.Children.Add(Card(line));
            p.Off = Card(Txt("השירות כבוי. מדליקים במתג שלמעלה.", 14, false, Sub));
            p.Body.Children.Add(p.Off);
            p.Live.Visibility = Visibility.Collapsed;
            p.Body.Children.Add(p.Live);
            if (e is ChatEngine) ChatPage(p, (ChatEngine)e);
            else if (e is PushEngine) PushPage(p, (PushEngine)e);
            else if (e is VodosEngine) VodosPage(p, (VodosEngine)e);
            else PulsePage(p, (PulseEngine)e);
            return p;
        }

        // ---------------------------------------------------------------- ביטיצ'אט

        void ChatPage(Page p, ChatEngine e)
        {
            Func<Action<BTChat.Core>, Action> with = f => () => { var c = e.Core; if (c != null) f(c); };
            var gs = Txt("", 13.5, false, Sub);
            var accs = new StackPanel();
            string sig = null;
            var show = Btn("", "Btn", with(c => Bg(() => { if (c.ChromeShown) c.HideChrome(); else c.ShowChrome(true); })));
            var add = Btn("הוספת חשבון", "Main", with(c =>
            {
                if (Ask("הוספת חשבון גוגל", "ייפתח חלון של Chrome עם דף ההתחברות של גוגל. מתחברים שם לחשבון הנוסף, והוא יתווסף לבד.", "להמשיך", "ביטול", false)) c.AddAccount();
            }));
            p.Live.Children.Add(Card(Txt("גוגל צ'אט", 15, true), gs, accs, Two(add, show)));

            var ps = Txt("", 13.5, false, Sub);
            Action load, logs;
            var pick = DevicePicker(
                () => { var c = e.Core; return c == null ? new List<KeyValuePair<string, string>>() : c.PairedDevices().Select(x => new KeyValuePair<string, string>(x.AddrText, x.Name)).ToList(); },
                () => { var c = e.Core; return c == null ? "" : c.St.DeviceAddr; },
                k => with(c => c.SetDevice(k))(), with(c => c.Reconnect()), out load);
            p.Live.Children.Add(Card(Txt("הנגן", 15, true), ps, Top(pick, 8)));
            p.Live.Children.Add(LogCard(() => { var c = e.Core; return c == null ? new List<string>() : c.LogLines; }, out logs));
            p.Opened = load;
            p.Refresh = with(c =>
            {
                gs.Text = c.GOk ? "מחובר" : c.GStatus; gs.Foreground = C(c.GOk ? Green : Amber);
                show.Content = c.ChromeShown ? "הסתרת חלון גוגל" : "הצגת חלון גוגל";
                ps.Text = c.Connected ? "מחובר לנגן: " + c.PeerName : c.Searching.Length > 0 ? c.Searching : "ממתין לנגן. צריך שהבלוטות' בנגן יהיה דלוק";
                ps.Foreground = C(c.Connected ? Green : Amber);
                var list = c.Accounts;
                var now = string.Join("|", list.Select(a => a.Index + a.Label + a.Ok + a.Status));
                if (now != sig)
                {
                    sig = now;
                    accs.Children.Clear();
                    foreach (var a in list) accs.Children.Add(AccountRow(e, a));
                }
                logs();
            });
        }

        FrameworkElement AccountRow(ChatEngine e, BTChat.Account acc)
        {
            string label = acc.Label;
            int index = acc.Index;
            var d = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var del = Btn("הסרה", "Link", () =>
            {
                var c = e.Core;
                if (c != null && Ask("להסיר את החשבון?", label + " יוסר מביטיצ'אט. החשבון עצמו לא מתנתק מגוגל.", "הסרה", "ביטול", false)) Bg(() => c.RemoveAccount(index));
            });
            del.Foreground = C(Red);
            AutomationProperties.SetName(del, "הסרת " + label);
            DockPanel.SetDock(del, Dock.Right);
            d.Children.Add(del);
            d.Children.Add(new Dot { Background = C(acc.Ok ? Green : Amber) });
            var t = new StackPanel();
            t.Children.Add(Txt(label, 13.5));
            if (!acc.Ok && !string.IsNullOrEmpty(acc.Status)) t.Children.Add(Txt(acc.Status, 12.5, false, Sub));
            d.Children.Add(t);
            return d;
        }

        // ---------------------------------------------------------------- ביטיפוש

        void PushPage(Page p, PushEngine e)
        {
            Func<Action<Pushim.Core>, Action> with = f => () => { var c = e.Core; if (c != null) f(c); };
            var ps = Txt("", 13.5, false, Sub);
            var cnt = Txt("", 13.5, false, Sub);
            Action load, logs;
            var pick = DevicePicker(
                () => { var c = e.Core; return c == null ? new List<KeyValuePair<string, string>>() : c.PairedDevices().Select(x => new KeyValuePair<string, string>(x.AddrText, x.Name)).ToList(); },
                () => { var c = e.Core; return c == null ? "" : c.St.DeviceAddr; },
                k => with(c => c.SetDevice(k))(), with(c => c.Reconnect()), out load);
            var test = Btn("שליחת התראת בדיקה", "Main", with(c => { c.SendTest(); if (!c.Connected) c.Log("הנגן לא מחובר. הבדיקה תישלח כשיתחבר"); }));
            p.Live.Children.Add(Card(Txt("הנגן", 15, true), ps, cnt, Top(pick, 8), Top(test, 12)));

            string[] names = { "הגיזרה", "אותנטי", "התראות המחשב" }, keys = { "hagizra", "authenti", "pc" };
            var dots = new Dot[3]; var st = new TextBlock[3];
            var src = new StackPanel();
            for (int i = 0; i < 3; i++)
            {
                dots[i] = new Dot(); st[i] = Txt("", 13.5, false, Sub);
                var d = new DockPanel { Margin = new Thickness(0, 7, 0, 0) };
                var n = Txt(names[i], 13.5); n.Width = 112;
                d.Children.Add(dots[i]); d.Children.Add(n); d.Children.Add(st[i]);
                src.Children.Add(d);
            }
            p.Live.Children.Add(Card(Txt("מקורות", 15, true), Txt("מדליקים ומכבים בהגדרות שבנגן", 13, false, Sub), src));
            p.Live.Children.Add(LogCard(() => { var c = e.Core; return c == null ? new List<string>() : c.LogLines; }, out logs));
            p.Opened = load;
            p.Refresh = with(c =>
            {
                ps.Text = c.Connected ? "מחובר לנגן: " + c.PeerName : c.Searching.Length > 0 ? c.Searching : "ממתין לנגן. צריך שהבלוטות' בנגן יהיה דלוק";
                ps.Foreground = C(c.Connected ? Green : Amber);
                int q = c.QueueCount;
                cnt.Text = "נשלחו היום: " + c.SentToday + (q > 0 ? "  ·  ממתינים: " + q : "");
                bool[] on = { c.St.SrcHagizra, c.St.SrcAuthenti, c.St.SrcPc };
                for (int i = 0; i < 3; i++)
                {
                    string err = null; DateTime last = DateTime.MinValue; bool has = false;
                    lock (c.SourceError) c.SourceError.TryGetValue(keys[i], out err);
                    lock (c.LastFrom) has = c.LastFrom.TryGetValue(keys[i], out last);
                    st[i].Text = !on[i] ? "כבוי" : !string.IsNullOrEmpty(err) ? "אין גישה כרגע" : "פעיל" + (has ? "  ·  אחרון ב-" + last.ToString("HH:mm") : "")
                        + (i == 2 && c.St.AppsOff.Count > 0 ? "  ·  מושתקות: " + c.St.AppsOff.Count : "");
                    dots[i].Background = C(!on[i] ? Gray : !string.IsNullOrEmpty(err) ? Amber : Green);
                }
                logs();
            });
        }

        // ---------------------------------------------------------------- VODOS

        static double Num(object o) { try { return Convert.ToDouble(o); } catch { return 0; } }
        static string Size(double n) { return n >= 1073741824 ? (n / 1073741824).ToString("0.#") + "GB" : Math.Round(n / 1048576) + "MB"; }
        static string Ago(string iso)
        {
            DateTime t;
            if (!DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) return "";
            var m = (int)Math.Round((DateTime.UtcNow - t).TotalMinutes);
            if (m < 1) return "עכשיו"; if (m < 60) return "לפני " + m + " דקות";
            int h = (int)Math.Round(m / 60.0); if (h < 24) return h == 1 ? "לפני שעה" : "לפני " + h + " שעות";
            int d = (int)Math.Round(h / 24.0); return d == 1 ? "אתמול" : "לפני " + d + " ימים";
        }

        void VodosPage(Page p, VodosEngine e)
        {
            var title = Txt("", 17, true); var text = Txt("", 13.5, false, Sub);
            var bar = Bar(); var count = Txt("", 13, false, Sub);
            var stop = Btn("עצור", "Btn", () => Bg(e.Halt));
            p.Live.Children.Add(Card(title, text, bar, count, Top(stop, 10)));

            var seg = new UniformGrid { Rows = 1 };
            int[] days = { 0, 1, 3, 7 }; string[] labels = { "הכי חדשים", "יום אחרון", "3 ימים", "שבוע" };
            for (int i = 0; i < 4; i++)
            {
                int d = days[i];
                var r = new RadioButton { Content = labels[i], GroupName = "vodosDays", Style = (Style)win.Resources["Seg"], IsChecked = Set.VodosDays == d };
                r.Checked += (s, a) => { Set.VodosDays = d; Set.Save(); Dirty(); };
                seg.Children.Add(r);
            }
            // מאילו ערוצים: "כל הערוצים", או אחד או יותר. הרשימה מגיעה מהמנוע (channels ב-/status)
            var chans = new WrapPanel { Margin = new Thickness(0, 6, 0, 2) };
            var chanTitle = Txt("מאילו ערוצים?", 15, true);
            string chanKey = null;
            Func<string> chanNames = () =>
            {
                var list = (Json.Get(e.State, "channels") as object[] ?? new object[0]).OfType<Dictionary<string, object>>();
                var n = Set.VodosSrc.Select(id => { var c = list.FirstOrDefault(x => Json.Str(x, "id") == id); return c == null ? id : Json.Str(c, "name"); }).ToList();
                return n.Count == 0 ? "" : " " + string.Join(", ", n.Select((x, i) => (i == 0 ? "מ" : i == n.Count - 1 ? "ומ" : "מ") + x)).Replace(", ומ", " ומ");
            };
            var hint = Txt("", 13, false, Sub);
            bool starting = false;
            Button go = null;
            go = Btn("התחל עדכון", "Main", () =>
            {
                starting = true; go.IsEnabled = false; go.Content = "מתחיל…";
                var src = Set.VodosSrc.ToList();
                Bg(() => { try { e.Go(Set.VodosDays, src); Thread.Sleep(2500); } finally { starting = false; Dirty(); } });
            });
            var choose = Card(Txt("אילו סרטונים להכניס?", 15, true),
                new Border { Background = C("#E6E9F3"), CornerRadius = new CornerRadius(13), Padding = new Thickness(4), Margin = new Thickness(0, 8, 0, 8), Child = seg },
                Top(chanTitle, 4), chans, hint, Top(go, 12));
            p.Live.Children.Add(choose);

            var dev = Txt("", 13.5); var last = Txt("", 13.5); var info = Txt("", 13.5);
            p.Live.Children.Add(Card(dev, Top(last, 5), Top(info, 5)));
            Action logs;
            p.Live.Children.Add(LogCard(() => { var o = Json.List(e.State, "log"); o.Reverse(); return o; }, out logs));
            p.Refresh = () =>
            {
                var s = e.State;
                bool busy = e.Flag("busy"), con = e.Flag("connected"), err = e.Flag("error"), stopping = e.Flag("stopping");
                string t = Json.Str(s, "title");
                bool told = busy || (con && t != "");
                title.Text = s == null ? "עולה…" : told ? (t != "" ? t : "הנגן מחובר") : con ? "הנגן חובר" : "מחכה לנגן";
                title.Foreground = C(err ? Red : Ink);
                text.Text = s == null ? "" : told ? Json.Str(s, "text") : con ? "בוחרים אילו סרטונים להכניס ולוחצים \"התחל עדכון\". עד אז לא נכתב לנגן כלום." : "מחברים את הנגן בכבל USB, והמסך הזה ייפתח לבד.";
                int total = (int)Num(Json.Get(s, "total")), done = (int)Num(Json.Get(s, "done"));
                bar.Visibility = count.Visibility = Vis(busy && !err);
                bar.IsIndeterminate = busy && total == 0; bar.Maximum = Math.Max(1, total); bar.Value = Math.Min(done, Math.Max(1, total));
                count.Text = total > 0 ? done + " מתוך " + total + " קבצים" : "מתכונן…";
                stop.Visibility = Vis(busy); stop.IsEnabled = !stopping; stop.Content = stopping ? "עוצר…" : "עצור";
                choose.Visibility = Vis(con && !busy);
                if (!starting) { go.IsEnabled = true; go.Content = t != "" ? "עדכן שוב" : "התחל עדכון"; }
                var set = Json.Obj(s, "settings");
                string lim = set == null ? "הנפח המירבי" : Json.Get(set, "deviceGB") + "GB";
                // כפתורי הערוצים נבנים מחדש רק כשהרשימה משתנה
                var clist = (Json.Get(s, "channels") as object[] ?? new object[0]).OfType<Dictionary<string, object>>().ToList();
                string key = string.Join(",", clist.Select(c => Json.Str(c, "id") + Json.Get(c, "count")));
                if (key != chanKey)
                {
                    chanKey = key; chans.Children.Clear();
                    var ids = new HashSet<string>(clist.Select(c => Json.Str(c, "id")));
                    if (clist.Count > 0) Set.VodosSrc.RemoveAll(id => !ids.Contains(id)); // ערוץ שכבר לא קיים
                    var all = new CheckBox { Content = "כל הערוצים", Style = (Style)win.Resources["Chip"], IsChecked = Set.VodosSrc.Count == 0 };
                    var boxes = new List<CheckBox>();
                    all.Click += (o, a) => { Set.VodosSrc.Clear(); Set.Save(); all.IsChecked = true; foreach (var b in boxes) b.IsChecked = false; Dirty(); };
                    chans.Children.Add(all);
                    foreach (var c in clist)
                    {
                        string id = Json.Str(c, "id"); int n = (int)Num(Json.Get(c, "count"));
                        var b = new CheckBox { Content = Json.Str(c, "name") + (n > 0 ? "  " + n : ""), Style = (Style)win.Resources["Chip"], IsChecked = Set.VodosSrc.Contains(id), ToolTip = n > 0 ? n + " סרטונים בשבוע האחרון" : null };
                        b.Click += (o, a) =>
                        {
                            if (b.IsChecked == true) { if (!Set.VodosSrc.Contains(id)) Set.VodosSrc.Add(id); } else Set.VodosSrc.Remove(id);
                            all.IsChecked = Set.VodosSrc.Count == 0; Set.Save(); Dirty();
                        };
                        boxes.Add(b); chans.Children.Add(b);
                    }
                }
                chanTitle.Visibility = chans.Visibility = Vis(clist.Count > 0);
                string from = chanNames();
                hint.Text = Set.VodosDays == 0 && from == "" ? "הסרטונים הכי חדשים שעוד לא נצפו, עד " + lim + ". ישנים יותר יימחקו מהנגן, חוץ ממה שסומן \"אהבתי\"."
                    : "רק סרטונים" + from + (Set.VodosDays == 0 ? "" : " שעלו " + (Set.VodosDays == 1 ? "ב-24 השעות האחרונות" : Set.VodosDays == 7 ? "בשבוע האחרון" : "ב-3 הימים האחרונים")) + ", עד " + lim + ". כל סרטון אחר יימחק מהנגן, חוץ ממה שסומן \"אהבתי\".";
                double free = Num(Json.Get(s, "free"));
                dev.Text = "נגן: " + (con ? Json.Str(s, "device") + "\u200F" + (free > 0 ? "  ·  פנוי " + Size(free) : "") : "לא מחובר");
                var l = Json.Obj(s, "last");
                last.Text = "עדכון אחרון: " + (l == null ? "עוד לא היה" : Ago(Json.Str(l, "at")) + "  ·  " + (Num(Json.Get(l, "copied")) > 0 ? "נוספו " + Json.Get(l, "copied") + " סרטונים" : "לא היו חדשים") + "  ·  " + Json.Get(l, "videos") + " בנגן");
                info.Text = Num(Json.Get(s, "likes")) + " אהבתי  ·  " + Num(Json.Get(s, "watched")) + " נצפו  ·  עד " + lim + " בנגן (משנים בנגן)";
                logs();
            };
        }

        // ---------------------------------------------------------------- Pulse

        void PulsePage(Page p, PulseEngine e)
        {
            var title = Txt("", 17, true); var text = Txt("", 13.5, false, Sub);
            var bar = Bar(); bar.IsIndeterminate = true;
            p.Live.Children.Add(Card(title, text, bar));
            var music = Txt("", 13.5); var auto = Txt("", 13.5); var fail = Txt("", 13.5, false, Red);
            p.Live.Children.Add(Card(music, Top(auto, 5), Top(fail, 5)));
            Action logs;
            p.Live.Children.Add(LogCard(() => e.Tail, out logs));
            p.Refresh = () =>
            {
                var s = e.Linked ? e.State : null;
                int work = s == null ? 0 : e.Jobs("downloading", "tagging", "copying").Count;
                title.Text = s == null ? "מחכה לנגן" : work > 0 ? "מוריד לנגן" : "הנגן מחובר";
                text.Text = s == null ? "מחברים את הנגן בכבל USB ופותחים בו את Pulse. בוחרים שירים בנגן, והם יורדים דרך המחשב."
                    : work == 0 ? "בוחרים שירים ב-Pulse שבנגן, והם ירדו אליו לבד." : work == 1 ? "שיר אחד בעבודה" : work + " שירים בעבודה";
                bar.Visibility = Vis(work > 0);
                var st = Json.Get(s, "storages") as object[];
                int songs = st == null ? 0 : st.OfType<Dictionary<string, object>>().Sum(x => Json.List(x, "music").Count);
                music.Text = s == null ? "נגן: לא מחובר" : "נגן: " + Json.Str(s, "device") + "\u200F" + "  ·  " + songs + " שירים";
                int left = (int)Num(Json.Get(s, "autoLeft"));
                auto.Text = "הורדה אוטומטית: " + (s == null ? "יוצג כשהנגן מחובר" : (Equals(Json.Get(s, "auto"), true) ? "דלוקה" + (left > 0 ? "  ·  נשארו " + left : "") : "כבויה") + " (משנים בנגן)");
                int bad = s == null ? 0 : e.Jobs("error").Count;
                string note = Json.Str(s, "autoNote");
                fail.Text = note != "" ? note : bad == 0 ? "" : bad == 1 ? "שיר אחד לא ירד" : bad + " שירים לא ירדו";
                fail.Visibility = Vis(fail.Text != "");
                logs();
            };
        }
    }
}
