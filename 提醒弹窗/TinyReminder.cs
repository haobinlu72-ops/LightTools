using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Serialization;
using Microsoft.Win32;
using System.Globalization;

namespace TinyReminder {
    [DataContract]
    public class Reminder {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Time = "23:30";
        [DataMember] public string Message = "";
        [DataMember] public bool Enabled = true;
        [DataMember] public string LastDate = "";
        // Once: trigger on OnceDate then delete; Daily: every day; Weekly: selected WeekDays.
        [DataMember] public string RepeatMode = "Once";
        [DataMember] public string OnceDate = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        // Comma-separated DayOfWeek values: Sunday=0 ... Saturday=6.
        [DataMember] public string WeekDays = "";
        [DataMember] public string Category = "生活";
        [DataMember] public bool SoundEnabled = true;
    }

    [DataContract]
    public class SnoozedNotification {
        [DataMember] public string DueAt = "";
        [DataMember] public string Message = "";
        [DataMember] public string Category = "其他";
        [DataMember] public bool SoundEnabled = true;
    }

    [DataContract]
    public class Settings {
        [DataMember] public bool Startup = true;
        [DataMember] public List<Reminder> Reminders = new List<Reminder>();
        [DataMember] public bool SoundEnabled = true;
        [DataMember] public string SoundType = "SoftDouble";
        [DataMember] public bool DndEnabled = false;
        [DataMember] public string DndStart = "00:00";
        [DataMember] public string DndEnd = "08:00";
        // Mute: show during DND without sound. Delay: show after DND ends.
        [DataMember] public string DndBehavior = "Mute";
        [DataMember] public string PauseUntil = "";
        [DataMember] public string LastCheckAt = "";
        [DataMember] public List<SnoozedNotification> Snoozes = new List<SnoozedNotification>();
    }

    sealed class NotificationItem {
        public string Message;
        public string Category;
        public bool SoundEnabled;
        public NotificationItem(string message, string category, bool sound) {
            Message = message ?? ""; Category = String.IsNullOrEmpty(category) ? "其他" : category; SoundEnabled = sound;
        }
    }

    static class Program {
        [STAThread] static void Main(string[] args) {
            bool first;
            using (var mutex = new Mutex(true, @"Local\TinyReminder_Desk_2026", out first)) {
                if (!first) {
                    try { using(var signal = EventWaitHandle.OpenExisting(@"Local\TinyReminder_Show_2026")) signal.Set(); } catch { }
                    return;
                }
                using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\TinyReminder_Show_2026")) {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    try { Application.Run(new ReminderApp(signal, args.Contains("--background"), args.Contains("--install"))); }
                    catch(Exception e) { MessageBox.Show(e.Message, "轻提醒：启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
                }
            }
        }
    }

    static class SoftSounds {
        static readonly MemoryStream[] streams;
        static readonly SoundPlayer[] players;
        static SoftSounds() {
            streams = new MemoryStream[3]; players = new SoundPlayer[3];
            streams[0] = BuildWav(new double[,] { { 784.0, 0.00, 0.24, 0.18 }, { 1046.5, 0.27, 0.34, 0.17 } });
            streams[1] = BuildWav(new double[,] { { 659.3, 0.00, 0.30, 0.18 }, { 784.0, 0.18, 0.30, 0.15 }, { 987.8, 0.36, 0.36, 0.14 } });
            streams[2] = BuildWav(new double[,] { { 587.3, 0.00, 0.24, 0.16 }, { 880.0, 0.22, 0.26, 0.16 }, { 1046.5, 0.46, 0.30, 0.14 } });
            for(int i=0;i<3;i++) {
                try { streams[i].Position = 0; players[i] = new SoundPlayer(streams[i]); players[i].Load(); }
                catch { players[i] = null; }
            }
        }
        static MemoryStream BuildWav(double[,] notes) {
            const int rate = 22050;
            double duration = 0.95;
            int count = (int)(rate * duration);
            byte[] pcm = new byte[count * 2];
            for(int n=0;n<count;n++) {
                double t = (double)n / rate;
                double sample = 0.0;
                for(int k=0;k<notes.GetLength(0);k++) {
                    double freq = notes[k,0], start = notes[k,1], len = notes[k,2], amp = notes[k,3];
                    double local = t - start;
                    if(local >= 0 && local <= len) {
                        double attack = Math.Min(1.0, local / 0.018);
                        double decay = Math.Exp(-4.0 * local / len);
                        double envelope = attack * decay * Math.Max(0.0, 1.0 - local / len);
                        sample += Math.Sin(2.0 * Math.PI * freq * local) * amp * envelope;
                    }
                }
                sample = Math.Max(-0.95, Math.Min(0.95, sample));
                short value = (short)(sample * 32767.0);
                pcm[n*2] = (byte)(value & 0xff); pcm[n*2+1] = (byte)((value >> 8) & 0xff);
            }
            MemoryStream ms = new MemoryStream();
            using(BinaryWriter w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) {
                w.Write(new char[] {'R','I','F','F'}); w.Write(36 + pcm.Length); w.Write(new char[] {'W','A','V','E'});
                w.Write(new char[] {'f','m','t',' '}); w.Write(16); w.Write((short)1); w.Write((short)1);
                w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(new char[] {'d','a','t','a'}); w.Write(pcm.Length); w.Write(pcm);
            }
            ms.Position = 0; return ms;
        }
        public static void Play(string type) {
            int index = type == "Wood" ? 1 : (type == "Clear" ? 2 : 0);
            try { if(players[index] != null) { players[index].Stop(); streams[index].Position = 0; players[index].Play(); } } catch { }
        }
    }

