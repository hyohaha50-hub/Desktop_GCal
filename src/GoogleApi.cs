// 구글 캘린더 API 읽기 (읽기 전용)
// 근거: https://developers.google.com/calendar/api/v3/reference/events/list
//       https://developers.google.com/workspace/calendar/api/guides/labels (2026년 6월부터의 일정 라벨 색)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DesktopGCal
{
    public class CalendarInfo
    {
        public string Id = "";
        public string Name = "";
        public string ColorHex = "#039BE5";
        public bool Selected;       // 구글 캘린더 화면에서 체크돼 있는지
        public bool Primary;
        public bool IsHolidayCalendar;
    }

    // 구글 서버가 오류 상태를 돌려준 경우
    public class ApiException : NetworkException
    {
        public int Status;
        public ApiException(string message, int status) : base(message, null) { Status = status; }
    }

    public static class GoogleApi
    {
        public static string ApiBase = "https://www.googleapis.com/calendar/v3";

        // 라벨(사용자 지정 색) 읽기를 서버가 거절하면 그 뒤로는 시도하지 않습니다.
        static bool labelReadsDisabled;

        static HttpResult AuthorizedGet(string url)
        {
            string token = GoogleAuth.GetAccessToken();
            HttpResult r = Http.Get(url, token);
            if (r.Status == 401)
            {
                GoogleAuth.InvalidateAccessToken();
                token = GoogleAuth.GetAccessToken();
                r = Http.Get(url, token);
                if (r.Status == 401) throw new AuthRequiredException("구글이 로그인을 받아 주지 않습니다. 다시 로그인해 주세요.");
            }
            return r;
        }

        // 구글 캘린더의 새 일정 화면을 날짜와 제목이 채워진 채 여는 주소(종일 일정, 끝 날짜는 다음 날).
        // 로그인 권한 없이도 쓸 수 있습니다. 저장은 사용자가 구글 캘린더 화면에서 직접 누릅니다.
        public static string NewEventUrl(string title, DateTime day)
        {
            return "https://calendar.google.com/calendar/render?action=TEMPLATE"
                + "&text=" + Uri.EscapeDataString(title ?? "")
                + "&dates=" + day.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "/" + day.AddDays(1).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        }

        // 종일 일정 하나를 넣습니다. 이 프로그램은 일정을 넣기만 하고, 고치거나 지우지 않습니다.
        // colorId 는 구글 일정 색 번호(11 = 토마토 빨강). 알림은 달지 않습니다.
        public static string InsertAllDayEvent(string calendarId, string title, DateTime day, string colorId)
        {
            Dictionary<string, object> start = new Dictionary<string, object>();
            start["date"] = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            Dictionary<string, object> end = new Dictionary<string, object>();
            end["date"] = day.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);   // 끝 날짜는 포함하지 않음
            Dictionary<string, object> reminders = new Dictionary<string, object>();
            reminders["useDefault"] = false;
            reminders["overrides"] = new object[0];
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["summary"] = title;
            body["start"] = start;
            body["end"] = end;
            if (!string.IsNullOrEmpty(colorId)) body["colorId"] = colorId;
            body["reminders"] = reminders;
            string json = J.ToJson(body);

            string url = ApiBase + "/calendars/" + Uri.EscapeDataString(calendarId) + "/events";
            string token = GoogleAuth.GetAccessToken();
            HttpResult r = Http.PostJson(url, json, token);
            if (r.Status == 401)
            {
                GoogleAuth.InvalidateAccessToken();
                token = GoogleAuth.GetAccessToken();
                r = Http.PostJson(url, json, token);
                if (r.Status == 401) throw new AuthRequiredException("구글이 로그인을 받아 주지 않습니다. 다시 로그인해 주세요.");
            }
            if (!r.Ok)
            {
                string reason = "";
                try { reason = J.Str(J.Get(J.Parse(r.Body), "error"), "message") ?? ""; }
                catch { }
                Log.Write("일정 넣기 실패: HTTP " + r.Status + " " + reason);
                if (r.Status == 403)
                    throw new InvalidOperationException("구글이 일정 쓰기를 허용하지 않았습니다(HTTP 403). 설정에서 '이 프로그램에서 일정도 적기'를 켜고 다시 로그인하면서 일정 관리 권한을 허용해 주세요.");
                throw new ApiException("일정 넣기 실패(HTTP " + r.Status + ")", r.Status);
            }
            string id = J.Str(J.Parse(r.Body), "id") ?? "";
            Log.Write("일정 하나를 넣었습니다(" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ").");
            return id;
        }

        static void EnsureOk(HttpResult r, string what)
        {
            if (r.Ok) return;
            string reason = "";
            try
            {
                object err = J.Get(J.Parse(r.Body), "error");
                reason = J.Str(err, "message") ?? "";
            }
            catch { }
            Log.Write(what + " 실패: HTTP " + r.Status + " " + reason);
            if (r.Status == 403 && reason.IndexOf("has not been used", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new InvalidOperationException("구글 클라우드 프로젝트에서 'Google Calendar API'가 아직 켜져 있지 않습니다. 설명서의 'API 사용 설정' 단계를 해 주세요.");
            if (r.Status == 403 && reason.IndexOf("insufficient", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new AuthRequiredException("캘린더 보기 권한이 빠져 있습니다. 다시 로그인하면서 캘린더 보기를 허용해 주세요.");
            throw new ApiException(what + " 실패(HTTP " + r.Status + ")", r.Status);
        }

        public static List<CalendarInfo> ListCalendars()
        {
            List<CalendarInfo> list = new List<CalendarInfo>();
            string pageToken = null;
            do
            {
                string url = ApiBase + "/users/me/calendarList?maxResults=250";
                if (pageToken != null) url += "&pageToken=" + Uri.EscapeDataString(pageToken);
                HttpResult r = AuthorizedGet(url);
                EnsureOk(r, "캘린더 목록 읽기");
                object root = J.Parse(r.Body);
                foreach (object item in J.List(root, "items"))
                {
                    if (J.Bool(item, "deleted", false)) continue;
                    CalendarInfo c = new CalendarInfo();
                    c.Id = J.Str(item, "id") ?? "";
                    if (c.Id.Length == 0) continue;
                    c.Name = J.Str(item, "summaryOverride") ?? J.Str(item, "summary") ?? c.Id;
                    c.Selected = J.Bool(item, "selected", false);
                    c.Primary = J.Bool(item, "primary", false);
                    c.IsHolidayCalendar = c.Id.IndexOf("#holiday@", StringComparison.OrdinalIgnoreCase) >= 0;
                    string color = GooglePalette.CalendarColor(J.Str(item, "colorId")) ?? J.Str(item, "backgroundColor");
                    if (!string.IsNullOrEmpty(color)) c.ColorHex = color.ToUpperInvariant();
                    list.Add(c);
                }
                pageToken = J.Str(root, "nextPageToken");
            } while (!string.IsNullOrEmpty(pageToken));

            // 내 캘린더(기본)를 먼저, 공휴일 캘린더를 맨 앞으로
            list.Sort(delegate(CalendarInfo a, CalendarInfo b)
            {
                int ra = Rank(a), rb = Rank(b);
                if (ra != rb) return ra.CompareTo(rb);
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCulture);
            });
            return list;
        }

        static int Rank(CalendarInfo c)
        {
            if (c.IsHolidayCalendar) return 0;
            if (c.Primary) return 1;
            return 2;
        }

        // 한 캘린더의 일정을 [fromLocal, toLocal) 범위로 읽습니다. 반복 일정은 구글이 펼쳐서 줍니다.
        public static List<CalEvent> ListEvents(CalendarInfo cal, DateTime fromLocal, DateTime toLocal, int order)
        {
            List<Dictionary<string, object>> raw = FetchEvents(cal.Id, fromLocal, toLocal, false);

            // 사용자 지정 색(라벨)이 있으면 덮어씁니다. 실패해도 기본 색으로 계속합니다.
            Dictionary<string, string> labelByEvent = new Dictionary<string, string>();
            Dictionary<string, string> labelColors = null;
            if (!labelReadsDisabled && !cal.IsHolidayCalendar)
            {
                try
                {
                    foreach (Dictionary<string, object> ev in raw)
                    {
                        string id = J.Str(ev, "id");
                        string lab = J.Str(ev, "eventLabelId");
                        if (id != null && !string.IsNullOrEmpty(lab)) labelByEvent[id] = lab;
                    }
                    List<Dictionary<string, object>> withLabels = FetchEvents(cal.Id, fromLocal, toLocal, true);
                    foreach (Dictionary<string, object> ev in withLabels)
                    {
                        string id = J.Str(ev, "id");
                        string lab = J.Str(ev, "eventLabelId");
                        if (id != null && !string.IsNullOrEmpty(lab)) labelByEvent[id] = lab;
                    }
                    if (labelByEvent.Count > 0) labelColors = FetchLabelColors(cal.Id);
                }
                catch (AuthRequiredException) { throw; }
                catch (NetworkException ex)
                {
                    // 라벨 색은 덤입니다. 실패해도 기본 색으로 계속 그립니다.
                    Log.Write("일정 라벨 색 읽기를 건너뜁니다: " + ex.Message);
                    ApiException api = ex as ApiException;
                    // 서버가 이 요청 자체를 받지 않으면(400/404/501) 이번 실행 동안은 다시 묻지 않습니다.
                    if (api != null && (api.Status == 400 || api.Status == 404 || api.Status == 501)) labelReadsDisabled = true;
                    labelByEvent.Clear();
                    labelColors = null;
                }
            }

            List<CalEvent> result = new List<CalEvent>();
            foreach (Dictionary<string, object> ev in raw)
            {
                CalEvent ce = ToEvent(ev, cal, order);
                if (ce == null) continue;
                string id = J.Str(ev, "id");
                string lab;
                string labColor;
                if (id != null && labelColors != null && labelByEvent.TryGetValue(id, out lab) && labelColors.TryGetValue(lab, out labColor))
                    ce.ColorHex = labColor;
                result.Add(ce);
            }
            return result;
        }

        static List<Dictionary<string, object>> FetchEvents(string calendarId, DateTime fromLocal, DateTime toLocal, bool labelVersion)
        {
            List<Dictionary<string, object>> items = new List<Dictionary<string, object>>();
            string pageToken = null;
            int pages = 0;
            do
            {
                StringBuilder url = new StringBuilder();
                url.Append(ApiBase).Append("/calendars/").Append(Uri.EscapeDataString(calendarId)).Append("/events");
                url.Append("?singleEvents=true&orderBy=startTime&maxResults=2500&showDeleted=false");
                url.Append("&timeMin=").Append(Uri.EscapeDataString(Rfc3339(fromLocal)));
                url.Append("&timeMax=").Append(Uri.EscapeDataString(Rfc3339(toLocal)));
                if (labelVersion) url.Append("&eventLabelVersion=1");
                if (pageToken != null) url.Append("&pageToken=").Append(Uri.EscapeDataString(pageToken));
                HttpResult r = AuthorizedGet(url.ToString());
                EnsureOk(r, labelVersion ? "일정 라벨 읽기" : "일정 읽기");
                object root = J.Parse(r.Body);
                foreach (object item in J.List(root, "items"))
                {
                    Dictionary<string, object> d = item as Dictionary<string, object>;
                    if (d != null) items.Add(d);
                }
                pageToken = J.Str(root, "nextPageToken");
                pages++;
            } while (!string.IsNullOrEmpty(pageToken) && pages < 40);
            return items;
        }

        // 캘린더에 정의된 라벨 ID → 색
        static Dictionary<string, string> FetchLabelColors(string calendarId)
        {
            Dictionary<string, string> map = new Dictionary<string, string>();
            string url = ApiBase + "/calendars/" + Uri.EscapeDataString(calendarId) + "?eventLabelVersion=1";
            HttpResult r = AuthorizedGet(url);
            EnsureOk(r, "캘린더 라벨 읽기");
            object root = J.Parse(r.Body);
            object props = J.Get(root, "labelProperties");
            foreach (object label in J.List(props, "eventLabels"))
            {
                string id = J.Str(label, "id");
                string color = J.Str(label, "backgroundColor");
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(color) && color.StartsWith("#", StringComparison.Ordinal) && color.Length == 7)
                    map[id] = color.ToUpperInvariant();
            }
            return map;
        }

        public static string Rfc3339(DateTime local)
        {
            DateTimeOffset dto = new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Local));
            return dto.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
        }

        // API 의 일정 하나를 화면용 일정으로 바꿉니다. 그리지 않을 일정은 null.
        public static CalEvent ToEvent(object ev, CalendarInfo cal, int order)
        {
            if (J.Str(ev, "status") == "cancelled") return null;
            string type = J.Str(ev, "eventType") ?? "default";
            if (string.Equals(type, "workingLocation", StringComparison.OrdinalIgnoreCase)) return null;

            // 내가 거절한 초대는 그리지 않습니다.
            foreach (object att in J.List(ev, "attendees"))
            {
                if (J.Bool(att, "self", false) && J.Str(att, "responseStatus") == "declined") return null;
            }

            object start = J.Get(ev, "start");
            object end = J.Get(ev, "end");
            if (start == null) return null;

            CalEvent ce = new CalEvent();
            ce.Title = J.Str(ev, "summary");
            if (string.IsNullOrEmpty(ce.Title)) ce.Title = "(제목 없음)";
            ce.Order = order;
            ce.HolidayCalendar = cal.IsHolidayCalendar;

            string startDate = J.Str(start, "date");
            if (!string.IsNullOrEmpty(startDate))
            {
                DateTime s;
                if (!ParseDate(startDate, out s)) return null;
                DateTime e;
                if (!ParseDate(J.Str(end, "date"), out e) || e <= s) e = s.AddDays(1);
                ce.AllDay = true;
                ce.Start = s;
                ce.End = e;   // 구글의 종일 일정 끝 날짜는 '포함하지 않는' 날짜입니다.
            }
            else
            {
                DateTime s;
                if (!ParseDateTime(J.Str(start, "dateTime"), out s)) return null;
                DateTime e;
                if (!ParseDateTime(J.Str(end, "dateTime"), out e) || e < s) e = s;
                ce.AllDay = false;
                ce.Start = s;
                ce.End = e;
            }

            string color = GooglePalette.EventColor(J.Str(ev, "colorId"));
            ce.ColorHex = color ?? cal.ColorHex;

            if (cal.IsHolidayCalendar)
            {
                // 구글 공휴일 캘린더는 쉬는 날에 "공휴일", 쉬지 않는 날에 "기념일"이라고 적어 줍니다.
                string desc = J.Str(ev, "description") ?? "";
                ce.PublicHoliday = desc.StartsWith("공휴일", StringComparison.Ordinal)
                    || desc.StartsWith("Public holiday", StringComparison.OrdinalIgnoreCase);
            }
            return ce;
        }

        static bool ParseDate(string text, out DateTime date)
        {
            return DateTime.TryParseExact(text ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        }

        static bool ParseDateTime(string text, out DateTime local)
        {
            local = DateTime.MinValue;
            DateTimeOffset dto;
            if (!DateTimeOffset.TryParse(text ?? "", CultureInfo.InvariantCulture, DateTimeStyles.None, out dto)) return false;
            local = dto.LocalDateTime;
            return true;
        }
    }
}
