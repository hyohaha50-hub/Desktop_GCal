// 설정에 따라 일정을 읽어 오는 부분(구글 로그인 방식 / 비공개 주소 방식)과 일정 보관 파일
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace DesktopGCal
{
    public class FetchResult
    {
        public bool Ok;
        public bool AuthRequired;
        public string Error = "";
        public List<CalEvent> Events = new List<CalEvent>();
        public List<string> Warnings = new List<string>();
    }

    public static class CalendarService
    {
        // 구글이 공개하는 대한민국 공휴일 캘린더(비밀 값이 아닙니다)
        public static string KoreanHolidayIcsUrl =
            "https://calendar.google.com/calendar/ical/ko.south_korea%23holiday%40group.v.calendar.google.com/public/basic.ics";

        public const string HolidayColor = "#0B8043";

        // 시험할 때만 true 로 둡니다(로컬 시험 서버는 https 가 아니라서).
        public static bool AllowHttpForTests = false;

        public static FetchResult Fetch(Settings s, DateTime fromLocal, DateTime toLocal)
        {
            FetchResult result = new FetchResult();
            try
            {
                if (s.Mode == "oauth") FetchOAuth(s, fromLocal, toLocal, result);
                else if (s.Mode == "ical") FetchIcal(s, fromLocal, toLocal, result);
                else
                {
                    result.Error = "아직 구글 캘린더를 연결하지 않았습니다.";
                    return result;
                }
                result.Ok = true;
            }
            catch (AuthRequiredException ex)
            {
                result.AuthRequired = true;
                result.Error = ex.Message;
            }
            catch (NetworkException ex)
            {
                result.Error = ex.Message;
            }
            catch (Exception ex)
            {
                Log.Error("일정 읽기", ex);
                result.Error = ex.Message;
            }
            return result;
        }

        static void FetchOAuth(Settings s, DateTime fromLocal, DateTime toLocal, FetchResult result)
        {
            List<CalendarInfo> calendars = GoogleApi.ListCalendars();
            int order = 0;
            foreach (CalendarInfo cal in calendars)
            {
                bool show = s.CalendarIds.Count > 0 ? s.CalendarIds.Contains(cal.Id) : cal.Selected;
                if (!show) continue;
                try
                {
                    result.Events.AddRange(GoogleApi.ListEvents(cal, fromLocal, toLocal, order));
                }
                catch (ApiException ex)
                {
                    // 캘린더 하나가 없어졌거나 볼 수 없게 된 경우에는 나머지만 그립니다.
                    if (ex.Status == 404 || ex.Status == 403 || ex.Status == 410)
                        result.Warnings.Add("'" + cal.Name + "' 캘린더를 읽지 못했습니다.");
                    else throw;
                }
                order++;
            }
        }

        static void FetchIcal(Settings s, DateTime fromLocal, DateTime toLocal, FetchResult result)
        {
            if (s.Feeds.Count == 0) throw new InvalidOperationException("비공개 주소가 아직 없습니다. 설정에서 추가해 주세요.");
            int order = 1;
            // 같은 주소가 목록에 두 번 들어 있어도 한 번만 읽습니다.
            Dictionary<string, bool> seenUrls = new Dictionary<string, bool>(StringComparer.Ordinal);
            // 같은 일정이 다른 줄에서 또 나오면(같은 캘린더를 두 번 넣은 경우) 한 번만 그립니다.
            Dictionary<string, int> seenEvents = new Dictionary<string, int>(StringComparer.Ordinal);
            int skippedFeeds = 0, skippedEvents = 0;
            foreach (FeedConfig feed in s.Feeds)
            {
                string url = Secret.Unprotect(feed.UrlProtected);
                if (string.IsNullOrEmpty(url)) throw new InvalidOperationException("'" + feed.Name + "' 주소를 읽을 수 없습니다. 설정에서 다시 넣어 주세요.");
                string urlKey = NormalizeUrl(url);
                if (seenUrls.ContainsKey(urlKey)) { skippedFeeds++; continue; }
                seenUrls[urlKey] = true;
                string text = Download(url, feed.Name);
                Ics.ParseResult parsed = Ics.Parse(text, fromLocal, toLocal);
                if (parsed.UnsupportedRules > 0) result.Warnings.Add("'" + feed.Name + "'에 이 프로그램이 펼치지 못하는 반복 규칙이 " + parsed.UnsupportedRules + "개 있습니다(첫 일정만 표시).");
                foreach (CalEvent ev in parsed.Events)
                {
                    ev.Order = order;
                    if (feed.Holiday)
                    {
                        ev.HolidayCalendar = true;
                        ev.ColorHex = feed.Color;
                    }
                    else
                    {
                        ev.PublicHoliday = false;
                        bool done = s.DoneMarker.Length > 0 && ev.Title.IndexOf(s.DoneMarker, StringComparison.OrdinalIgnoreCase) >= 0;
                        ev.ColorHex = done ? s.DoneColor : feed.Color;
                    }
                    string evKey = EventKey(ev);
                    int firstOrder;
                    if (seenEvents.TryGetValue(evKey, out firstOrder))
                    {
                        // 같은 줄 안에서 똑같은 일정이 두 개면 실제로 두 개인 것이라 그대로 둡니다.
                        if (firstOrder != order) { skippedEvents++; continue; }
                    }
                    else seenEvents[evKey] = order;
                    result.Events.Add(ev);
                }
                order++;
            }
            if (skippedFeeds > 0) Log.Write("같은 주소가 목록에 " + (skippedFeeds + 1) + "번 들어 있어 한 번만 읽었습니다.");
            if (skippedEvents > 0) Log.Write("다른 줄과 겹치는 일정 " + skippedEvents + "개는 한 번만 그렸습니다.");

            if (s.ShowKoreanHolidays)
            {
                try
                {
                    string text = Download(KoreanHolidayIcsUrl, "대한민국 공휴일");
                    Ics.ParseResult parsed = Ics.Parse(text, fromLocal, toLocal);
                    foreach (CalEvent ev in parsed.Events)
                    {
                        ev.Order = 0;
                        ev.HolidayCalendar = true;
                        ev.ColorHex = HolidayColor;
                        result.Events.Add(ev);
                    }
                }
                catch (Exception ex)
                {
                    // 공휴일은 못 읽어도 내 일정은 그립니다.
                    Log.Error("공휴일 읽기", ex);
                    result.Warnings.Add("공휴일 캘린더를 읽지 못했습니다.");
                }
            }
        }

        // 주소를 비교하기 좋게 다듬습니다(앞뒤 공백, webcal://, 주소 앞부분의 대소문자).
        public static string NormalizeUrl(string url)
        {
            if (url == null) return "";
            url = url.Trim();
            if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url.Substring(9);
            int scheme = url.IndexOf("://", StringComparison.Ordinal);
            if (scheme > 0)
            {
                int slash = url.IndexOf('/', scheme + 3);
                if (slash < 0) slash = url.Length;
                url = url.Substring(0, slash).ToLowerInvariant() + url.Substring(slash);
            }
            return url;
        }

        static string EventKey(CalEvent ev)
        {
            return (ev.AllDay ? "D" : "T") + "|" + ev.Start.Ticks + "|" + ev.End.Ticks + "|" + (ev.HolidayCalendar ? "H" : "E") + "|" + ev.Title;
        }

        static string Download(string url, string name)
        {
            if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url.Substring(9);
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !AllowHttpForTests)
                throw new InvalidOperationException("'" + name + "' 주소가 https:// 로 시작하지 않습니다.");
            byte[] data;
            HttpResult r = Http.GetBytes(url, out data);
            if (!r.Ok)
            {
                // 주소는 비밀 값이라 기록에 남기지 않습니다.
                Log.Write("'" + name + "' 내려받기 실패: HTTP " + r.Status);
                if (r.Status == 404 || r.Status == 403 || r.Status == 401)
                    throw new InvalidOperationException("'" + name + "' 주소가 맞지 않습니다. 구글 캘린더에서 주소를 재설정했다면 새 주소를 넣어 주세요.");
                throw new ApiException("'" + name + "' 내려받기 실패(HTTP " + r.Status + ")", r.Status);
            }
            string text = Ics.Decode(data);
            if (text.IndexOf("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase) < 0)
                throw new InvalidOperationException("'" + name + "' 주소에서 캘린더 파일이 아닌 것이 왔습니다. 'iCal 형식의 비공개 주소'가 맞는지 확인해 주세요.");
            return text;
        }

        // ---------- 보관 파일(인터넷이 안 될 때 마지막으로 읽은 일정을 그립니다) ----------

        public static void SaveCache(List<CalEvent> events)
        {
            try
            {
                List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
                foreach (CalEvent e in events)
                {
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["t"] = e.Title;
                    d["a"] = e.AllDay;
                    d["s"] = e.Start.Ticks.ToString(CultureInfo.InvariantCulture);
                    d["e"] = e.End.Ticks.ToString(CultureInfo.InvariantCulture);
                    d["c"] = e.ColorHex;
                    d["p"] = e.PublicHoliday;
                    d["h"] = e.HolidayCalendar;
                    d["o"] = e.Order;
                    list.Add(d);
                }
                Secret.WriteFile(AppPaths.CacheFile, J.ToJson(list));
            }
            catch (Exception ex)
            {
                Log.Error("일정 보관", ex);
            }
        }

        public static List<CalEvent> LoadCache()
        {
            List<CalEvent> events = new List<CalEvent>();
            try
            {
                string json = Secret.ReadFile(AppPaths.CacheFile);
                if (string.IsNullOrEmpty(json)) return events;
                System.Collections.IEnumerable items = J.Parse(json) as System.Collections.IEnumerable;
                if (items == null) return events;
                foreach (object item in items)
                {
                    CalEvent e = new CalEvent();
                    e.Title = J.Str(item, "t") ?? "";
                    e.AllDay = J.Bool(item, "a", false);
                    long s, en;
                    if (!long.TryParse(J.Str(item, "s"), out s) || !long.TryParse(J.Str(item, "e"), out en)) continue;
                    e.Start = new DateTime(s);
                    e.End = new DateTime(en);
                    e.ColorHex = J.Str(item, "c") ?? e.ColorHex;
                    e.PublicHoliday = J.Bool(item, "p", false);
                    e.HolidayCalendar = J.Bool(item, "h", false);
                    e.Order = J.Int(item, "o", 0);
                    events.Add(e);
                }
            }
            catch (Exception ex)
            {
                Log.Error("보관한 일정 읽기", ex);
            }
            return events;
        }

        // 달력에 그릴 날짜 범위: 이번 달 달력 첫 칸부터 다음 달 달력 마지막 칸까지
        public static void FetchRange(DateTime today, bool weekStartsMonday, out DateTime from, out DateTime to)
        {
            DateTime first = new DateTime(today.Year, today.Month, 1);
            from = Renderer.GridStart(first, weekStartsMonday);
            DateTime nextFirst = first.AddMonths(1);
            to = Renderer.GridStart(nextFirst, weekStartsMonday).AddDays(7 * Renderer.WeekRows(nextFirst, weekStartsMonday));
        }
    }
}