    sealed class ReminderApp : ApplicationContext {
        readonly string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TinyReminderDesk");
        string DataPath { get { return Path.Combine(folder, "reminders.xml"); } }
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "TinyReminderDesk";
        static readonly TimeSpan CatchUpWindow = TimeSpan.FromHours(3);
        readonly EventWaitHandle signal;
        readonly NotifyIcon tray;
        readonly System.Windows.Forms.Timer timer;
        public Settings Data;
        SettingsWindow window;
        ReminderPopup popup;
        bool exiting;
        DateTime lastCheckAt;
        DateTime lastCheckpoint;

        public ReminderApp(EventWaitHandle showSignal, bool background, bool installing) {
            signal = showSignal;
            Directory.CreateDirectory(folder);
            bool newFile = !File.Exists(DataPath);
            bool migrated = false;
            Data = Load(out migrated);
            NormalizeData();
            DateTime loadedCheck;
            if(DateTime.TryParse(Data.LastCheckAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out loadedCheck)) lastCheckAt = loadedCheck;
            else lastCheckAt = DateTime.Now.Subtract(CatchUpWindow); // First v3 launch: allow valid reminders missed during the upgrade window.
            lastCheckpoint = DateTime.Now;
            if(String.IsNullOrEmpty(Data.LastCheckAt)) Data.LastCheckAt = lastCheckAt.ToString("o", CultureInfo.InvariantCulture);
            if (newFile || installing || migrated) {
                try { if (newFile || installing) SetStartup(Data.Startup); Save(); }
                catch(Exception e) { MessageBox.Show("无法保存初始配置：" + e.Message, "轻提醒"); }
            }
            var menu = new ContextMenuStrip();
            menu.Items.Add("设置提醒", null, delegate { ShowSettings(); });
            menu.Items.Add("测试弹窗", null, delegate { Test(); });
            menu.Items.Add("试听当前提示音", null, delegate { SoftSounds.Play(Data.SoundType); });
            menu.Items.Add(new ToolStripSeparator());
            var pause = new ToolStripMenuItem("暂停提醒");
            pause.DropDownItems.Add("暂停 30 分钟", null, delegate { SetPause(TimeSpan.FromMinutes(30)); });
            pause.DropDownItems.Add("暂停 1 小时", null, delegate { SetPause(TimeSpan.FromHours(1)); });
            pause.DropDownItems.Add("暂停至今天结束", null, delegate { SetPause(DateTime.Today.AddDays(1).AddSeconds(-1) - DateTime.Now); });
            pause.DropDownItems.Add(new ToolStripSeparator());
            pause.DropDownItems.Add("恢复提醒", null, delegate { ResumeReminders(); });
            menu.Items.Add(pause);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出轻提醒", null, delegate { ExitThread(); });
            tray = new NotifyIcon { Icon = SystemIcons.Information, Text = "轻提醒 · 双击设置", ContextMenuStrip = menu, Visible = true };
            tray.DoubleClick += delegate { ShowSettings(); };
            timer = new System.Windows.Forms.Timer { Interval = 5000 };
            timer.Tick += delegate { if (signal.WaitOne(0)) ShowSettings(); CheckDue(); };
            timer.Start();
            if (!background) ShowSettings();
            CheckDue();
        }

        Settings Load(out bool migrated) {
            migrated = false;
            if (!File.Exists(DataPath)) return new Settings();
            try {
                string xml = File.ReadAllText(DataPath);
                Settings settings;
                using(var stream = new StringReader(xml)) settings = (Settings)new XmlSerializer(typeof(Settings)).Deserialize(stream);
                if(settings == null) throw new InvalidOperationException("配置文件没有有效内容。");
                if(settings.Reminders == null) settings.Reminders = new List<Reminder>();
                // v1 reminders were all daily. Preserve their behavior when upgrading to v2/v3.
                if (xml.IndexOf("<RepeatMode>", StringComparison.Ordinal) < 0) {
                    foreach(var reminder in settings.Reminders) {
                        if(reminder == null) continue;
                        reminder.RepeatMode = "Daily";
                        reminder.OnceDate = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        reminder.WeekDays = "";
                    }
                    migrated = settings.Reminders.Count > 0;
                }
                return settings;
            }
            catch(Exception e) { throw new InvalidOperationException("无法读取提醒配置，原文件未被覆盖：\n" + DataPath + "\n" + e.Message); }
        }

        public void NormalizeData() {
            if(Data == null) Data = new Settings();
            if(Data.Reminders == null) Data.Reminders = new List<Reminder>();
            if(Data.Snoozes == null) Data.Snoozes = new List<SnoozedNotification>();
            if(String.IsNullOrEmpty(Data.SoundType) || (Data.SoundType != "SoftDouble" && Data.SoundType != "Wood" && Data.SoundType != "Clear")) Data.SoundType = "SoftDouble";
            if(String.IsNullOrEmpty(Data.DndStart) || !IsValidTime(Data.DndStart)) Data.DndStart = "00:00";
            if(String.IsNullOrEmpty(Data.DndEnd) || !IsValidTime(Data.DndEnd)) Data.DndEnd = "08:00";
            if(Data.DndBehavior != "Delay") Data.DndBehavior = "Mute";
            foreach(var r in Data.Reminders) {
                if(r == null) continue;
                if(String.IsNullOrEmpty(r.Id)) r.Id = Guid.NewGuid().ToString("N");
                if(String.IsNullOrEmpty(r.Time) || !IsValidTime(r.Time)) r.Time = "23:30";
                if(r.Message == null) r.Message = "";
                if(r.LastDate == null) r.LastDate = "";
                if(r.WeekDays == null) r.WeekDays = "";
                if(r.RepeatMode != "Once" && r.RepeatMode != "Weekly" && r.RepeatMode != "Daily") r.RepeatMode = "Daily";
                DateTime onceDate;
                if(r.RepeatMode == "Once" && !DateTime.TryParseExact(r.OnceDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out onceDate))
                    r.OnceDate = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if(r.Category != "学习" && r.Category != "工作" && r.Category != "生活" && r.Category != "其他") r.Category = "其他";
            }
            Data.Reminders = Data.Reminders.Where(x => x != null).ToList();
            Data.Snoozes = Data.Snoozes.Where(x => x != null && !String.IsNullOrEmpty(x.DueAt) && IsValidDateTime(x.DueAt)).ToList();
            foreach(var snooze in Data.Snoozes) {
                if(snooze.Message == null) snooze.Message = "";
                if(snooze.Category != "学习" && snooze.Category != "工作" && snooze.Category != "生活" && snooze.Category != "其他") snooze.Category = "其他";
            }
        }

