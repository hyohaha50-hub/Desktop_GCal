// 설정과 일정 모델
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;

namespace DesktopGCal
{
    // 비공개 iCal 주소 한 개
    public class FeedConfig
    {
        public string Name = "";
        public string UrlProtected = "";   // DPAPI 로 보호한 주소
        public string Color = "#D50000";
        public bool Holiday = false;       // 공휴일 캘린더(날짜를 빨간색으로)
    }

    public class Settings
    {
        // "oauth" = 구글 로그인, "ical" = 비공개 주소, "" = 아직 연결 안 함
        public string Mode = "";

        // --- 구글 로그인 방식 ---
        // 보여 줄 캘린더 ID. 비어 있으면 구글 캘린더 화면에서 체크된 캘린더를 그대로 따릅니다.
        public List<string> CalendarIds = new List<string>();
        // 이 프로그램에서 일정을 적어 넣기(쓰기 권한도 요청). 끄면 읽기 권한만 요청합니다.
        public bool AllowWrite = false;

        // --- 비공개 주소 방식 ---
        public List<FeedConfig> Feeds = new List<FeedConfig>();
        public bool ShowKoreanHolidays = true;
        public string DoneMarker = "(완료)";
        public string DoneColor = "#616161";

        // --- 화면 ---
        public string Theme = "dark";               // dark / light
        public string BackgroundKind = "color";     // color / image
        public string BackgroundColor = "#14171C";
        public string BackgroundImagePath = "";
        public int PanelOpacity = 88;               // 달력 판 불투명도(%) — 그림 배경일 때 의미가 있습니다
        public int MarginLeft = 10;                 // 여백(화면 대비 %). 왼쪽은 바탕화면 아이콘 자리
        public int MarginTop = 2;
        public int MarginRight = 2;
        public int MarginBottom = 2;
        public string FontName = "맑은 고딕";
        public int FontScale = 100;                 // 글자 크기(%)
        public int TitleLines = 1;                  // 일정 제목 줄 수(1 또는 2)
        public bool WeekStartsMonday = false;
        public int RefreshMinutes = 5;
        public bool AllMonitors = false;
        // 달력을 보여 줄 모니터 하나(윈도우가 알려 주는 모니터 id). 비어 있으면 주 모니터.
        // AllMonitors 가 켜져 있으면 쓰지 않습니다. 그 모니터가 연결돼 있지 않으면 주 모니터에 그립니다.
        public string MonitorId = "";

        // --- 원래 배경화면 백업 ---
        public bool BackupTaken = false;
        public int BackupPosition = -1;
        public Dictionary<string, string> BackupWallpapers = new Dictionary<string, string>();
        public string BackupLegacyPath = "";

        public bool Paused = false;

