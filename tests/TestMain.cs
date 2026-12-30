// 시험용 실행 파일(리눅스 mono 에서 돌립니다). 배포물에는 넣지 않습니다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using DesktopGCal;

static class TestMain
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 0) { Console.WriteLine("usage"); return 2; }
        switch (args[0])
        {
            case "render": return Render(args);
            case "ics": return IcsDump(args);
            case "oauth": return OAuthFlow(args);
            case "unit": return Unit();
            case "icalfetch": return IcalFetch(args);
            case "monitors": return Monitors(args);
            case "shots": return Shots(args);
        }
        return 2;
    }

    // monitors [out폴더] : 이 PC 의 모니터를 읽어 적고(배경화면은 건드리지 않음), 지어낸 일정으로 모니터별 달력 그림을 저장합니다.
    static int Monitors(string[] a)
    {
        Wallpaper.InitDpi();
        List<MonitorInfo> list = Wallpaper.ListMonitors();
        Console.WriteLine("모니터 " + list.Count + "대");
        Settings s = new Settings();
        List<MonitorInfo> targets = Wallpaper.PickTargets(list, s);
        for (int i = 0; i < list.Count; i++)
        {
            MonitorInfo m = list[i];
            Console.WriteLine("  " + Wallpaper.Describe(m, i + 1) + " 자리 " + m.Bounds + " 작업영역 " + m.WorkArea + " 배율 " + m.Scale.ToString("0.00", CultureInfo.InvariantCulture)
                + " id " + (m.Id.Length > 0 ? "있음" : "없음") + (targets.Contains(m) ? " ←기본 설정에서 달력" : ""));
        }
        foreach (System.Windows.Forms.Screen sc in System.Windows.Forms.Screen.AllScreens)
            Console.WriteLine("  Screen " + sc.Bounds + " 작업영역 " + sc.WorkingArea + (sc.Primary ? " 주" : ""));
        if (a.Length < 2) return 0;
        List<CalEvent> events = FakeEvents();
        int[][] cases = new int[][] { new int[] { 10, 2, 2, 2 }, new int[] { 50, 0, 0, 50 }, new int[] { 60, 55, 2, 2 } };
        for (int i = 0; i < list.Count; i++)
        {
            for (int c = 0; c < cases.Length; c++)
            {
                MonitorInfo m = list[i];
                s.MarginLeft = cases[c][0]; s.MarginTop = cases[c][1]; s.MarginRight = cases[c][2]; s.MarginBottom = cases[c][3];
                RenderRequest q = new RenderRequest();
                q.ImageSize = m.Bounds.Size;
                q.WorkArea = new Rectangle(m.WorkArea.Left - m.Bounds.Left, m.WorkArea.Top - m.Bounds.Top, m.WorkArea.Width, m.WorkArea.Height);
                q.Scale = m.Scale;
                q.Today = new DateTime(2026, 12, 21);
                q.Events = events;
                q.S = s;
                using (Bitmap bmp = Renderer.Render(q))
                    bmp.Save(Path.Combine(a[1], "mon" + (i + 1) + "_case" + (c + 1) + ".png"), ImageFormat.Png);
            }
        }
        return 0;
    }

    static List<CalEvent> FakeEvents()
    {
        List<CalEvent> events = new List<CalEvent>();
        string[] titles = new string[] { "보고서 초안", "회의 준비 (완료)", "현장 답사", "도면 검토 (완료)", "자료 정리", "점검", "주간 계획" };
        for (int d = 1; d <= 31; d += 2)
        {
            for (int k = 0; k < 1 + d % 3; k++)
            {
                CalEvent e = new CalEvent();
                e.Title = titles[(d + k) % titles.Length];
                e.AllDay = true;
                e.Start = new DateTime(2026, 12, d);
                e.End = e.Start.AddDays(1);
                e.ColorHex = e.Title.IndexOf("(완료)") >= 0 ? "#616161" : "#D50000";
                e.Order = 1;
                events.Add(e);
            }
        }
        return events;
    }

    // shots out폴더 : 버전 2 에서 바뀐 창을 띄워 그림으로 저장합니다(설정 창 두 탭 × 두 방식, 위치 틀, 일정 적기).
    // DESKTOPGCAL_DATA 를 빈 시험 폴더로 돌려 놓고 실행할 것.
    static int Shots(string[] a)
    {
        Wallpaper.InitDpi();
        System.Windows.Forms.Application.EnableVisualStyles();
        string dir = a[1];
        foreach (string mode in new string[] { "ical", "oauth" })
        {
            Settings s = new Settings();
            s.Mode = mode;
            FeedConfig f = new FeedConfig(); f.Name = "내 일정"; f.Color = "#D50000"; f.UrlProtected = "x";
            s.Feeds.Add(f);
            using (SettingsForm form = new SettingsForm(s, null, "마지막으로 읽은 시각 12월 21일 09:30 · 일정 34개"))
            {
                form.Show();
                Pump();
                Shot(form, Path.Combine(dir, "settings_" + mode + "_1.png"));
                foreach (System.Windows.Forms.Control c in form.Controls)
                {
                    System.Windows.Forms.TabControl tc = c as System.Windows.Forms.TabControl;
                    if (tc != null) tc.SelectedIndex = 1;
                }
                Pump();
                Shot(form, Path.Combine(dir, "settings_" + mode + "_2.png"));
                form.Close();
            }
        }
        using (PositionForm pf = new PositionForm(new Settings(), Wallpaper.ListMonitors(), null))
        {
            pf.Opacity = 1;
            pf.Show();
            Pump();
            Console.WriteLine("위치 틀 자리 " + pf.Bounds);
            Shot(pf, Path.Combine(dir, "position_default.png"));
            pf.Bounds = new Rectangle(pf.Left + pf.Width / 2, pf.Top, pf.Width / 2, pf.Height / 2);
            Pump();
            Console.WriteLine("위치 틀 자리(오른쪽 위 1/4) " + pf.Bounds);
            Shot(pf, Path.Combine(dir, "position_quarter.png"));
            pf.Size = pf.MinimumSize;
            Pump();
            Shot(pf, Path.Combine(dir, "position_min.png"));
            pf.Close();
        }
        using (AddEventDialog ad = new AddEventDialog(null))
        {
            ad.Show();
            Pump();
            Shot(ad, Path.Combine(dir, "addevent.png"));
            ad.Close();
        }
        return 0;
    }

    static void Pump()
    {
        for (int i = 0; i < 20; i++)
        {
            System.Windows.Forms.Application.DoEvents();
            System.Threading.Thread.Sleep(30);
        }
    }

    static void Shot(System.Windows.Forms.Form form, string file)
    {
        using (Bitmap bmp = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
            bmp.Save(file, ImageFormat.Png);
        }
    }

    static List<CalEvent> LoadApiEvents(string file, CalendarInfo cal, int order)
    {
        List<CalEvent> list = new List<CalEvent>();
        object root = J.Parse(File.ReadAllText(file, Encoding.UTF8));
        foreach (object item in J.List(root, "items"))
        {
            CalEvent e = GoogleApi.ToEvent(item, cal, order);
            if (e != null) list.Add(e);
        }
        return list;
    }

    // render out.png W H scale today(yyyy-MM-dd) theme taskbarPx [extraJson...]
    static int Render(string[] a)
    {
        string outFile = a[1];
        int w = int.Parse(a[2]), h = int.Parse(a[3]);
        float scale = float.Parse(a[4], CultureInfo.InvariantCulture);
        DateTime today = DateTime.ParseExact(a[5], "yyyy-MM-dd", CultureInfo.InvariantCulture);
        Settings s = new Settings();
        s.Theme = a[6];
        int taskbar = int.Parse(a[7]);
        s.FontName = Environment.GetEnvironmentVariable("TEST_FONT") ?? "Noto Sans CJK KR";
        string lines = Environment.GetEnvironmentVariable("TEST_LINES");
        if (lines != null) s.TitleLines = int.Parse(lines);
        string bgimg = Environment.GetEnvironmentVariable("TEST_BGIMG");
        if (bgimg != null) { s.BackgroundKind = "image"; s.BackgroundImagePath = bgimg; }
        string monday = Environment.GetEnvironmentVariable("TEST_MONDAY");
        if (monday != null) s.WeekStartsMonday = true;
        if (s.Theme == "light") s.BackgroundColor = "#E8EAED";

        CalendarInfo holidayCal = new CalendarInfo();
        holidayCal.Id = "ko.south_korea#holiday@group.v.calendar.google.com";
        holidayCal.IsHolidayCalendar = true;
        holidayCal.ColorHex = "#0B8043";
        CalendarInfo primary = new CalendarInfo();
        primary.Id = "primary"; primary.Primary = true; primary.ColorHex = "#039BE5";

        List<CalEvent> events = new List<CalEvent>();
        events.AddRange(LoadApiEvents("tests/data/holiday_events.json", holidayCal, 0));
        events.AddRange(LoadApiEvents("tests/data/primary_events.json", primary, 1));
        for (int i = 8; i < a.Length; i++) events.AddRange(LoadApiEvents(a[i], primary, 2));

        RenderRequest q = new RenderRequest();
        q.ImageSize = new Size(w, h);
        q.WorkArea = new Rectangle(0, 0, w, h - taskbar);
        q.Scale = scale;
        q.Today = today;
        q.Events = events;
        q.S = s;
        q.Notice = Environment.GetEnvironmentVariable("TEST_NOTICE");
        using (Bitmap bmp = Renderer.Render(q)) bmp.Save(outFile, ImageFormat.Png);
        Console.WriteLine("saved " + outFile);
        return 0;
    }

    // ics file from(yyyy-MM-dd) to(yyyy-MM-dd) → 한 줄에 하나씩: A|T start end title
    static int IcsDump(string[] a)
    {
        string text = Ics.Decode(File.ReadAllBytes(a[1]));
        DateTime from = DateTime.ParseExact(a[2], "yyyy-MM-dd", CultureInfo.InvariantCulture);
        DateTime to = DateTime.ParseExact(a[3], "yyyy-MM-dd", CultureInfo.InvariantCulture);
        Ics.ParseResult r = Ics.Parse(text, from, to);
        StringBuilder sb = new StringBuilder();
        foreach (CalEvent e in r.Events)
        {
            sb.Append(e.AllDay ? "A" : "T").Append('|')
              .Append(e.Start.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)).Append('|')
              .Append(e.End.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)).Append('|')
              .Append(e.Title).Append('|').Append(e.PublicHoliday ? "H" : "-").Append('\n');
        }
        Console.Out.Write(sb.ToString());
        Console.Error.WriteLine("unsupported=" + r.UnsupportedRules + " name=" + r.CalendarName);
        return 0;
    }

    static int failures = 0;
    static void Check(bool cond, string what)
    {
        if (!cond) { failures++; Console.WriteLine("FAIL: " + what); }
        else Console.WriteLine("ok:   " + what);
    }

    static int Unit()
    {
        // 달력 칸 계산
        Check(Renderer.GridStart(new DateTime(2026, 12, 1), false) == new DateTime(2026, 11, 29), "2026-12 첫 칸(일요일 시작) = 11/29");
        Check(Renderer.WeekRows(new DateTime(2026, 12, 1), false) == 5, "2026-12 줄 수 5");
        Check(Renderer.GridStart(new DateTime(2026, 12, 1), true) == new DateTime(2026, 11, 30), "2026-12 첫 칸(월요일 시작) = 11/30");
        Check(Renderer.WeekRows(new DateTime(2026, 2, 1), false) == 4, "2026-02 줄 수 4 (2/1 이 일요일, 28일)");
        Check(Renderer.WeekRows(new DateTime(2026, 8, 1), false) == 6, "2026-08 줄 수 6 (8/1 이 토요일)");
        Check(Renderer.WeekRows(new DateTime(2027, 1, 1), false) == 6, "2027-01 줄 수 6 (1/1 이 금요일, 31일)");
        DateTime f, t;
        CalendarService.FetchRange(new DateTime(2026, 12, 21), false, out f, out t);
        Check(f == new DateTime(2026, 11, 29) && t == new DateTime(2027, 2, 7), "읽을 범위 11/29 ~ 2/7 (" + f.ToShortDateString() + "~" + t.ToShortDateString() + ")");

        // 종일 일정이 걸치는 날
        CalEvent e = new CalEvent(); e.AllDay = true; e.Start = new DateTime(2026, 12, 3); e.End = new DateTime(2026, 12, 4);
        Check(e.Covers(new DateTime(2026, 12, 3)) && !e.Covers(new DateTime(2026, 12, 4)) && !e.Covers(new DateTime(2026, 12, 2)), "종일 일정은 끝 날짜를 포함하지 않음");
        CalEvent m = new CalEvent(); m.AllDay = false; m.Start = new DateTime(2026, 12, 3, 22, 0, 0); m.End = new DateTime(2026, 12, 4, 0, 0, 0);
        Check(m.Covers(new DateTime(2026, 12, 3)) && !m.Covers(new DateTime(2026, 12, 4)), "자정에 끝나는 일정은 다음 날에 안 걸침");
        CalEvent z = new CalEvent(); z.AllDay = false; z.Start = new DateTime(2026, 12, 3, 9, 0, 0); z.End = z.Start;
        Check(z.Covers(new DateTime(2026, 12, 3)), "길이 0 일정도 그날에 표시");

        // 완료 일정은 진행 중인 일정 아래로
        DateTime sd = new DateTime(2026, 12, 3);
        List<CalEvent> so = new List<CalEvent>();
        string[] st = new string[] { "가 (완료)", "나", "휴일 (완료)", "다 (완료)", "라" };
        for (int si = 0; si < st.Length; si++)
        {
            CalEvent se = new CalEvent(); se.Title = st[si]; se.AllDay = true; se.Start = sd; se.End = sd.AddDays(1);
            se.HolidayCalendar = si == 2;
            so.Add(se);
        }
        CalEvent sx = new CalEvent(); sx.Title = "마"; sx.AllDay = false; sx.Start = sd.AddHours(9); sx.End = sd.AddHours(10); so.Add(sx);
        string sj = ""; foreach (CalEvent se in Renderer.EventsForDay(so, sd, "(완료)")) sj += se.Title + "|";
        Check(sj == "휴일 (완료)|나|라|마|가 (완료)|다 (완료)|", "완료 일정은 아래로, 공휴일은 맨 위 그대로 (" + sj + ")");
        sj = ""; foreach (CalEvent se in Renderer.EventsForDay(so, sd, "")) sj += se.Title + "|";
        Check(sj == "휴일 (완료)|가 (완료)|나|다 (완료)|라|마|", "완료 표시가 비어 있으면 예전 순서 (" + sj + ")");

        // 시간 표기
        Check(Renderer.TimeLabel(new DateTime(2026, 1, 1, 15, 0, 0)) == "오후 3시", "15:00 → 오후 3시");
        Check(Renderer.TimeLabel(new DateTime(2026, 1, 1, 0, 30, 0)) == "오전 12:30", "00:30 → 오전 12:30");
        Check(Renderer.TimeLabel(new DateTime(2026, 1, 1, 12, 5, 0)) == "오후 12:05", "12:05 → 오후 12:05");

        // API 일정 변환
        CalendarInfo cal = new CalendarInfo(); cal.ColorHex = "#039BE5";
        CalEvent a1 = GoogleApi.ToEvent(J.Parse("{\"status\":\"confirmed\",\"summary\":\"x\",\"colorId\":\"8\",\"start\":{\"date\":\"2026-12-02\"},\"end\":{\"date\":\"2026-12-03\"}}"), cal, 0);
        Check(a1 != null && a1.AllDay && a1.ColorHex == "#616161" && a1.End == new DateTime(2026, 12, 3), "colorId 8 → 회색, 종일");
        CalEvent a2 = GoogleApi.ToEvent(J.Parse("{\"summary\":\"y\",\"start\":{\"dateTime\":\"2026-12-02T05:00:00Z\"},\"end\":{\"dateTime\":\"2026-12-02T06:00:00Z\"}}"), cal, 0);
        Check(a2 != null && !a2.AllDay && a2.ColorHex == "#039BE5" && a2.Start == new DateTime(2026, 12, 2, 5, 0, 0, DateTimeKind.Utc).ToLocalTime(), "색 번호 없으면 캘린더 색, 시간은 현지 시간으로");
        CalEvent a3 = GoogleApi.ToEvent(J.Parse("{\"status\":\"cancelled\",\"start\":{\"date\":\"2026-12-02\"}}"), cal, 0);
        Check(a3 == null, "취소된 일정은 건너뜀");
        CalEvent a4 = GoogleApi.ToEvent(J.Parse("{\"summary\":\"d\",\"start\":{\"date\":\"2026-12-02\"},\"end\":{\"date\":\"2026-12-03\"},\"attendees\":[{\"self\":true,\"responseStatus\":\"declined\"}]}"), cal, 0);
        Check(a4 == null, "거절한 초대는 건너뜀");
        CalEvent a5 = GoogleApi.ToEvent(J.Parse("{\"start\":{\"dateTime\":\"2026-12-02T14:00:00+09:00\"},\"end\":{\"dateTime\":\"2026-12-02T15:00:00+09:00\"}}"), cal, 0);
        Check(a5 != null && a5.Title == "(제목 없음)", "제목 없는 일정");

        // 클라이언트 파일 읽기
        OAuthClient c = GoogleAuth.ParseClientJson("{\"installed\":{\"client_id\":\"abc.apps.googleusercontent.com\",\"client_secret\":\"s3\",\"redirect_uris\":[\"http://localhost\"]}}");
        Check(c.ClientId == "abc.apps.googleusercontent.com" && c.ClientSecret == "s3", "클라이언트 파일(installed)");
        bool threw = false;
        try { GoogleAuth.ParseClientJson("{\"web\":{\"client_id\":\"x\"}}"); } catch (InvalidDataException) { threw = true; }
        Check(threw, "웹 유형 클라이언트 파일은 거절");

        // 설정 저장/읽기 왕복
        Settings s = new Settings();
        s.Mode = "ical"; s.MarginLeft = 17; s.DoneMarker = "(끝)";
        FeedConfig fc = new FeedConfig(); fc.Name = "내 일정"; fc.UrlProtected = Secret.Protect("https://example.invalid/a.ics"); fc.Color = "#D50000";
        s.Feeds.Add(fc);
        s.BackupWallpapers["mon1"] = "C:\\a.jpg";
        s.Save();
        Settings s2 = Settings.Load();
        Check(s2.Mode == "ical" && s2.MarginLeft == 17 && s2.DoneMarker == "(끝)" && s2.Feeds.Count == 1 && s2.Feeds[0].Name == "내 일정"
            && Secret.Unprotect(s2.Feeds[0].UrlProtected) == "https://example.invalid/a.ics" && s2.BackupWallpapers["mon1"] == "C:\\a.jpg", "설정 저장 후 다시 읽기");
        Check(File.ReadAllText(AppPaths.SettingsFile).IndexOf("example.invalid") < 0, "설정 파일에 주소가 그대로 적히지 않음");

        // 일정 보관 왕복
        List<CalEvent> list = new List<CalEvent>(); list.Add(a1); list.Add(a2);
        CalendarService.SaveCache(list);
        List<CalEvent> back = CalendarService.LoadCache();
        Check(back.Count == 2 && back[0].Title == "x" && back[0].ColorHex == "#616161" && back[1].Start == a2.Start && back[1].End == a2.End, "일정 보관 파일 왕복");

        // PKCE 인코딩(RFC 7636 부록 B 의 예)
        byte[] sha;
        using (System.Security.Cryptography.SHA256 h = System.Security.Cryptography.SHA256.Create())
            sha = h.ComputeHash(Encoding.ASCII.GetBytes("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
        Check(GoogleAuth.Base64Url(sha) == "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", "PKCE S256 (RFC 7636 예제와 일치)");

        Dictionary<string, string> q = GoogleAuth.ParseQuery("/?state=ab%2Bc&code=4%2F0A-b_c&scope=https%3A%2F%2Fwww.googleapis.com%2Fauth%2Fcalendar.readonly");
        Check(q["state"] == "ab+c" && q["code"] == "4/0A-b_c", "돌아온 주소에서 code/state 읽기");
        Check(GoogleApi.NewEventUrl("협의 & 점심", new DateTime(2026, 12, 31)) == "https://calendar.google.com/calendar/render?action=TEMPLATE&text=%ED%98%91%EC%9D%98%20%26%20%EC%A0%90%EC%8B%AC&dates=20261231/20270101", "새 일정 화면 주소(종일, 끝 날짜 다음 날)");
        Check(CalendarService.NormalizeUrl("https://A.com") == "https://a.com", "주소 다듬기(경로 없는 주소)");

        // ---- 버전 2: 여백 한도, 모니터 고르기, 위치 틀 ----
        Settings ms = new Settings();
        ms.MarginLeft = 50; ms.MarginRight = 30; ms.MarginTop = 60; ms.MarginBottom = 20;
        ms.Normalize();
        Check(ms.MarginLeft == 50 && ms.MarginRight == 30 && ms.MarginTop == 60 && ms.MarginBottom == 20, "여백 합 80 까지는 그대로 둠(오른쪽 위 1/4 크기 가능)");
        ms.MarginLeft = 70; ms.MarginRight = 40; ms.MarginTop = 95; ms.MarginBottom = 0;
        ms.Normalize();
        Check(ms.MarginLeft == 70 && ms.MarginRight == 10 && ms.MarginTop == 80 && ms.MarginBottom == 0, "여백이 넘치면 기본값으로 되돌리지 않고 반대쪽만 줄임(달력 최소 20%)");
        Settings old = J.FromJson<Settings>("{\"Mode\":\"ical\",\"AllMonitors\":true,\"MarginLeft\":16,\"MarginRight\":7}");
        old.Normalize();
        Check(old.AllMonitors && old.MonitorId == "" && old.MarginLeft == 16 && old.MarginRight == 7, "버전 1 설정 파일을 그대로 읽음(MonitorId 없음)");

        List<MonitorInfo> mons = new List<MonitorInfo>();
        MonitorInfo m1 = new MonitorInfo(); m1.Id = "MON-A"; m1.Bounds = new Rectangle(0, 0, 2880, 1800); m1.WorkArea = new Rectangle(0, 0, 2880, 1704); m1.Primary = true; m1.Scale = 2f;
        MonitorInfo m2 = new MonitorInfo(); m2.Id = "MON-B"; m2.Bounds = new Rectangle(2880, 0, 1920, 1080); m2.WorkArea = new Rectangle(2880, 0, 1920, 1032); m2.Scale = 1f;
        mons.Add(m1); mons.Add(m2);
        Settings ts = new Settings();
        List<MonitorInfo> tg = Wallpaper.PickTargets(mons, ts);
        Check(tg.Count == 1 && tg[0] == m1, "기본 설정: 주 모니터에만");
        ts.MonitorId = "mon-b";
        tg = Wallpaper.PickTargets(mons, ts);
        Check(tg.Count == 1 && tg[0] == m2, "모니터를 골랐으면 그 모니터에만(id 대소문자 무시)");
        ts.MonitorId = "MON-GONE";
        tg = Wallpaper.PickTargets(mons, ts);
        Check(tg.Count == 1 && tg[0] == m1, "고른 모니터가 없으면 주 모니터");
        ts.AllMonitors = true;
        Check(Wallpaper.PickTargets(mons, ts).Count == 2, "모든 모니터에");
        m1.Primary = false;
        ts.AllMonitors = false; ts.MonitorId = "";
        tg = Wallpaper.PickTargets(mons, ts);
        Check(tg.Count == 1 && tg[0] == m1, "주 모니터 표시가 없으면 첫 모니터");
        m1.Primary = true;
        Check(Wallpaper.PickTargets(new List<MonitorInfo>(), ts).Count == 0, "모니터 목록이 비면 대상 없음");

        Rectangle pr = PositionForm.PanelRect(m2.WorkArea, 10, 2, 2, 2);
        Check(pr == new Rectangle(2880 + 192, 21, 1690, 991), "여백 10/2/2/2 → 틀 사각형(둘째 모니터)");
        PositionResult pos = PositionForm.ToMargins(pr, mons);
        Check(pos.Left == 10 && pos.Top == 2 && pos.Right == 2 && pos.Bottom == 2 && pos.MonitorId == "MON-B" && !pos.Primary && pos.MonitorNumber == 2, "틀 사각형 → 여백 10/2/2/2, 둘째 모니터");
        pos = PositionForm.ToMargins(new Rectangle(1440, 0, 1440, 852), mons);
        Check(pos.Left == 50 && pos.Top == 0 && pos.Right == 0 && pos.Bottom == 50 && pos.Primary, "주 모니터 오른쪽 위 1/4 → 50/0/0/50");
        pos = PositionForm.ToMargins(new Rectangle(2800, 900, 600, 400), mons);
        Check(pos.MonitorId == "MON-B" && pos.Left == 0 && pos.Bottom == 0, "두 모니터에 걸치면 더 많이 걸친 쪽, 밖으로 나간 부분은 잘라 냄");
        pos = PositionForm.ToMargins(new Rectangle(100, 100, 50, 40), mons);
        Check(pos.Left + pos.Right <= 80 && pos.Top + pos.Bottom <= 80, "아주 작은 틀도 달력 최소 크기(20%)를 지킴");

        Settings fs = new Settings();
        Check(Renderer.SmallPanelFactor(fs) == 1f, "기본 여백에서는 글자 크기 그대로");
        fs.MarginLeft = 16; fs.MarginRight = 7;
        Check(Renderer.SmallPanelFactor(fs) == 1f, "여백을 조금 늘린 정도(16/7)로는 글자 크기 그대로");
        fs.MarginLeft = 50; fs.MarginRight = 0; fs.MarginTop = 0; fs.MarginBottom = 50;
        float sf = Renderer.SmallPanelFactor(fs);
        Check(sf > 0.8f && sf < 0.83f, "1/4 크기 달력은 글자를 약 0.82배로");
        fs.MarginLeft = 80;
        Check(Renderer.SmallPanelFactor(fs) == 0.6f, "가장 작은 달력도 글자는 0.6배까지만 줄임");

        Console.WriteLine(failures == 0 ? "ALL PASS" : ("FAILURES: " + failures));
        return failures == 0 ? 0 : 1;
    }

    // icalfetch base : 비공개 주소 방식 전체(내려받기 → 읽기 → 색 규칙)
    static int IcalFetch(string[] a)
    {
        CalendarService.AllowHttpForTests = true;
        CalendarService.KoreanHolidayIcsUrl = a[1] + "/holiday.ics";
        Settings s = new Settings();
        s.Mode = "ical";
        FeedConfig f = new FeedConfig(); f.Name = "내 일정"; f.Color = "#D50000"; f.UrlProtected = Secret.Protect(a[1] + "/feed.ics");
        s.Feeds.Add(f);
        FetchResult r = CalendarService.Fetch(s, new DateTime(2026, 11, 29), new DateTime(2027, 2, 7));
        Check(r.Ok, "비공개 주소 읽기 성공 " + r.Error);
        string done = null, open = null, xmas = null, eve = null; bool xmasHol = false, eveHol = true; int holidayCal = 0;
        foreach (CalEvent e in r.Events)
        {
            if (e.Title.StartsWith("자료 메일 전송")) done = e.ColorHex;
            if (e.Title == "아침 약속") open = e.ColorHex;
            if (e.Title == "크리스마스" && e.HolidayCalendar) { xmas = e.ColorHex; xmasHol = e.PublicHoliday; }
            if (e.Title == "크리스마스 이브" && e.HolidayCalendar) { eve = e.ColorHex; eveHol = e.PublicHoliday; }
            if (e.HolidayCalendar) holidayCal++;
        }
        Check(done == "#616161", "제목에 (완료) → 회색: " + done);
        Check(open == "#D50000", "그 밖의 일정 → 주소에 정한 색: " + open);
        Check(xmas == "#0B8043" && xmasHol && eve == "#0B8043" && !eveHol && holidayCal == 5, "공휴일 캘린더 5개: 초록, 공휴일만 쉬는 날 (" + holidayCal + ")");
        // 같은 주소를 두 번(한 번은 webcal://·대문자·공백 섞어) 넣어도 일정은 한 번씩만
        int baseCount = r.Events.Count;
        int sameTwice = 0;
        foreach (CalEvent e in r.Events) if (e.Title == "똑같은 일정 두 개") sameTwice++;
        Check(sameTwice == 2, "한 캘린더 안의 똑같은 일정 두 개는 그대로 둘 다: " + sameTwice);
        FeedConfig f2 = new FeedConfig(); f2.Name = "내 일정(또)"; f2.Color = "#D50000"; f2.UrlProtected = Secret.Protect(a[1] + "/feed.ics");
        FeedConfig f3 = new FeedConfig(); f3.Name = "내 일정(또또)"; f3.Color = "#D50000"; f3.UrlProtected = Secret.Protect("  " + a[1].Replace("http://", "HTTP://") + "/feed.ics ");
        s.Feeds.Add(f2); s.Feeds.Add(f3);
        r = CalendarService.Fetch(s, new DateTime(2026, 11, 29), new DateTime(2027, 2, 7));
        Check(r.Ok && r.Events.Count == baseCount, "같은 주소 세 줄 → 일정 수 그대로: " + r.Events.Count + " / " + baseCount);
        // 주소는 다르지만 내용이 같은 캘린더(같은 캘린더를 다른 주소로 넣은 경우)도 한 번씩만
        s.Feeds.RemoveAt(2); s.Feeds[1].UrlProtected = Secret.Protect(a[1] + "/feed2.ics");
        r = CalendarService.Fetch(s, new DateTime(2026, 11, 29), new DateTime(2027, 2, 7));
        sameTwice = 0;
        foreach (CalEvent e in r.Events) if (e.Title == "똑같은 일정 두 개") sameTwice++;
        Check(r.Ok && r.Events.Count == baseCount && sameTwice == 2, "내용이 같은 두 주소 → 일정 수 그대로: " + r.Events.Count + " / " + baseCount);
        s.Feeds.RemoveAt(1);
        Check(CalendarService.NormalizeUrl(" WEBCAL://Calendar.Google.com/calendar/ical/Abc/private-XyZ/basic.ics ") == "https://calendar.google.com/calendar/ical/Abc/private-XyZ/basic.ics", "주소 다듬기(경로의 대소문자는 그대로)");
        // 주소가 틀린 경우
        s.Feeds[0].UrlProtected = Secret.Protect(a[1] + "/missing.ics");
        r = CalendarService.Fetch(s, new DateTime(2026, 11, 29), new DateTime(2027, 2, 7));
        Check(!r.Ok && !r.AuthRequired && r.Error.IndexOf("주소가 맞지 않습니다") >= 0, "틀린 주소(404) 안내: " + r.Error);
        s.Feeds[0].UrlProtected = Secret.Protect(a[1] + "/html");
        r = CalendarService.Fetch(s, new DateTime(2026, 11, 29), new DateTime(2027, 2, 7));
        Check(!r.Ok && r.Error.IndexOf("캘린더 파일이 아닌") >= 0, "캘린더 파일이 아닌 응답 안내");
        string log = File.Exists(AppPaths.LogFile) ? File.ReadAllText(AppPaths.LogFile) : "";
        Check(log.IndexOf("missing.ics") < 0 && log.IndexOf("feed.ics") < 0, "기록 파일에 주소가 남지 않음");
        Console.WriteLine(failures == 0 ? "ALL PASS" : ("FAILURES: " + failures));
        return failures == 0 ? 0 : 1;
    }

    // oauth base(http://127.0.0.1:port) : 가짜 구글 서버를 상대로 로그인→토큰→일정 읽기 전체를 돌립니다.
    static int OAuthFlow(string[] a)
    {
        string baseUrl = a[1];
        GoogleAuth.AuthEndpoint = baseUrl + "/auth";
        GoogleAuth.TokenEndpoint = baseUrl + "/token";
        GoogleAuth.RevokeEndpoint = baseUrl + "/revoke";
        GoogleApi.ApiBase = baseUrl + "/calendar/v3";
        // 브라우저 대신: 인증 주소를 직접 호출하면 가짜 서버가 127.0.0.1 로 되돌려 보냅니다.
        GoogleAuth.OpenBrowser = delegate(string url)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate(object o)
            {
                try { Http.Get(url, null); } catch (Exception ex) { Console.WriteLine("browser sim: " + ex.Message); }
            });
        };
        string clientFile = Path.Combine(AppPaths.DataDir, "client_secret_test.json");
        File.WriteAllText(clientFile, "{\"installed\":{\"client_id\":\"test-client\",\"client_secret\":\"test-secret\"}}");
        GoogleAuth.ImportClientFile(clientFile);
        Check(GoogleAuth.HasClient && !GoogleAuth.HasToken, "클라이언트 파일 보관, 아직 로그인 전");
        GoogleAuth.Login(null);
        Check(GoogleAuth.HasToken, "로그인 뒤 토큰 보관");
        Check(File.ReadAllText(AppPaths.TokenFile).IndexOf("refresh-") < 0, "토큰 파일에 토큰이 그대로 적히지 않음");

        Settings s = new Settings();
        s.Mode = "oauth";
        FetchResult r = CalendarService.Fetch(s, new DateTime(2026, 11, 29), new DateTime(2027, 2, 7));
        Check(r.Ok, "일정 읽기 성공 " + r.Error);
        Console.WriteLine("events=" + r.Events.Count);
        Dictionary<string, string> colors = new Dictionary<string, string>();
        foreach (CalEvent e in r.Events) colors[e.Title] = e.ColorHex;
        Check(r.Events.Count == 27 + 5 + 2, "개인 27 + 공휴일 5 + 두 번째 쪽 2 = 34개 (숨긴 캘린더 제외)");
        Check(colors["프로젝트 착수 (완료)"] == "#616161" && colors["치과 예약"] == "#D50000", "완료=회색, 미완료=빨강");
        Check(colors["크리스마스"] == "#0B8043", "공휴일 캘린더 색(colorId 8 → 바질)");
        Check(colors["사용자 지정 색 일정"] == "#AB47BC", "라벨(사용자 지정 색) 적용");
        Check(colors["둘째 쪽 일정"] == "#039BE5", "쪽 넘김(nextPageToken) 처리: " + colors["둘째 쪽 일정"]);
        bool xmasHoliday = false, eveHoliday = true;
        foreach (CalEvent e in r.Events) { if (e.Title == "크리스마스") xmasHoliday = e.PublicHoliday; if (e.Title == "크리스마스 이브") eveHoliday = e.PublicHoliday; }
        Check(xmasHoliday && !eveHoliday, "공휴일만 쉬는 날로 표시(기념일은 아님)");

        // 액세스 토큰이 만료(401)되면 다시 받아 재시도
        Http.Get(baseUrl + "/test/expire-access", null);
        r = CalendarService.Fetch(s, new DateTime(2026, 11, 29), new DateTime(2027, 2, 7));
        Check(r.Ok && r.Events.Count == 34, "401 뒤 토큰 갱신 후 재시도");

        // 일정 적기: 읽기 권한만으로는 거절되고, 쓰기 권한을 켜고 다시 로그인하면 들어감
        Check(!GoogleAuth.CanWrite, "읽기 권한만으로 로그인하면 일정 적기 불가로 판단");
        string writeError = "";
        try { GoogleApi.InsertAllDayEvent("primary", "들어가면 안 되는 일정", new DateTime(2026, 12, 24), "11"); }
        catch (Exception ex) { writeError = ex.Message; }
        Check(writeError.IndexOf("허용하지 않았습니다") >= 0, "쓰기 권한 없이 넣으면 안내와 함께 거절: " + writeError);
        GoogleAuth.RequestWrite = true;
        GoogleAuth.Login(null);
        Check(GoogleAuth.HasToken && GoogleAuth.CanWrite, "쓰기 권한을 켜고 로그인하면 일정 적기 가능으로 판단");
        string newTitle = "시험 일정 \"따옴표\" & 쉼표, 한글";
        string newId = GoogleApi.InsertAllDayEvent("primary", newTitle, new DateTime(2026, 12, 31), "11");
        Http.Get(baseUrl + "/test/expire-access", null);
        GoogleApi.InsertAllDayEvent("primary", "둘째 일정", new DateTime(2027, 2, 28), "11");
        object ins = J.Parse(Http.Get(baseUrl + "/inserted", null).Body);
        List<object> insItems = J.List(ins, "items");
        Check(newId == "new-1" && insItems.Count == 2, "일정 두 개가 서버에 들어감(거절된 것은 안 들어감, 401 뒤 재시도 포함): " + insItems.Count);
        if (insItems.Count == 2)
        {
            Check(J.Str(insItems[0], "summary") == newTitle && J.Str(insItems[0], "colorId") == "11", "제목 그대로, 빨간색(colorId 11)");
            Check(J.Str(J.Get(insItems[0], "start"), "date") == "2026-12-31" && J.Str(J.Get(insItems[0], "end"), "date") == "2027-01-01", "종일 일정, 끝 날짜는 다음 날(해 넘김)");
            Check(J.Str(J.Get(insItems[1], "start"), "date") == "2027-02-28" && J.Str(J.Get(insItems[1], "end"), "date") == "2027-03-01", "끝 날짜 달 넘김");
        }
        GoogleAuth.RequestWrite = false;

        // refresh token 이 취소되면 '다시 로그인 필요'
        Http.Get(baseUrl + "/test/revoke-refresh", null);
        r = CalendarService.Fetch(s, new DateTime(2026, 11, 29), new DateTime(2027, 2, 7));
        Check(!r.Ok && r.AuthRequired, "로그인 만료(invalid_grant)를 구분: " + r.Error);

        GoogleAuth.Logout();
        Check(!GoogleAuth.HasToken, "연결 끊기 뒤 토큰 삭제");
        Console.WriteLine(failures == 0 ? "ALL PASS" : ("FAILURES: " + failures));
        return failures == 0 ? 0 : 1;
    }
}