        static bool IsValidTime(string value) {
            DateTime parsed;
            return DateTime.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed);
        }
        static bool IsValidDateTime(string value) {
            DateTime parsed;
            return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out parsed);
        }

        public void Save() {
            string temp = DataPath + ".tmp";
            using(var stream = File.Create(temp)) new XmlSerializer(typeof(Settings)).Serialize(stream, Data);
            if (File.Exists(DataPath)) {
                string backup = DataPath + ".bak";
                if(File.Exists(backup)) File.Delete(backup);
                File.Replace(temp, DataPath, backup);
            } else File.Move(temp, DataPath);
        }

        public bool StartupEnabled() {
            using(var key = Registry.CurrentUser.OpenSubKey(RunKey)) return key != null && key.GetValue(RunName) != null;
        }
        public void SetStartup(bool enabled) {
            using(var key = Registry.CurrentUser.CreateSubKey(RunKey)) {
                if (enabled) key.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --background");
                else key.DeleteValue(RunName, false);
            }
            Data.Startup = enabled;
        }

        public void ApplyImportedSettings(Settings imported) {
            Settings old = Data;
            bool oldStartup = old.Startup;
            try {
                Data = imported;
                NormalizeData();
                SetStartup(Data.Startup);
                Save();
                DateTime loaded;
                lastCheckAt = DateTime.TryParse(Data.LastCheckAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out loaded) ? loaded : DateTime.Now;
                lastCheckpoint = DateTime.Now;
                UpdateTrayTip();
            } catch {
                Data = old;
                try { SetStartup(oldStartup); Save(); } catch { }
                throw;
            }
        }

        public void ShowSettings() {
            if (exiting) return;
            if (window == null || window.IsDisposed) window = new SettingsWindow(this);
            if (!window.Visible) window.Show();
            if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
            window.Activate();
        }

        void CheckDue() {
            DateTime now = DateTime.Now;
            if(IsPaused(now)) { UpdateTrayTip(); return; }
            bool changed = false;
            List<NotificationItem> due = new List<NotificationItem>();

            foreach(var snooze in Data.Snoozes.ToList()) {
                DateTime dueAt;
                if(!DateTime.TryParse(snooze.DueAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dueAt)) { Data.Snoozes.Remove(snooze); changed = true; continue; }
                if(dueAt <= now) {
                    Data.Snoozes.Remove(snooze); changed = true;
                    if(now - dueAt <= CatchUpWindow) due.Add(new NotificationItem(snooze.Message, snooze.Category, snooze.SoundEnabled));
                }
            }

            foreach(var reminder in Data.Reminders.ToList()) {
                if(!reminder.Enabled) continue;
                DateTime? scheduled = LatestOccurrence(reminder, now);
                if(!scheduled.HasValue) continue;
                DateTime occurrence = scheduled.Value;
                if(occurrence > now) continue;
                string occurrenceDate = occurrence.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                string mode = String.IsNullOrEmpty(reminder.RepeatMode) ? "Daily" : reminder.RepeatMode;
                if(mode == "Once") {
                    if(reminder.LastDate != occurrenceDate) {
                        bool newlyScheduled = reminder.LastDate == "Pending";
                        if((occurrence > lastCheckAt || newlyScheduled) && now - occurrence <= CatchUpWindow)
                            due.Add(new NotificationItem(reminder.Message, reminder.Category, reminder.SoundEnabled));
                        // One-time reminders expire after their scheduled occurrence, even if too old to catch up.
                        Data.Reminders.Remove(reminder); changed = true;
                    } else {
                        Data.Reminders.Remove(reminder); changed = true;
                    }
                } else if(occurrence > lastCheckAt && reminder.LastDate != occurrenceDate) {
                    if(now - occurrence <= CatchUpWindow)
                        due.Add(new NotificationItem(reminder.Message, reminder.Category, reminder.SoundEnabled));
                    reminder.LastDate = occurrenceDate;
                    changed = true;
                }
            }

            bool dnd = IsDndActive(now);
            if(due.Count > 0 && dnd && Data.DndBehavior == "Delay") {
                DateTime release = GetDndEnd(now);
                foreach(var item in due) AddSnooze(item, release);
                changed = true;
                due.Clear();
            }

            lastCheckAt = now;
            Data.LastCheckAt = now.ToString("o", CultureInfo.InvariantCulture);
            bool checkpoint = now - lastCheckpoint >= TimeSpan.FromMinutes(1);
            if(changed || checkpoint) {
                try { Save(); lastCheckpoint = now; }
                catch(Exception e) { tray.ShowBalloonTip(5000, "轻提醒", "保存提醒状态失败：" + e.Message, ToolTipIcon.Warning); }
            }
            if(due.Count > 0) ShowPopup(due, now.ToString("HH:mm", CultureInfo.InvariantCulture));
            UpdateTrayTip();
        }

