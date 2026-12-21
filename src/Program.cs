// 바탕화면 구글 캘린더 — 시작점과 알림 영역(트레이) 아이콘
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DesktopGCal
{
    static class Program
    {
        public const string Title = "바탕화면 구글 캘린더";

        public const string Version = "2.0.0";
        public const string ShowEventName = "Local\\DesktopGCal.ShowSettings";
        static bool errorShown;

        [STAThread]
        static void Main(string[] args)
        {
            try
            {
                RunApp();
            }
            catch (Exception ex)
            {
                // 시작하다가 멈추면 아무것도 안 보이고 끝나 버리므로, 이유를 화면에 알립니다.
                Log.Error("시작", ex);
                ShowError("프로그램을 시작하지 못했습니다.", ex);
            }
        }

        // 오류를 창으로 알립니다. Ctrl+C 로 내용을 복사할 수 있습니다.
        public static void ShowError(string headline, Exception ex)
        {
            string logPath = "";
            try { logPath = AppPaths.LogFile; } catch (Exception) { }
            try
            {
                MessageBox.Show(headline + "\n\n" + ex.GetType().Name + ": " + ex.Message
                    + "\n\n이 창에서 Ctrl+C 를 누르면 내용이 복사됩니다.\n자세한 기록: " + logPath,
                    Title + " " + Version, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception) { }
        }

        static void RunApp()
        {
            Wallpaper.InitDpi();
            bool created;
            using (Mutex mutex = new Mutex(true, "Local\\DesktopGCal.SingleInstance", out created))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (!created)
                {
                    // 이미 실행 중이면 그쪽에 설정 창을 열어 달라고 알리고 끝냅니다.
                    bool signaled = false;
                    try
                    {
                        using (EventWaitHandle ev = EventWaitHandle.OpenExisting(ShowEventName))
                        {
                            ev.Set();
                            signaled = true;
                        }
                    }
                    catch (Exception) { }
                    if (!signaled)
                    {
                        MessageBox.Show("이미 실행 중입니다. 작업 표시줄 오른쪽 알림 영역(∧ 안쪽)의 달력 아이콘을 두 번 눌러 주세요.", Title,
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    return;
                }
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    Log.Error("화면 스레드", e.Exception);
                    // 같은 오류 창이 계속 뜨지 않게 한 번만 알립니다.
                    if (!errorShown)
                    {
                        errorShown = true;
                        ShowError("프로그램에서 오류가 났습니다.", e.Exception);
                    }
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    Exception ex = e.ExceptionObject as Exception;
                    if (ex != null) Log.Error("처리 못 한 오류", ex);
                };
                Log.Write("시작 v" + Version + " · " + Environment.OSVersion.VersionString + " · .NET " + Environment.Version
                    + (Environment.Is64BitProcess ? " · 64비트" : " · 32비트"));
                using (TrayContext ctx = new TrayContext())
                {
                    Application.Run(ctx);
                }
                Log.Write("끝");
            }
        }
    }

    public class TrayContext : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "DesktopGCal";

        readonly NotifyIcon tray;
        readonly Control marshal;
        readonly System.Windows.Forms.Timer timer;
        readonly Icon icon;
        ToolStripMenuItem autoStartItem;
        ToolStripMenuItem pauseItem;
        ToolStripMenuItem refreshItem;
        RefreshDialog refreshDialog;
        AddEventDialog addDialog;
        PositionForm positionForm;
        readonly System.Windows.Forms.Timer soonTimer;   // 화면 구성이 바뀐 뒤 곧바로 다시 그리기

        // 이 프로그램에서 방금 넣은 일정. 구글에서 다시 읽은 목록에 나타날 때까지 달력에 같이 그립니다.
        class PendingAdd
        {
            public CalEvent Ev;
            public DateTime At;
        }
        readonly List<PendingAdd> pending = new List<PendingAdd>();

        Settings settings;
        List<CalEvent> events;
        SettingsForm form;
        EventWaitHandle showEvent;
        volatile bool closing;

        bool fetching;
        bool fetchAgain;
        DateTime nextFetch = DateTime.MinValue;
        DateTime lastFetchOk = DateTime.MinValue;
        bool authRequired;
        bool authBalloonShown;
        string lastError = "";
        string lastSignature;
        DateTime rerenderAt = DateTime.MaxValue;

        public TrayContext()
        {
            settings = Settings.Load();
            events = CalendarService.LoadCache();

            marshal = new Control();
            marshal.CreateControl();
            IntPtr forceHandle = marshal.Handle;

            icon = MakeIcon();
            tray = new NotifyIcon();
            tray.Icon = icon;
            tray.Text = Program.Title;
            tray.ContextMenuStrip = BuildMenu();
            tray.DoubleClick += delegate(object s, EventArgs e) { ShowSettings(); };
            tray.Visible = true;

            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.TimeChanged += OnTimeChanged;

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 15000;
            timer.Tick += delegate(object s, EventArgs e) { Tick(); };
            timer.Start();

            soonTimer = new System.Windows.Forms.Timer();
            soonTimer.Interval = 3000;
            soonTimer.Tick += delegate(object s, EventArgs e)
            {
                soonTimer.Stop();
                lastSignature = null;
                Rerender();
            };

            StartShowListener();

            if (settings.Mode.Length == 0)
            {
                ShowSettings();
                Balloon("설정 창이 안 보이면 이 달력 아이콘을 두 번 눌러 주세요.", ToolTipIcon.Info);
            }
            else if (!settings.Paused)
            {
                if (events.Count > 0) Rerender();
                nextFetch = DateTime.Now;
                Tick();
            }
        }

        // 프로그램을 한 번 더 실행하면(이미 실행 중일 때) 설정 창을 엽니다.
        void StartShowListener()
        {
            try
            {
                showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
                Thread t = new Thread(delegate()
                {
                    while (true)
                    {
                        try { showEvent.WaitOne(); }
                        catch (Exception) { return; }
                        if (closing) return;
                        Post(delegate { ShowSettings(); });
                    }
                });
                t.IsBackground = true;
                t.Start();
            }
            catch (Exception ex)
            {
                Log.Error("실행 신호 준비", ex);
            }
        }

        // ---------- 메뉴 ----------

        ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("일정 적기…", null, delegate(object s, EventArgs e) { ShowAddEvent(); });
            menu.Items.Add("달력 위치 정하기…", null, delegate(object s, EventArgs e) { ShowPosition(); });
            menu.Items.Add("지금 새로 고침", null, delegate(object s, EventArgs e) { RefreshNow(true); });
            menu.Items.Add("구글 캘린더 열기", null, delegate(object s, EventArgs e) { OpenUrl("https://calendar.google.com/calendar/u/0/r/month"); });
            refreshItem = new ToolStripMenuItem("갱신 시간 바꾸기…");
            refreshItem.Click += delegate(object s, EventArgs e) { ShowRefreshDialog(); };
            menu.Items.Add(refreshItem);
            menu.Items.Add("설정…", null, delegate(object s, EventArgs e) { ShowSettings(); });
            menu.Items.Add(new ToolStripSeparator());

            autoStartItem = new ToolStripMenuItem("윈도우를 켤 때 자동으로 실행");
            autoStartItem.Click += delegate(object s, EventArgs e) { ToggleAutoStart(); };
            menu.Items.Add(autoStartItem);

            pauseItem = new ToolStripMenuItem("달력 끄기 (원래 배경화면으로)");
            pauseItem.Click += delegate(object s, EventArgs e) { TogglePause(); };
            menu.Items.Add(pauseItem);

            menu.Items.Add("기록 폴더 열기", null, delegate(object s, EventArgs e) { OpenUrl(AppPaths.LocalDir); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("끝내기", null, delegate(object s, EventArgs e) { ExitThread(); });

            menu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                autoStartItem.Checked = IsAutoStart();
                refreshItem.Text = "갱신 시간 바꾸기… (지금 " + settings.RefreshMinutes + "분마다)";
                pauseItem.Text = settings.Paused ? "달력 다시 켜기" : "달력 끄기 (원래 배경화면으로)";
            };
            return menu;
        }

        static void OpenUrl(string target)
        {
            try { Process.Start(target); }
            catch (Exception ex) { Log.Error("열기", ex); }
        }

        bool IsAutoStart()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    return key != null && key.GetValue(RunName) != null;
                }
            }
            catch (Exception) { return false; }
        }

        void ToggleAutoStart()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (key.GetValue(RunName) != null) key.DeleteValue(RunName, false);
                    else key.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
                }
            }
            catch (Exception ex)
            {
                Log.Error("자동 실행 설정", ex);
                MessageBox.Show("자동 실행 설정을 바꾸지 못했습니다: " + ex.Message, Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void TogglePause()
        {
            if (!settings.Paused)
            {
                settings.Paused = true;
                bool ok = Wallpaper.Restore(settings);   // 설정도 저장합니다.
                lastSignature = null;
                if (!ok) Balloon("원래 배경화면 그림을 찾지 못했습니다. 윈도우 설정 > 개인 설정 > 배경에서 직접 골라 주세요.", ToolTipIcon.Warning);
            }
            else
            {
                settings.Paused = false;
                try { settings.Save(); } catch (Exception ex) { Log.Error("설정 저장", ex); }
                lastSignature = null;
                Rerender();
                RefreshNow(false);
            }
        }

        void ShowSettings()
        {
            try
            {
                if (form != null && !form.IsDisposed)
                {
                    BringToFront(form);
                    return;
                }
                form = new SettingsForm(settings.Clone(), icon, StatusLine());
                form.Saved += delegate(Settings updated) { ApplySettings(updated); };
                form.PositionRequested += delegate { ShowPosition(); };
                form.FormClosed += delegate(object s, FormClosedEventArgs e) { form = null; };
                form.Show();
                BringToFront(form);
            }
            catch (Exception ex)
            {
                Log.Error("설정 창 열기", ex);
                form = null;
                Program.ShowError("설정 창을 열지 못했습니다.", ex);
            }
        }

        // 일정 하나를 적어 구글 캘린더에 넣는 작은 창
        void ShowAddEvent()
        {
            try
            {
                if (addDialog != null && !addDialog.IsDisposed)
                {
                    BringToFront(addDialog);
                    return;
                }
                addDialog = new AddEventDialog(icon);
                // 바로 넣었으면 곧바로, 브라우저로 넘겼으면 저장할 시간을 두고 새로 읽습니다.
                addDialog.Added += delegate(string title, DateTime day) { OnEventAdded(title, day); };
                addDialog.OpenedBrowser += delegate { if (settings.Mode.Length > 0 && !settings.Paused) nextFetch = DateTime.Now.AddSeconds(60); };
                addDialog.FormClosed += delegate(object s, FormClosedEventArgs e) { addDialog = null; };
                addDialog.Show();
                BringToFront(addDialog);
            }
            catch (Exception ex)
            {
                Log.Error("일정 적기 창 열기", ex);
                addDialog = null;
                Program.ShowError("일정 적기 창을 열지 못했습니다.", ex);
            }
        }

        // 방금 넣은 일정을 다음 읽기를 기다리지 않고 달력에 바로 그립니다.
        void OnEventAdded(string title, DateTime day)
        {
            CalEvent ev = new CalEvent();
            ev.Title = title;
            ev.AllDay = true;
            ev.Start = day.Date;
            ev.End = day.Date.AddDays(1);
            ev.ColorHex = AddedColor(title);
            ev.Order = 1;
            PendingAdd p = new PendingAdd();
            p.Ev = ev;
            p.At = DateTime.Now;
            pending.Add(p);
            if (settings.Mode.Length == 0 || settings.Paused) return;
            if (!HasSame(events, ev)) events.Add(ev);
            Rerender();
            nextFetch = DateTime.Now.AddSeconds(3);
        }

        // 넣은 일정을 달력에 칠할 색: 구글에 넣은 색(빨강, colorId 11)과 맞춥니다.
        // 비공개 주소 방식은 색을 규칙으로 칠하므로 그 규칙을 따릅니다.
        string AddedColor(string title)
        {
            if (settings.Mode == "ical")
            {
                if (settings.DoneMarker.Length > 0 && title.IndexOf(settings.DoneMarker, StringComparison.OrdinalIgnoreCase) >= 0) return settings.DoneColor;
                foreach (FeedConfig f in settings.Feeds) if (!f.Holiday && !string.IsNullOrEmpty(f.Color)) return f.Color;
            }
            return "#D50000";
        }

        static bool HasSame(List<CalEvent> list, CalEvent ev)
        {
            foreach (CalEvent e in list)
                if (e.AllDay && e.Start == ev.Start && string.Equals(e.Title, ev.Title, StringComparison.Ordinal)) return true;
            return false;
        }

        // 새로 읽은 목록에 아직 안 나온 '방금 넣은 일정'을 더합니다.
        // 구글 로그인 방식은 넣자마자 읽히므로 2분, 비공개 주소는 구글이 늦게 반영할 수 있어 24시간까지 기다립니다.
        void MergePending()
        {
            TimeSpan limit = settings.Mode == "oauth" ? TimeSpan.FromMinutes(2) : TimeSpan.FromHours(24);
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                PendingAdd p = pending[i];
                if (HasSame(events, p.Ev) || DateTime.Now - p.At > limit)
                {
                    pending.RemoveAt(i);
                    continue;
                }
                events.Add(p.Ev);
            }
        }

        // 달력 위치 정하기: 바탕화면 위에 틀을 띄워 마우스로 자리와 크기를 정합니다.
        void ShowPosition()
        {
            try
            {
                if (positionForm != null && !positionForm.IsDisposed)
                {
                    BringToFront(positionForm);
                    positionForm.TopMost = true;
                    return;
                }
                positionForm = new PositionForm(settings, Wallpaper.ListMonitors(), icon);
                positionForm.Chosen += delegate(PositionResult r) { ApplyPosition(r); };
                positionForm.FormClosed += delegate(object s, FormClosedEventArgs e) { positionForm = null; };
                positionForm.Show();
                positionForm.Activate();
            }
            catch (Exception ex)
            {
                Log.Error("달력 위치 창 열기", ex);
                positionForm = null;
                Program.ShowError("달력 위치 창을 열지 못했습니다.", ex);
            }
        }

        void ApplyPosition(PositionResult r)
        {
            settings.MarginLeft = r.Left;
            settings.MarginTop = r.Top;
            settings.MarginRight = r.Right;
            settings.MarginBottom = r.Bottom;
            // '모든 모니터에'가 아니면, 틀을 놓은 모니터에 달력을 그립니다(주 모니터에 놓았으면 '주 모니터에만').
            if (!settings.AllMonitors) settings.MonitorId = r.Primary ? "" : (r.MonitorId ?? "");
            try { settings.Save(); }
            catch (Exception ex)
            {
                Log.Error("설정 저장", ex);
                MessageBox.Show("설정을 저장하지 못했습니다: " + ex.Message, Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            Log.Write("달력 위치를 바꿨습니다: 여백 " + settings.MarginLeft + "/" + settings.MarginTop + "/" + settings.MarginRight + "/" + settings.MarginBottom
                + (settings.AllMonitors ? " · 모든 모니터" : (settings.MonitorId.Length == 0 ? " · 주 모니터" : " · 모니터 " + r.MonitorNumber)));
            if (form != null && !form.IsDisposed) form.SetPosition(settings);
            lastSignature = null;
            Rerender();
        }

        // 구글 캘린더를 새로 읽는 간격만 바꾸는 작은 창
        void ShowRefreshDialog()
        {
            try
            {
                if (refreshDialog != null && !refreshDialog.IsDisposed)
                {
                    BringToFront(refreshDialog);
                    return;
                }
                refreshDialog = new RefreshDialog(icon, settings.RefreshMinutes);
                refreshDialog.Saved += delegate(int minutes) { ApplyRefreshMinutes(minutes); };
                refreshDialog.FormClosed += delegate(object s, FormClosedEventArgs e) { refreshDialog = null; };
                refreshDialog.Show();
                BringToFront(refreshDialog);
            }
            catch (Exception ex)
            {
                Log.Error("갱신 시간 창 열기", ex);
                refreshDialog = null;
                Program.ShowError("갱신 시간 창을 열지 못했습니다.", ex);
            }
        }

        void ApplyRefreshMinutes(int minutes)
        {
            if (minutes < 1) minutes = 1;
            if (minutes > 240) minutes = 240;
            settings.RefreshMinutes = minutes;
            try { settings.Save(); }
            catch (Exception ex)
            {
                Log.Error("설정 저장", ex);
                MessageBox.Show("설정을 저장하지 못했습니다: " + ex.Message, Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            Log.Write("갱신 시간을 " + minutes + "분으로 바꿨습니다.");
            // 설정 창이 열려 있으면 그쪽 숫자도 맞춥니다(나중에 저장할 때 옛 값으로 되돌아가지 않게).
            if (form != null && !form.IsDisposed) form.SetRefreshMinutes(minutes);
            // 바꾼 간격은 바로 적용합니다: 지금 한 번 읽고, 그다음부터 새 간격으로 읽습니다.
            if (settings.Mode.Length > 0 && !settings.Paused) RefreshNow(false);
        }

        static void BringToFront(Form f)
        {
            if (f.WindowState == FormWindowState.Minimized) f.WindowState = FormWindowState.Normal;
            // 다른 창 뒤에 깔리지 않게 잠깐 맨 위로 올렸다가 풉니다.
            f.TopMost = true;
            f.TopMost = false;
            f.BringToFront();
            f.Activate();
        }

        void ApplySettings(Settings updated)
        {
            // 백업 정보와 끄기 상태는 실행 중인 쪽이 맞습니다.
            updated.BackupTaken = settings.BackupTaken;
            updated.BackupPosition = settings.BackupPosition;
            updated.BackupWallpapers = settings.BackupWallpapers;
            updated.BackupLegacyPath = settings.BackupLegacyPath;
            updated.Paused = false;
            bool sourceChanged = updated.Mode != settings.Mode;
            settings = updated;
            try { settings.Save(); }
            catch (Exception ex)
            {
                Log.Error("설정 저장", ex);
                MessageBox.Show("설정을 저장하지 못했습니다: " + ex.Message, Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (sourceChanged) events = new List<CalEvent>();
            authRequired = false;
            authBalloonShown = false;
            lastError = "";
            lastSignature = null;
            if (settings.Mode.Length == 0) return;
            Rerender();
            RefreshNow(false);
        }

        // ---------- 주기 작업 ----------

        void Tick()
        {
            if (settings.Paused || settings.Mode.Length == 0) return;
            DateTime now = DateTime.Now;
            if (now >= rerenderAt)
            {
                rerenderAt = DateTime.MaxValue;
                lastSignature = null;
                Rerender();
            }
            else
            {
                Rerender();   // 날짜가 바뀌었거나 화면 구성이 바뀌었을 때만 실제로 다시 그립니다.
            }
            if (now >= nextFetch && !fetching) StartFetch();
        }

        void RefreshNow(bool userAsked)
        {
            if (settings.Mode.Length == 0)
            {
                if (userAsked) ShowSettings();
                return;
            }
            if (settings.Paused) return;
            if (fetching) { fetchAgain = true; return; }
            StartFetch();
        }

        void StartFetch()
        {
            fetching = true;
            fetchAgain = false;
            Settings snapshot = settings.Clone();
            DateTime from, to;
            CalendarService.FetchRange(DateTime.Today, snapshot.WeekStartsMonday, out from, out to);
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                FetchResult result = CalendarService.Fetch(snapshot, from, to);
                try
                {
                    marshal.BeginInvoke(new MethodInvoker(delegate { OnFetched(result, snapshot.Mode); }));
                }
                catch (Exception) { }   // 끝내는 중
            });
        }

        void OnFetched(FetchResult result, string mode)
        {
            fetching = false;
            if (mode != settings.Mode)
            {
                // 읽는 동안 연결 방식이 바뀌었으면 버리고 다시 읽습니다.
                nextFetch = DateTime.Now;
                return;
            }
            if (result.Ok)
            {
                events = result.Events;
                CalendarService.SaveCache(events);
                MergePending();
                lastFetchOk = DateTime.Now;
                authRequired = false;
                authBalloonShown = false;
                lastError = result.Warnings.Count > 0 ? result.Warnings[0] : "";
                foreach (string w in result.Warnings) Log.Write("[주의] " + w);
                nextFetch = DateTime.Now.AddMinutes(settings.RefreshMinutes);
            }
            else
            {
                lastError = result.Error;
                Log.Write("일정 읽기 실패: " + result.Error);
                if (result.AuthRequired)
                {
                    authRequired = true;
                    nextFetch = DateTime.Now.AddMinutes(Math.Max(settings.RefreshMinutes, 30));
                    if (!authBalloonShown)
                    {
                        authBalloonShown = true;
                        Balloon("구글 연결이 끊겼습니다. 이 아이콘을 두 번 눌러 설정에서 다시 로그인해 주세요.", ToolTipIcon.Warning);
                    }
                }
                else
                {
                    // 인터넷이 안 되는 등: 잠시 뒤 다시 시도합니다.
                    nextFetch = DateTime.Now.AddMinutes(Math.Min(settings.RefreshMinutes, 2));
                }
            }
            UpdateTooltip();
            if (form != null && !form.IsDisposed) form.SetStatus(StatusLine());
            Rerender();
            if (fetchAgain) StartFetch();
        }

        string StatusLine()
        {
            if (settings.Mode.Length == 0) return "아직 구글 캘린더를 연결하지 않았습니다.";
            if (authRequired) return "구글 연결이 끊겼습니다. 다시 로그인해 주세요.";
            string ok = lastFetchOk == DateTime.MinValue ? "아직 읽지 못함" : "마지막으로 읽은 시각 " + lastFetchOk.ToString("M월 d일 HH:mm", CultureInfo.InvariantCulture);
            if (lastError.Length > 0) return ok + " · " + lastError;
            return ok + " · 일정 " + events.Count + "개";
        }

        void UpdateTooltip()
        {
            string text = Program.Title;
            if (authRequired) text += " · 다시 로그인 필요";
            else if (lastFetchOk != DateTime.MinValue) text += " · " + lastFetchOk.ToString("HH:mm", CultureInfo.InvariantCulture) + " 갱신";
            if (text.Length > 63) text = text.Substring(0, 63);
            try { tray.Text = text; } catch (Exception) { }
        }

        void Balloon(string text, ToolTipIcon kind)
        {
            try { tray.ShowBalloonTip(8000, Program.Title, text, kind); }
            catch (Exception) { }
        }

        // 달력 위에 작게 띄울 알림 문구
        string CurrentNotice()
        {
            if (authRequired) return "구글 연결이 끊겼습니다 · 알림 영역의 달력 아이콘에서 다시 로그인";
            if (lastFetchOk == DateTime.MinValue)
            {
                // 이번 실행에서 아직 한 번도 못 읽은 채 오류가 난 경우(보관해 둔 일정을 그리는 중)
                if (lastError.Length > 0 && events.Count > 0) return "인터넷에서 새로 읽지 못해 지난번 일정을 보여 줍니다";
                return null;
            }
            int staleMinutes = Math.Max(settings.RefreshMinutes * 4, 60);
            if (DateTime.Now - lastFetchOk > TimeSpan.FromMinutes(staleMinutes))
                return "마지막으로 읽은 시각 " + lastFetchOk.ToString("M월 d일 HH:mm", CultureInfo.InvariantCulture);
            return null;
        }

        void Rerender()
        {
            if (settings.Paused || settings.Mode.Length == 0) return;
            try
            {
                DateTime today = DateTime.Today;
                string notice = CurrentNotice();
                string signature = Signature(today, notice);
                if (signature == lastSignature) return;
                Wallpaper.Apply(settings, events, today, notice);
                lastSignature = signature;
            }
            catch (Exception ex)
            {
                Log.Error("배경화면 설정", ex);
            }
        }

        string Signature(DateTime today, string notice)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(today.ToString("yyyyMMdd", CultureInfo.InvariantCulture)).Append('|');
            sb.Append(settings.AppearanceKey()).Append('|');
            sb.Append(Wallpaper.LayoutKey()).Append('|');
            sb.Append(notice ?? "").Append('|');
            foreach (CalEvent e in events)
            {
                sb.Append(e.Title).Append('\u0001').Append(e.Start.Ticks).Append('\u0001').Append(e.End.Ticks).Append('\u0001')
                  .Append(e.AllDay ? '1' : '0').Append(e.ColorHex).Append(e.PublicHoliday ? '1' : '0').Append(e.HolidayCalendar ? '1' : '0').Append('\u0002');
            }
            return sb.ToString();
        }

        // ---------- 시스템 이벤트 ----------

        void Post(MethodInvoker action)
        {
            try { marshal.BeginInvoke(action); }
            catch (Exception) { }
        }

        void OnDisplayChanged(object sender, EventArgs e)
        {
            // 모니터를 꽂거나 해상도가 바뀌면 3초 기다렸다가 다시 그립니다(연달아 오는 신호는 마지막 것만).
            Post(delegate { soonTimer.Stop(); soonTimer.Start(); });
        }

        void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) Post(delegate { nextFetch = DateTime.Now.AddSeconds(20); });
        }

        void OnTimeChanged(object sender, EventArgs e)
        {
            Post(delegate { Rerender(); });
        }

        // ---------- 아이콘 ----------

        static Icon MakeIcon()
        {
            try
            {
                using (Bitmap bmp = new Bitmap(32, 32))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.Clear(Color.Transparent);
                        using (SolidBrush white = new SolidBrush(Color.White))
                        using (SolidBrush blue = new SolidBrush(Color.FromArgb(26, 115, 232)))
                        using (SolidBrush red = new SolidBrush(Color.FromArgb(213, 0, 0)))
                        using (SolidBrush gray = new SolidBrush(Color.FromArgb(97, 97, 97)))
                        {
                            g.FillRectangle(white, 2, 4, 28, 26);
                            g.FillRectangle(blue, 2, 4, 28, 8);
                            g.FillRectangle(gray, 6, 15, 8, 5);
                            g.FillRectangle(red, 17, 15, 9, 5);
                            g.FillRectangle(red, 6, 22, 8, 5);
                            g.FillRectangle(gray, 17, 22, 9, 5);
                        }
                    }
                    IntPtr h = bmp.GetHicon();
                    return Icon.FromHandle(h);
                }
            }
            catch (Exception)
            {
                return SystemIcons.Application;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                closing = true;
                try { if (showEvent != null) showEvent.Set(); } catch (Exception) { }
                SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                SystemEvents.TimeChanged -= OnTimeChanged;
                if (timer != null) timer.Dispose();
                if (soonTimer != null) soonTimer.Dispose();
                if (positionForm != null && !positionForm.IsDisposed) positionForm.Dispose();
                if (tray != null)
                {
                    tray.Visible = false;
                    tray.Dispose();
                }
                if (form != null && !form.IsDisposed) form.Dispose();
                if (marshal != null) marshal.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