        public static Settings Load()
        {
            try
            {
                string file = AppPaths.SettingsFile;
                if (File.Exists(file))
                {
                    Settings s = J.FromJson<Settings>(File.ReadAllText(file, Encoding.UTF8));
                    if (s != null)
                    {
                        s.Normalize();
                        return s;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("설정 읽기", ex);
            }
            return new Settings();
        }

        public void Save()
        {
            Normalize();
            string file = AppPaths.SettingsFile;
            string tmp = file + ".tmp";
            File.WriteAllText(tmp, J.ToJson(this), Encoding.UTF8);
            if (File.Exists(file)) File.Delete(file);
            File.Move(tmp, file);
        }

        public Settings Clone()
        {
            return J.FromJson<Settings>(J.ToJson(this));
        }

        public void Normalize()
        {
            if (Mode == null) Mode = "";
            if (CalendarIds == null) CalendarIds = new List<string>();
            if (Feeds == null) Feeds = new List<FeedConfig>();
            if (BackupWallpapers == null) BackupWallpapers = new Dictionary<string, string>();
            if (DoneMarker == null) DoneMarker = "";
            if (string.IsNullOrEmpty(DoneColor)) DoneColor = "#616161";
            if (string.IsNullOrEmpty(Theme)) Theme = "dark";
            if (string.IsNullOrEmpty(BackgroundKind)) BackgroundKind = "color";
            if (string.IsNullOrEmpty(BackgroundColor)) BackgroundColor = "#14171C";
            if (BackgroundImagePath == null) BackgroundImagePath = "";
            if (string.IsNullOrEmpty(FontName)) FontName = "맑은 고딕";
            PanelOpacity = Clamp(PanelOpacity, 20, 100);
            if (MonitorId == null) MonitorId = "";
            // 여백은 각각 0~80. 달력 너비·높이가 화면의 20% 아래로 줄지 않게 반대쪽 여백을 줄입니다.
            MarginLeft = Clamp(MarginLeft, 0, MaxMargin);
            MarginTop = Clamp(MarginTop, 0, MaxMargin);
            MarginRight = Clamp(MarginRight, 0, MaxMargin);
            MarginBottom = Clamp(MarginBottom, 0, MaxMargin);
            if (MarginLeft + MarginRight > MaxMargin) MarginRight = MaxMargin - MarginLeft;
            if (MarginTop + MarginBottom > MaxMargin) MarginBottom = MaxMargin - MarginTop;
            FontScale = Clamp(FontScale, 50, 250);
            TitleLines = Clamp(TitleLines, 1, 2);
            RefreshMinutes = Clamp(RefreshMinutes, 1, 240);
            if (BackupLegacyPath == null) BackupLegacyPath = "";
        }

        public const int MaxMargin = 80;

        static int Clamp(int v, int lo, int hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        // 화면 모양에 영향을 주는 설정만 모은 문자열(바뀌었는지 비교용)
        public string AppearanceKey()
        {
            return string.Join("|", new string[] {
                Theme, BackgroundKind, BackgroundColor, BackgroundImagePath,
                PanelOpacity.ToString(), MarginLeft.ToString(), MarginTop.ToString(),
                MarginRight.ToString(), MarginBottom.ToString(), FontName, FontScale.ToString(),
                TitleLines.ToString(), WeekStartsMonday ? "M" : "S", AllMonitors ? "A" : "P", MonitorId });
        }
    }

    // 달력에 그릴 일정 하나
    public class CalEvent
    {
        public string Title = "";
        public bool AllDay;
        public DateTime Start;          // 종일 일정은 그날 0시
        public DateTime End;            // 끝(포함하지 않음). 종일 일정은 다음 날 0시
        public string ColorHex = "#039BE5";
        public bool PublicHoliday;      // 쉬는 날(날짜 숫자를 빨갛게)
        public bool HolidayCalendar;    // 공휴일 캘린더에서 온 일정(맨 위에 놓기)
        public int Order;               // 캘린더 순서

        public Color GetColor() { return ColorUtil.Parse(ColorHex, System.Drawing.Color.FromArgb(3, 155, 229)); }

        // 이 일정이 주어진 날짜(0시 기준)에 걸치는지
        public bool Covers(DateTime day)
        {
            DateTime dayEnd = day.AddDays(1);
            if (AllDay) return Start < dayEnd && End > day;
            if (End <= Start) return Start >= day && Start < dayEnd;
            return Start < dayEnd && End > day;
        }
    }

    public static class GooglePalette
    {
        // 구글 캘린더 화면(현재 팔레트)의 일정 색. colorId 1~11.
        static readonly string[] EventColors = new string[] {
            null,
            "#7986CB", // 1 라벤더
            "#33B679", // 2 세이지
            "#8E24AA", // 3 포도
            "#E67C73", // 4 플라밍고
            "#F6BF26", // 5 바나나
            "#F4511E", // 6 귤
            "#039BE5", // 7 공작
            "#616161", // 8 흑연
            "#3F51B5", // 9 블루베리
            "#0B8043", // 10 바질
            "#D50000"  // 11 토마토
        };

        // 캘린더 색(colorId 1~24)
        static readonly string[] CalendarColors = new string[] {
            null,
            "#795548", "#E67C73", "#D50000", "#F4511E", "#EF6C00", "#F09300",
            "#009688", "#0B8043", "#7CB342", "#C0CA33", "#E4C441", "#F6BF26",
            "#33B679", "#039BE5", "#4285F4", "#3F51B5", "#7986CB", "#B39DDB",
            "#616161", "#A79B8E", "#AD1457", "#D81B60", "#8E24AA", "#9E69AF"
        };

        public static string EventColor(string colorId)
        {
            int id;
            if (int.TryParse(colorId, out id) && id >= 1 && id < EventColors.Length) return EventColors[id];
            return null;
        }

        public static string CalendarColor(string colorId)
        {
            int id;
            if (int.TryParse(colorId, out id) && id >= 1 && id < CalendarColors.Length) return CalendarColors[id];
            return null;
        }
    }
}