        static DateTime? LatestOccurrence(Reminder r, DateTime now) {
            DateTime timeValue;
            if(!DateTime.TryParseExact(r.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out timeValue)) return null;
            TimeSpan time = timeValue.TimeOfDay;
            string mode = String.IsNullOrEmpty(r.RepeatMode) ? "Daily" : r.RepeatMode;
            if(mode == "Once") {
                DateTime date;
                if(!DateTime.TryParseExact(r.OnceDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)) return null;
                DateTime value = date.Date.Add(time);
                return value <= now ? (DateTime?)value : null;
            }
            if(mode == "Daily") {
                DateTime today = now.Date.Add(time);
                return today <= now ? today : today.AddDays(-1);
            }
            for(int i=0;i<=7;i++) {
                DateTime candidate = now.Date.AddDays(-i).Add(time);
                if(candidate <= now && IsWeekdaySelected(r.WeekDays, candidate.DayOfWeek)) return candidate;
            }
            return null;
        }

        static bool IsWeekdaySelected(string days, DayOfWeek day) {
            if(String.IsNullOrEmpty(days)) return false;
            string value = ((int)day).ToString(CultureInfo.InvariantCulture);
            return days.Split(',').Contains(value);
        }

        bool IsPaused(DateTime now) {
            DateTime until;
            return !String.IsNullOrEmpty(Data.PauseUntil) && DateTime.TryParse(Data.PauseUntil, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out until) && until > now;
        }
        void SetPause(TimeSpan duration) {
            if(duration <= TimeSpan.Zero) return;
            Data.PauseUntil = DateTime.Now.Add(duration).ToString("o", CultureInfo.InvariantCulture);
            try { Save(); } catch(Exception e) { MessageBox.Show(e.Message, "保存暂停状态失败"); }
            UpdateTrayTip();
            tray.ShowBalloonTip(2500, "轻提醒", "提醒已暂时暂停", ToolTipIcon.Info);
        }
        void ResumeReminders() {
            Data.PauseUntil = "";
            try { Save(); } catch(Exception e) { MessageBox.Show(e.Message, "保存失败"); }
            UpdateTrayTip();
            CheckDue();
        }
        void UpdateTrayTip() {
            string tip = IsPaused(DateTime.Now) ? "轻提醒 · 暂停中" : "轻提醒 · 双击设置";
            try { tray.Text = tip; } catch { }
        }

        bool IsDndActive(DateTime now) {
            if(!Data.DndEnabled) return false;
            TimeSpan start, end;
            if(!TimeSpan.TryParse(Data.DndStart, CultureInfo.InvariantCulture, out start) || !TimeSpan.TryParse(Data.DndEnd, CultureInfo.InvariantCulture, out end) || start == end) return false;
            TimeSpan current = now.TimeOfDay;
            if(start < end) return current >= start && current < end;
            return current >= start || current < end;
        }
        DateTime GetDndEnd(DateTime now) {
            TimeSpan start, end;
            if(!TimeSpan.TryParse(Data.DndStart, CultureInfo.InvariantCulture, out start) || !TimeSpan.TryParse(Data.DndEnd, CultureInfo.InvariantCulture, out end)) return now.AddHours(1);
            DateTime endToday = now.Date.Add(end);
            if(start < end) return endToday;
            return now.TimeOfDay >= start ? endToday.AddDays(1) : endToday;
        }

        void AddSnooze(NotificationItem item, DateTime dueAt) {
            Data.Snoozes.Add(new SnoozedNotification {
                DueAt = dueAt.ToString("o", CultureInfo.InvariantCulture),
                Message = item.Message, Category = item.Category, SoundEnabled = item.SoundEnabled
            });
        }
        public void Snooze(List<NotificationItem> items, int minutes) {
            DateTime dueAt = DateTime.Now.AddMinutes(minutes);
            foreach(var item in items) AddSnooze(item, dueAt);
            try { Save(); tray.ShowBalloonTip(2000, "轻提醒", minutes + " 分钟后再次提醒", ToolTipIcon.Info); }
            catch(Exception e) { MessageBox.Show("稍后提醒未能保存：" + e.Message, "轻提醒"); }
        }

        public void Test() {
            ShowPopup(new List<NotificationItem> { new NotificationItem("这是一条测试提醒。\r\n到点了，记得休息！", "其他", true) }, DateTime.Now.ToString("HH:mm"));
        }
        void ShowPopup(List<NotificationItem> items, string time) {
            if(items == null || items.Count == 0) return;
            if(popup != null && !popup.IsDisposed) popup.AppendItems(items, time);
            else { popup = new ReminderPopup(items, time, Snooze); popup.Show(); }
            if(Data.SoundEnabled && items.Any(x => x.SoundEnabled) && !IsDndActive(DateTime.Now)) SoftSounds.Play(Data.SoundType);
        }

        protected override void ExitThreadCore() {
            exiting = true;
            try { lastCheckAt = DateTime.Now; Data.LastCheckAt = lastCheckAt.ToString("o", CultureInfo.InvariantCulture); Save(); } catch { }
            timer.Stop(); timer.Dispose();
            if(window != null && !window.IsDisposed) window.Dispose();
            if(popup != null && !popup.IsDisposed) popup.Dispose();
            tray.Visible = false; tray.Dispose();
            base.ExitThreadCore();
        }
    }

    sealed class SettingsWindow : Form {
        readonly ReminderApp app;
        readonly DataGridView grid;
        readonly CheckBox startup;
        readonly Label status;
        CheckBox globalSound;
        ComboBox soundType;
        CheckBox dndEnabled;
        DateTimePicker dndStart;
        DateTimePicker dndEnd;
        ComboBox dndBehavior;

        public SettingsWindow(ReminderApp context) {
            app = context;
            Text = "轻提醒 — 定时提醒";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(900, 570); MinimumSize = new Size(720, 440);
            Font = new Font("Microsoft YaHei UI", 9.5F);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 2 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(new Label { Text = "轻提醒", Font = new Font(Font.FontFamily, 17F, FontStyle.Bold), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft },0,0);
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var listTab = new TabPage("提醒列表");
            var listLayout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 1, RowCount = 2 };
            listLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); listLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, BackgroundColor = SystemColors.Window, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells };
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "状态", Width = 58, SortMode = DataGridViewColumnSortMode.NotSortable });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "时间", Width = 65, SortMode = DataGridViewColumnSortMode.NotSortable });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "分类", Width = 65, SortMode = DataGridViewColumnSortMode.NotSortable });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "重复方式", Width = 145, SortMode = DataGridViewColumnSortMode.NotSortable });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "声音", Width = 55, SortMode = DataGridViewColumnSortMode.NotSortable });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "提醒内容", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, SortMode = DataGridViewColumnSortMode.NotSortable, DefaultCellStyle = new DataGridViewCellStyle { WrapMode = DataGridViewTriState.True } });
            grid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e) { if(e.RowIndex >= 0) Edit(); };
            listLayout.Controls.Add(grid,0,0);
            var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 39)); bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true, Padding = new Padding(0,3,0,0) };
            AddButton(buttons,"添加",delegate { Add(); }); AddButton(buttons,"编辑",delegate { Edit(); }); AddButton(buttons,"启用/暂停",delegate { Toggle(); }); AddButton(buttons,"删除",delegate { Delete(); }); AddButton(buttons,"测试弹窗",delegate { app.Test(); }); AddButton(buttons,"导出 JSON",delegate { ExportBackup(); }); AddButton(buttons,"导入 JSON",delegate { ImportBackup(); });
            bottom.Controls.Add(buttons,0,0);
            var statusPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            bool start = false; try { start = app.StartupEnabled(); } catch { start = app.Data.Startup; }
            startup = new CheckBox { Text = "登录 Windows 时自动启动", AutoSize = true, Checked = start, Margin = new Padding(3,3,12,3) };
            startup.CheckedChanged += StartupChanged;
            status = new Label { AutoSize = true, Margin = new Padding(0,5,0,0), ForeColor = SystemColors.GrayText };
            statusPanel.Controls.Add(startup); statusPanel.Controls.Add(status); bottom.Controls.Add(statusPanel,0,1);
            listLayout.Controls.Add(bottom,0,1); listTab.Controls.Add(listLayout);
            var settingsTab = new TabPage("声音与勿扰");
            BuildSettingsTab(settingsTab);
            tabs.TabPages.Add(listTab); tabs.TabPages.Add(settingsTab);
            layout.Controls.Add(tabs,0,1); Controls.Add(layout);
            RefreshRows(null);
        }

        void BuildSettingsTab(TabPage page) {
            var outer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(14) };
            var soundBox = new GroupBox { Text = "声音提醒", Width = 790, Height = 125, Padding = new Padding(12) };
            var soundPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, Padding = new Padding(4) };
            globalSound = new CheckBox { Text = "启用声音提醒", AutoSize = true, Checked = app.Data.SoundEnabled, Margin = new Padding(3,8,18,3) };
            soundType = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Margin = new Padding(3,4,8,3) };
            soundType.Items.AddRange(new object[] { "轻柔双音铃声", "柔和木琴声", "清晰提示音" });
            soundType.SelectedIndex = app.Data.SoundType == "Wood" ? 1 : (app.Data.SoundType == "Clear" ? 2 : 0);
            var preview = new Button { Text = "试听", AutoSize = true, Margin = new Padding(3,3,12,3) };
            preview.Click += delegate { SoftSounds.Play(soundType.SelectedIndex == 1 ? "Wood" : (soundType.SelectedIndex == 2 ? "Clear" : "SoftDouble")); };
            soundPanel.Controls.Add(globalSound); soundPanel.Controls.Add(new Label { Text = "提示音", AutoSize = true, Margin = new Padding(3,9,3,3) }); soundPanel.Controls.Add(soundType); soundPanel.Controls.Add(preview);
            soundPanel.Controls.Add(new Label { Text = "每条提醒也可以单独关闭声音", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3,9,3,3) });
            soundBox.Controls.Add(soundPanel); outer.Controls.Add(soundBox);

            var dndBox = new GroupBox { Text = "勿扰时间", Width = 790, Height = 190, Padding = new Padding(12) };
            var dndPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 3, Padding = new Padding(4) };
            dndPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 115)); dndPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150)); dndPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 115)); dndPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            dndPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); dndPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); dndPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            dndEnabled = new CheckBox { Text = "启用勿扰时间", AutoSize = true, Checked = app.Data.DndEnabled, Anchor = AnchorStyles.Left };
            dndPanel.Controls.Add(dndEnabled,0,0); dndPanel.SetColumnSpan(dndEnabled,2);
            dndPanel.Controls.Add(new Label { Text = "开始时间", AutoSize = true, Anchor = AnchorStyles.Left },0,1);
            dndStart = MakeTimePicker(app.Data.DndStart); dndPanel.Controls.Add(dndStart,1,1);
            dndPanel.Controls.Add(new Label { Text = "结束时间", AutoSize = true, Anchor = AnchorStyles.Left },2,1);
            dndEnd = MakeTimePicker(app.Data.DndEnd); dndPanel.Controls.Add(dndEnd,3,1);
            dndPanel.Controls.Add(new Label { Text = "勿扰期间的处理", AutoSize = true, Anchor = AnchorStyles.Left },0,2);
            dndBehavior = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, Anchor = AnchorStyles.Left };
            dndBehavior.Items.AddRange(new object[] { "只静音，照常弹窗", "延迟到勿扰结束后" }); dndBehavior.SelectedIndex = app.Data.DndBehavior == "Delay" ? 1 : 0;
            dndPanel.Controls.Add(dndBehavior,1,2); dndPanel.SetColumnSpan(dndBehavior,3);
            dndBox.Controls.Add(dndPanel); outer.Controls.Add(dndBox);
            var note = new Label { AutoSize = true, MaximumSize = new Size(760,0), ForeColor = SystemColors.GrayText, Text = "勿扰时间支持跨午夜，例如 23:00 至 08:00。选择“延迟”时，期间到期的提醒会在勿扰结束后显示。" , Margin = new Padding(4,8,4,8) };
            outer.Controls.Add(note);
            var save = new Button { Text = "保存声音与勿扰设置", AutoSize = true, MinimumSize = new Size(160,34), Margin = new Padding(4,8,4,4) };
            save.Click += delegate { SaveGlobalSettings(); };
            outer.Controls.Add(save);
            page.Controls.Add(outer);
        }

        static DateTimePicker MakeTimePicker(string value) {
            var picker = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Width = 110 };
            DateTime parsed;
            if(DateTime.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) picker.Value = DateTime.Today.Add(parsed.TimeOfDay);
            return picker;
        }
        void SaveGlobalSettings() {
            app.Data.SoundEnabled = globalSound.Checked;
            app.Data.SoundType = soundType.SelectedIndex == 1 ? "Wood" : (soundType.SelectedIndex == 2 ? "Clear" : "SoftDouble");
            app.Data.DndEnabled = dndEnabled.Checked;
            app.Data.DndStart = dndStart.Value.ToString("HH:mm", CultureInfo.InvariantCulture);
            app.Data.DndEnd = dndEnd.Value.ToString("HH:mm", CultureInfo.InvariantCulture);
            app.Data.DndBehavior = dndBehavior.SelectedIndex == 1 ? "Delay" : "Mute";
            try { app.Save(); status.Text = "声音与勿扰设置已保存"; }
            catch(Exception ex) { MessageBox.Show(this, ex.Message, "保存失败"); }
        }

        void AddButton(FlowLayoutPanel panel, string label, EventHandler action) { var button = new Button { Text = label, AutoSize = true, MinimumSize = new Size(66,29), Margin = new Padding(3,2,3,2) }; button.Click += action; panel.Controls.Add(button); }
        void StartupChanged(object sender, EventArgs e) {
            try { app.SetStartup(startup.Checked); app.Save(); }
            catch(Exception ex) { MessageBox.Show(this, ex.Message, "设置失败"); startup.CheckedChanged -= StartupChanged; try { startup.Checked = app.StartupEnabled(); } catch {} startup.CheckedChanged += StartupChanged; }
        }
        Reminder Selected() { if (grid.SelectedRows.Count == 0) return null; return grid.SelectedRows[0].Tag as Reminder; }
        void RefreshRows(Reminder selected) {
            grid.Rows.Clear();
            foreach(var r in app.Data.Reminders.OrderBy(x => x.Time)) {
                int i = grid.Rows.Add(r.Enabled ? "启用" : "暂停", r.Time, r.Category, RepeatText(r), r.SoundEnabled ? "开启" : "关闭", r.Message);
                grid.Rows[i].Tag = r;
            }
            grid.ClearSelection();
            if (selected != null) foreach(DataGridViewRow row in grid.Rows) if (row.Tag == selected) { row.Selected = true; grid.CurrentCell = row.Cells[0]; break; }
            string pause = "";
            DateTime until;
            if(DateTime.TryParse(app.Data.PauseUntil, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out until) && until > DateTime.Now) pause = " · 暂停至 " + until.ToString("HH:mm");
            status.Text = app.Data.Reminders.Count + " 条提醒 · 关闭窗口后继续运行" + pause;
        }
        static string RepeatText(Reminder r) {
            string mode = String.IsNullOrEmpty(r.RepeatMode) ? "Daily" : r.RepeatMode;
            if (mode == "Once") return "仅一次 · " + r.OnceDate;
            if (mode == "Weekly") {
                var names = new[] { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };
                var selected = (r.WeekDays ?? "").Split(',').Where(x => x.Length > 0).Select(x => { int n; return Int32.TryParse(x, out n) && n >= 0 && n <= 6 ? new { Day = n, Order = n == 0 ? 7 : n, Name = names[n] } : null; }).Where(x => x != null).OrderBy(x => x.Order).Select(x => x.Name).ToArray();
                return "每周 " + (selected.Length == 0 ? "未选择" : String.Join("、", selected));
            }
            return "每天";
        }
        void SaveRefresh(Reminder r) { try { app.Save(); } catch(Exception ex) { MessageBox.Show(this, "当前修改暂未写入磁盘：" + ex.Message, "保存失败"); } RefreshRows(r); }
        void Add() { var r = new Reminder(); using(var editor = new EditWindow(r)) if(editor.ShowDialog(this) == DialogResult.OK) { if(r.RepeatMode == "Once") r.LastDate = "Pending"; app.Data.Reminders.Add(r); SaveRefresh(r); } }
        void Edit() {
            var r = Selected(); if(r == null) return;
            string oldSchedule = r.Time + "|" + r.RepeatMode + "|" + r.OnceDate + "|" + r.WeekDays;
            using(var editor = new EditWindow(r)) if(editor.ShowDialog(this) == DialogResult.OK) {
                string newSchedule = r.Time + "|" + r.RepeatMode + "|" + r.OnceDate + "|" + r.WeekDays;
                if(oldSchedule != newSchedule) r.LastDate = r.RepeatMode == "Once" ? "Pending" : "";
                SaveRefresh(r);
            }
        }
        void Toggle() { var r = Selected(); if(r == null) return; r.Enabled = !r.Enabled; SaveRefresh(r); }
        void Delete() { var r = Selected(); if(r == null) return; if(MessageBox.Show(this,"确定删除这条提醒？","删除提醒",MessageBoxButtons.YesNo,MessageBoxIcon.Question) == DialogResult.Yes) { app.Data.Reminders.Remove(r); SaveRefresh(null); } }

        void ExportBackup() {
            using(var dialog = new SaveFileDialog { Filter = "JSON 备份文件 (*.json)|*.json", FileName = "TinyReminder_Backup_" + DateTime.Now.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture) + ".json", Title = "导出轻提醒配置" }) {
                if(dialog.ShowDialog(this) != DialogResult.OK) return;
                try { using(var stream = File.Create(dialog.FileName)) new DataContractJsonSerializer(typeof(Settings)).WriteObject(stream, app.Data); status.Text = "备份已导出：" + Path.GetFileName(dialog.FileName); }
                catch(Exception ex) { MessageBox.Show(this, "导出失败：" + ex.Message, "轻提醒"); }
            }
        }
        void RefreshGlobalControls() {
            globalSound.Checked = app.Data.SoundEnabled;
            soundType.SelectedIndex = app.Data.SoundType == "Wood" ? 1 : (app.Data.SoundType == "Clear" ? 2 : 0);
            dndEnabled.Checked = app.Data.DndEnabled;
            DateTime parsed;
            if(DateTime.TryParseExact(app.Data.DndStart, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) dndStart.Value = DateTime.Today.Add(parsed.TimeOfDay);
            if(DateTime.TryParseExact(app.Data.DndEnd, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) dndEnd.Value = DateTime.Today.Add(parsed.TimeOfDay);
            dndBehavior.SelectedIndex = app.Data.DndBehavior == "Delay" ? 1 : 0;
        }

        void ImportBackup() {
            using(var dialog = new OpenFileDialog { Filter = "JSON 备份文件 (*.json)|*.json", Title = "导入轻提醒配置" }) {
                if(dialog.ShowDialog(this) != DialogResult.OK) return;
                if(MessageBox.Show(this, "导入会替换当前提醒和声音/勿扰设置。建议先导出当前配置备份。确定继续吗？", "恢复配置", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                try {
                    Settings imported;
                    using(var stream = File.OpenRead(dialog.FileName)) imported = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(stream);
                    if(imported == null) throw new InvalidOperationException("备份文件内容为空。");
                    if(imported.Reminders != null && imported.Reminders.Count > 1000) throw new InvalidOperationException("提醒数量超过 1000 条，已取消导入。");
                    app.ApplyImportedSettings(imported);
                    startup.Checked = app.Data.Startup;
                    RefreshGlobalControls();
                    RefreshRows(null);
                    MessageBox.Show(this, "配置恢复成功。", "轻提醒", MessageBoxButtons.OK, MessageBoxIcon.Information);
                } catch(Exception ex) { MessageBox.Show(this, "导入失败，当前配置未主动替换：\r\n" + ex.Message, "轻提醒", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            }
        }
    }

    sealed class EditWindow : Form {
        readonly DateTimePicker time;
        readonly DateTimePicker onceDate;
        readonly ComboBox repeat;
        readonly CheckBox[] weekdays;
        readonly TextBox message;
        readonly CheckBox enabled;
        readonly CheckBox soundEnabled;
        readonly ComboBox category;
        readonly TableLayoutPanel layout;
        readonly int[] dayValues = new[] { 1,2,3,4,5,6,0 };

        public EditWindow(Reminder r) {
            Text = "设置提醒"; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            ClientSize = new Size(470,560); Font = new Font("Microsoft YaHei UI", 9.5F);
            layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 12 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            int[] heights = new[] { 23,34,23,34,38,60,23,34,23,130,36,40 };
            foreach(int h in heights) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
            layout.Controls.Add(new Label { Text = "提醒时间（24 小时制）", AutoSize = true },0,0);
            time = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Width = 135 };
            DateTime parsed; if(DateTime.TryParseExact(r.Time,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out parsed)) time.Value = DateTime.Today.Add(parsed.TimeOfDay);
            layout.Controls.Add(time,0,1);
            layout.Controls.Add(new Label { Text = "重复方式", AutoSize = true },0,2);
            repeat = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
            repeat.Items.AddRange(new object[]{"提醒一次（完成后自动删除）","每天","每周指定星期"});
            string mode = String.IsNullOrEmpty(r.RepeatMode) ? "Daily" : r.RepeatMode;
            repeat.SelectedIndex = mode == "Weekly" ? 2 : (mode == "Daily" ? 1 : 0);
            repeat.SelectedIndexChanged += delegate { UpdateScheduleRows(); };
            layout.Controls.Add(repeat,0,3);
            var datePanel = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0,4,0,0) };
            datePanel.Controls.Add(new Label { Text = "提醒日期", AutoSize = true, Margin = new Padding(0,5,12,0) });
            onceDate = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 145, MinDate = DateTime.Today };
            DateTime parsedDate;
            if(DateTime.TryParseExact(r.OnceDate,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out parsedDate) && parsedDate.Date >= DateTime.Today) onceDate.Value = parsedDate.Date;
            datePanel.Controls.Add(onceDate); layout.Controls.Add(datePanel,0,4);
            var daysPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, Padding = new Padding(0,3,0,0) };
            weekdays = new CheckBox[7];
            string[] dayNames = new[]{"周一","周二","周三","周四","周五","周六","周日"};
            string[] storedDays = (r.WeekDays ?? "").Split(',');
            for(int i=0;i<7;i++) { weekdays[i] = new CheckBox { Text = dayNames[i], AutoSize = true, Margin = new Padding(2,3,8,2), Checked = storedDays.Contains(dayValues[i].ToString(CultureInfo.InvariantCulture)) }; daysPanel.Controls.Add(weekdays[i]); }
            layout.Controls.Add(daysPanel,0,5);
            layout.Controls.Add(new Label { Text = "提醒分类", AutoSize = true },0,6);
            category = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
            category.Items.AddRange(new object[]{"学习","工作","生活","其他"});
            int categoryIndex = category.Items.IndexOf(r.Category); category.SelectedIndex = categoryIndex >= 0 ? categoryIndex : 3;
            layout.Controls.Add(category,0,7);
            layout.Controls.Add(new Label { Text = "提醒内容", AutoSize = true },0,8);
            message = new TextBox { Text = r.Message, Multiline = true, MaxLength = 500, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
            layout.Controls.Add(message,0,9);
            var options = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            soundEnabled = new CheckBox { Text = "播放提示音", Checked = r.SoundEnabled, AutoSize = true, Margin = new Padding(2,7,16,2) };
            enabled = new CheckBox { Text = "启用这条提醒", Checked = r.Enabled, AutoSize = true, Margin = new Padding(2,7,2,2) };
            options.Controls.Add(soundEnabled); options.Controls.Add(enabled); layout.Controls.Add(options,0,10);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var ok = new Button { Text = "保存", AutoSize = true, MinimumSize = new Size(75,29) }; var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(75,29) };
            ok.Click += delegate {
                if(String.IsNullOrWhiteSpace(message.Text)) { MessageBox.Show(this,"请输入提醒内容。"); return; }
                if(repeat.SelectedIndex == 2 && !weekdays.Any(x => x.Checked)) { MessageBox.Show(this,"请选择至少一个星期几。"); return; }
                r.Time = time.Value.ToString("HH:mm",CultureInfo.InvariantCulture);
                r.Message = message.Text.Trim(); r.Enabled = enabled.Checked; r.SoundEnabled = soundEnabled.Checked;
                r.Category = category.SelectedItem == null ? "其他" : category.SelectedItem.ToString();
                r.RepeatMode = repeat.SelectedIndex == 2 ? "Weekly" : (repeat.SelectedIndex == 1 ? "Daily" : "Once");
                r.OnceDate = onceDate.Value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                r.WeekDays = String.Join(",", weekdays.Select((x,i) => new { x, Day = dayValues[i] }).Where(x => x.x.Checked).Select(x => x.Day.ToString(CultureInfo.InvariantCulture)).ToArray());
                DialogResult = DialogResult.OK; Close();
            };
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel); layout.Controls.Add(buttons,0,11); Controls.Add(layout);
            AcceptButton = ok; CancelButton = cancel; UpdateScheduleRows();
        }
        void UpdateScheduleRows() {
            bool once = repeat.SelectedIndex == 0;
            bool weekly = repeat.SelectedIndex == 2;
            layout.RowStyles[4].Height = once ? 38 : 0;
            layout.RowStyles[5].Height = weekly ? 60 : 0;
            layout.PerformLayout();
        }
    }

    sealed class ReminderPopup : Form {
        readonly TextBox body;
        readonly Label heading;
        readonly System.Windows.Forms.Timer dismiss;
        readonly List<NotificationItem> items = new List<NotificationItem>();
        readonly Action<List<NotificationItem>, int> snoozeAction;
        public ReminderPopup(List<NotificationItem> initial, string time, Action<List<NotificationItem>, int> onSnooze) {
            snoozeAction = onSnooze;
            items.AddRange(initial);
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Microsoft YaHei UI", 10F); BackColor = Color.FromArgb(247,248,250);
            ClientSize = new Size(390,220);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14,10,14,10), ColumnCount = 1, RowCount = 3 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,32)); layout.RowStyles.Add(new RowStyle(SizeType.Percent,100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
            heading = new Label { Text = "时间提醒  ·  " + time, Dock = DockStyle.Fill, Font = new Font(Font.FontFamily,11F,FontStyle.Bold), ForeColor = Color.FromArgb(26,72,138) };
            body = new TextBox { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = BackColor, ForeColor = Color.FromArgb(30,34,40), Dock = DockStyle.Fill, TabStop = false };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0,4,0,0) };
            var close = new Button { Text = "知道了", AutoSize = true, MinimumSize = new Size(76,28) }; close.Click += delegate { Close(); };
            buttons.Controls.Add(close);
            AddSnoozeButton(buttons, "5分钟", 5); AddSnoozeButton(buttons, "10分钟", 10); AddSnoozeButton(buttons, "30分钟", 30);
            layout.Controls.Add(heading,0,0); layout.Controls.Add(body,0,1); layout.Controls.Add(buttons,0,2); Controls.Add(layout);
            dismiss = new System.Windows.Forms.Timer { Interval = 60000 }; dismiss.Tick += delegate { Close(); }; dismiss.Start();
            RefreshBody();
            var area = Screen.PrimaryScreen.WorkingArea; Location = new Point(Math.Max(area.Left,area.Right-Width-14),Math.Max(area.Top,area.Bottom-Height-14));
            Shown += delegate { var a = Screen.PrimaryScreen.WorkingArea; Location = new Point(Math.Max(a.Left,a.Right-Width-14),Math.Max(a.Top,a.Bottom-Height-14)); };
        }
        void AddSnoozeButton(FlowLayoutPanel panel, string text, int minutes) {
            var button = new Button { Text = text, AutoSize = true, MinimumSize = new Size(65,28) };
            button.Click += delegate { snoozeAction(new List<NotificationItem>(items), minutes); Close(); };
            panel.Controls.Add(button);
        }
        void RefreshBody() {
            body.Text = String.Join("\r\n\r\n", items.Select(x => "【" + x.Category + "】 " + x.Message).ToArray());
            body.SelectionStart = 0; body.ScrollToCaret();
        }
        public void AppendItems(List<NotificationItem> additions, string time) {
            items.AddRange(additions); heading.Text = "时间提醒  ·  " + time; RefreshBody(); dismiss.Stop(); dismiss.Start();
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x00000080; return p; } }
        protected override void Dispose(bool disposing) { if(disposing && dismiss != null) { dismiss.Stop(); dismiss.Dispose(); } base.Dispose(disposing); }
    }
}
