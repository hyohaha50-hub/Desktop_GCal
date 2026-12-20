// iCalendar(.ics) 읽기 — 비공개 주소 방식에서 씁니다. (RFC 5545 의 자주 쓰는 부분)
// 반복 일정(RRULE)은 DAILY/WEEKLY/MONTHLY/YEARLY 와 INTERVAL, COUNT, UNTIL, BYDAY, BYMONTHDAY,
// BYMONTH, BYSETPOS, WKST, EXDATE, RDATE, RECURRENCE-ID(한 번만 바꾼 일정)를 지원합니다.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DesktopGCal
{
    public class IcsLine
    {
        public string Name = "";
        public Dictionary<string, string> Params = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string Value = "";
    }

    public struct WeekdayNum
    {
        public int Ord;            // 0 = 모든 해당 요일, 2 = 둘째, -1 = 마지막
        public DayOfWeek Day;
    }

    public class RRule
    {
        public string Freq = "";
        public int Interval = 1;
        public int Count = -1;
        public bool HasUntil;
        public DateTime Until;
        public bool UntilIsUtc;
        public bool UntilIsDate;
        public List<WeekdayNum> ByDay = new List<WeekdayNum>();
        public List<int> ByMonthDay = new List<int>();
        public List<int> ByMonth = new List<int>();
        public List<int> BySetPos = new List<int>();
        public DayOfWeek Wkst = DayOfWeek.Monday;
        public bool Unsupported;

        public static RRule Parse(string text)
        {
            RRule r = new RRule();
            foreach (string part in text.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string k = part.Substring(0, eq).Trim().ToUpperInvariant();
                string v = part.Substring(eq + 1).Trim();
                switch (k)
                {
                    case "FREQ":
                        r.Freq = v.ToUpperInvariant();
                        break;
                    case "INTERVAL":
                        if (!int.TryParse(v, out r.Interval) || r.Interval < 1) r.Interval = 1;
                        break;
                    case "COUNT":
                        if (!int.TryParse(v, out r.Count)) r.Count = -1;
                        break;
                    case "UNTIL":
                        {
                            bool isDate, isUtc;
                            DateTime dt;
                            if (Ics.ParseBasicDateTime(v, out dt, out isDate, out isUtc))
                            {
                                r.HasUntil = true;
                                r.Until = dt;
                                r.UntilIsDate = isDate;
                                r.UntilIsUtc = isUtc;
                            }
                        }
                        break;
                    case "BYDAY":
                        foreach (string item in v.Split(','))
                        {
                            string s = item.Trim().ToUpperInvariant();
                            if (s.Length < 2) continue;
                            DayOfWeek d;
                            if (!Ics.ParseWeekday(s.Substring(s.Length - 2), out d)) { r.Unsupported = true; continue; }
                            WeekdayNum w = new WeekdayNum();
                            w.Day = d;
                            string ord = s.Substring(0, s.Length - 2);
                            if (ord.Length > 0 && !int.TryParse(ord, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out w.Ord)) r.Unsupported = true;
                            r.ByDay.Add(w);
                        }
                        break;
                    case "BYMONTHDAY":
                        ParseInts(v, r.ByMonthDay);
                        break;
                    case "BYMONTH":
                        ParseInts(v, r.ByMonth);
                        break;
                    case "BYSETPOS":
                        ParseInts(v, r.BySetPos);
                        break;
                    case "WKST":
                        {
                            DayOfWeek d;
                            if (Ics.ParseWeekday(v.ToUpperInvariant(), out d)) r.Wkst = d;
                        }
                        break;
                    default:
                        // BYHOUR, BYMINUTE, BYSECOND, BYWEEKNO, BYYEARDAY 등은 지원하지 않습니다.
                        r.Unsupported = true;
                        break;
                }
            }
            if (r.Freq != "DAILY" && r.Freq != "WEEKLY" && r.Freq != "MONTHLY" && r.Freq != "YEARLY") r.Unsupported = true;
            return r;
        }

        static void ParseInts(string v, List<int> into)
        {
            foreach (string item in v.Split(','))
            {
                int n;
                if (int.TryParse(item.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n)) into.Add(n);
            }
        }

        // 한 달 안에서 규칙에 맞는 날짜들
        List<DateTime> MonthCandidates(int year, int month, int fallbackDay)
        {
            List<DateTime> list = new List<DateTime>();
            int dim = DateTime.DaysInMonth(year, month);
            if (ByMonthDay.Count == 0 && ByDay.Count == 0)
            {
                if (fallbackDay <= dim) list.Add(new DateTime(year, month, fallbackDay));
                return list;
            }
            for (int d = 1; d <= dim; d++)
            {
                DateTime date = new DateTime(year, month, d);
                if (ByMonthDay.Count > 0)
                {
                    bool ok = false;
                    foreach (int md in ByMonthDay)
                    {
                        int day = md > 0 ? md : dim + md + 1;
                        if (day == d) { ok = true; break; }
                    }
                    if (!ok) continue;
                }
                if (ByDay.Count > 0)
                {
                    bool ok = false;
                    int nthFromStart = (d - 1) / 7 + 1;
                    int nthFromEnd = -((dim - d) / 7 + 1);
                    foreach (WeekdayNum w in ByDay)
                    {
                        if (w.Day != date.DayOfWeek) continue;
                        if (w.Ord == 0 || w.Ord == nthFromStart || w.Ord == nthFromEnd) { ok = true; break; }
                    }
                    if (!ok) continue;
                }
                list.Add(date);
            }
            return list;
        }

        public List<DateTime> YearCandidates(int year, DateTime dtstart)
        {
            List<DateTime> list = new List<DateTime>();
            if (ByMonth.Count > 0)
            {
                foreach (int m in ByMonth)
                {
                    if (m < 1 || m > 12) continue;
                    list.AddRange(MonthCandidates(year, m, dtstart.Day));
                }
                return list;
            }
            if (ByDay.Count > 0 && ByMonthDay.Count == 0)
            {
                // 요일 순번이 한 해 기준입니다.
                DateTime first = new DateTime(year, 1, 1);
                int diy = DateTime.IsLeapYear(year) ? 366 : 365;
                for (int i = 0; i < diy; i++)
                {
                    DateTime date = first.AddDays(i);
                    int nthFromStart = i / 7 + 1;
                    int nthFromEnd = -((diy - 1 - i) / 7 + 1);
                    foreach (WeekdayNum w in ByDay)
                    {
                        if (w.Day != date.DayOfWeek) continue;
                        if (w.Ord == 0 || w.Ord == nthFromStart || w.Ord == nthFromEnd) { list.Add(date); break; }
                    }
                }
                return list;
            }
            if (ByMonthDay.Count > 0)
            {
                for (int m = 1; m <= 12; m++) list.AddRange(MonthCandidates(year, m, dtstart.Day));
                return list;
            }
            if (dtstart.Day <= DateTime.DaysInMonth(year, dtstart.Month))
                list.Add(new DateTime(year, dtstart.Month, dtstart.Day));
            return list;
        }

        bool PassesSimpleFilters(DateTime date)
        {
            if (ByMonth.Count > 0 && !ByMonth.Contains(date.Month)) return false;
            return true;
        }

        // dtstart(벽시계 시간)부터 규칙을 펼칩니다. windowEnd 를 넘는 것은 내놓지 않습니다.
        // untilOk 는 UNTIL 비교(시간대 변환이 필요할 수 있어 바깥에서 줍니다).
        public List<DateTime> Expand(DateTime dtstart, DateTime windowEnd, Func<DateTime, bool> untilOk)
        {
            List<DateTime> result = new List<DateTime>();
            if (Unsupported)
            {
                if (dtstart <= windowEnd) result.Add(dtstart);
                return result;
            }
            int produced = 0;
            TimeSpan tod = dtstart.TimeOfDay;
            DateTime startDate = dtstart.Date;
            DateTime weekStart = startDate;
            while (weekStart.DayOfWeek != Wkst) weekStart = weekStart.AddDays(-1);
            DateTime monthStart = new DateTime(startDate.Year, startDate.Month, 1);

            for (int i = 0; i < 200000; i++)
            {
                List<DateTime> cand = new List<DateTime>();
                DateTime periodStart;
                if (Freq == "DAILY")
                {
                    periodStart = startDate.AddDays((long)i * Interval);
                    bool ok = PassesSimpleFilters(periodStart);
                    if (ok && ByMonthDay.Count > 0)
                    {
                        int dim = DateTime.DaysInMonth(periodStart.Year, periodStart.Month);
                        bool hit = false;
                        foreach (int md in ByMonthDay)
                        {
                            int day = md > 0 ? md : dim + md + 1;
                            if (day == periodStart.Day) { hit = true; break; }
                        }
                        ok = hit;
                    }
                    if (ok && ByDay.Count > 0)
                    {
                        bool hit = false;
                        foreach (WeekdayNum w in ByDay) if (w.Day == periodStart.DayOfWeek) { hit = true; break; }
                        ok = hit;
                    }
                    if (ok) cand.Add(periodStart);
                }
                else if (Freq == "WEEKLY")
                {
                    periodStart = weekStart.AddDays(7L * i * Interval);
                    for (int d = 0; d < 7; d++)
                    {
                        DateTime date = periodStart.AddDays(d);
                        bool hit;
                        if (ByDay.Count == 0) hit = date.DayOfWeek == startDate.DayOfWeek;
                        else
                        {
                            hit = false;
                            foreach (WeekdayNum w in ByDay) if (w.Day == date.DayOfWeek) { hit = true; break; }
                        }
                        if (hit && PassesSimpleFilters(date)) cand.Add(date);
                    }
                }
                else if (Freq == "MONTHLY")
                {
                    long months = (long)i * Interval;
                    if (monthStart.Year + months / 12 > 9990) break;
                    periodStart = monthStart.AddMonths((int)months);
                    if (PassesSimpleFilters(periodStart))
                        cand.AddRange(MonthCandidates(periodStart.Year, periodStart.Month, startDate.Day));
                }
                else
                {
                    long year = startDate.Year + (long)i * Interval;
                    if (year > 9990) break;
                    periodStart = new DateTime((int)year, 1, 1);
                    cand.AddRange(YearCandidates((int)year, startDate));
                }

                if (periodStart > windowEnd) break;

                cand.Sort();
                if (BySetPos.Count > 0 && cand.Count > 0)
                {
                    List<DateTime> picked = new List<DateTime>();
                    foreach (int pos in BySetPos)
                    {
                        int idx = pos > 0 ? pos - 1 : cand.Count + pos;
                        if (idx >= 0 && idx < cand.Count && !picked.Contains(cand[idx])) picked.Add(cand[idx]);
                    }
                    picked.Sort();
                    cand = picked;
                }

                foreach (DateTime c in cand)
                {
                    DateTime dt = c + tod;
                    if (dt < dtstart) continue;
                    if (HasUntil && untilOk != null && !untilOk(dt)) return result;
                    produced++;
                    if (dt <= windowEnd) result.Add(dt);
                    if (Count > 0 && produced >= Count) return result;
                }
            }
            return result;
        }
    }

    // VTIMEZONE 한 개(표준시/일광 절약 시간 규칙)
    public class IcsZone
    {
        public class Observance
        {
            public DateTime Start;
            public TimeSpan OffsetFrom;
            public TimeSpan OffsetTo;
            public RRule Rule;
            public List<DateTime> RDates = new List<DateTime>();
        }

        public string Id = "";
        public List<Observance> Items = new List<Observance>();

        // 그 시간대의 벽시계 시간 t 에 적용되는 UTC 차이
        public TimeSpan OffsetAt(DateTime wall)
        {
            if (Items.Count == 0) return TimeSpan.Zero;
            bool found = false;
            DateTime best = DateTime.MinValue;
            TimeSpan offset = TimeSpan.Zero;
            DateTime earliest = DateTime.MaxValue;
            TimeSpan earliestFrom = TimeSpan.Zero;
            foreach (Observance o in Items)
            {
                if (o.Start < earliest) { earliest = o.Start; earliestFrom = o.OffsetFrom; }
                DateTime onset;
                if (!LatestOnset(o, wall, out onset)) continue;
                if (!found || onset > best)
                {
                    found = true;
                    best = onset;
                    offset = o.OffsetTo;
                    // 시계를 앞으로 돌려서 '없는 시각'(예: 02:00~03:00)이면 바뀌기 전 차이로 읽습니다.
                    if (o.OffsetTo > o.OffsetFrom && wall < onset + (o.OffsetTo - o.OffsetFrom)) offset = o.OffsetFrom;
                }
            }
            return found ? offset : earliestFrom;
        }

        static bool LatestOnset(Observance o, DateTime wall, out DateTime onset)
        {
            onset = DateTime.MinValue;
            bool found = false;
            if (o.Start <= wall) { onset = o.Start; found = true; }
            foreach (DateTime r in o.RDates)
            {
                if (r <= wall && (!found || r > onset)) { onset = r; found = true; }
            }
            if (o.Rule != null && !o.Rule.Unsupported && o.Start <= wall)
            {
                RRule rule = o.Rule;
                List<DateTime> occ = new List<DateTime>();
                if (rule.Freq == "YEARLY" && rule.Count <= 0 && rule.Interval == 1)
                {
                    // 해마다 반복하는 규칙: 가까운 두 해만 보면 충분합니다.
                    for (int y = Math.Max(o.Start.Year, wall.Year - 1); y <= wall.Year; y++)
                    {
                        foreach (DateTime d in rule.YearCandidates(y, o.Start.Date)) occ.Add(d + o.Start.TimeOfDay);
                    }
                }
                else
                {
                    occ = rule.Expand(o.Start, wall, delegate(DateTime d) { return UntilOk(rule, d, o.OffsetFrom); });
                }
                foreach (DateTime d in occ)
                {
                    if (d < o.Start || d > wall) continue;
                    if (!UntilOk(rule, d, o.OffsetFrom)) continue;
                    if (!found || d > onset) { onset = d; found = true; }
                }
            }
            return found;
        }

        static bool UntilOk(RRule rule, DateTime wall, TimeSpan offsetFrom)
        {
            if (!rule.HasUntil) return true;
            if (rule.UntilIsDate) return wall.Date <= rule.Until.Date;
            if (rule.UntilIsUtc) return wall - offsetFrom <= rule.Until;
            return wall <= rule.Until;
        }
    }

    public static class Ics
    {
        // ---------- 줄 읽기 ----------

        // 내려받은 바이트를 글자로 바꿉니다. 긴 줄은 75바이트마다 "줄바꿈+빈칸"으로 접혀 있는데,
        // 한글 한 글자(3바이트) 가운데에서 접힐 수 있으므로 바이트 단위로 먼저 이어 붙입니다.
        public static string Decode(byte[] data)
        {
            if (data == null) return "";
            byte[] buf = new byte[data.Length];
            int n = 0;
            int i = 0;
            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) i = 3;
            while (i < data.Length)
            {
                if (data[i] == 13 && i + 2 < data.Length && data[i + 1] == 10 && (data[i + 2] == 32 || data[i + 2] == 9)) { i += 3; continue; }
                if (data[i] == 10 && i + 1 < data.Length && (data[i + 1] == 32 || data[i + 1] == 9)) { i += 2; continue; }
                buf[n++] = data[i++];
            }
            return Encoding.UTF8.GetString(buf, 0, n);
        }

        public static List<IcsLine> ParseLines(string text)
        {
            List<IcsLine> lines = new List<IcsLine>();
            if (text == null) return lines;
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            string[] raw = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            List<string> unfolded = new List<string>();
            foreach (string l in raw)
            {
                if (l.Length > 0 && (l[0] == ' ' || l[0] == '\t') && unfolded.Count > 0)
                    unfolded[unfolded.Count - 1] += l.Substring(1);
                else
                    unfolded.Add(l);
            }
            foreach (string l in unfolded)
            {
                if (l.Length == 0) continue;
                IcsLine line = ParseLine(l);
                if (line != null) lines.Add(line);
            }
            return lines;
        }

        static IcsLine ParseLine(string l)
        {
            // 이름과 매개변수는 첫 번째 ':'(따옴표 밖) 앞까지
            int colon = -1;
            bool quoted = false;
            for (int i = 0; i < l.Length; i++)
            {
                char ch = l[i];
                if (ch == '"') quoted = !quoted;
                else if (ch == ':' && !quoted) { colon = i; break; }
            }
            if (colon <= 0) return null;
            string head = l.Substring(0, colon);
            IcsLine line = new IcsLine();
            line.Value = l.Substring(colon + 1);

            List<string> parts = new List<string>();
            StringBuilder sb = new StringBuilder();
            quoted = false;
            foreach (char ch in head)
            {
                if (ch == '"') { quoted = !quoted; continue; }
                if (ch == ';' && !quoted) { parts.Add(sb.ToString()); sb.Length = 0; continue; }
                sb.Append(ch);
            }
            parts.Add(sb.ToString());
            line.Name = parts[0].Trim().ToUpperInvariant();
            for (int i = 1; i < parts.Count; i++)
            {
                int eq = parts[i].IndexOf('=');
                if (eq > 0) line.Params[parts[i].Substring(0, eq).Trim()] = parts[i].Substring(eq + 1).Trim();
            }
            return line;
        }

        public static string Unescape(string v)
        {
            if (v == null) return "";
            if (v.IndexOf('\\') < 0) return v;
            StringBuilder sb = new StringBuilder(v.Length);
            for (int i = 0; i < v.Length; i++)
            {
                char ch = v[i];
                if (ch == '\\' && i + 1 < v.Length)
                {
                    char n = v[i + 1];
                    i++;
                    if (n == 'n' || n == 'N') sb.Append('\n');
                    else sb.Append(n);
                }
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        public static bool ParseWeekday(string two, out DayOfWeek day)
        {
            day = DayOfWeek.Monday;
            switch (two)
            {
                case "SU": day = DayOfWeek.Sunday; return true;
                case "MO": day = DayOfWeek.Monday; return true;
                case "TU": day = DayOfWeek.Tuesday; return true;
                case "WE": day = DayOfWeek.Wednesday; return true;
                case "TH": day = DayOfWeek.Thursday; return true;
                case "FR": day = DayOfWeek.Friday; return true;
                case "SA": day = DayOfWeek.Saturday; return true;
            }
            return false;
        }

        // 20261203, 20261203T140000, 20261203T050000Z
        public static bool ParseBasicDateTime(string v, out DateTime dt, out bool isDate, out bool isUtc)
        {
            dt = DateTime.MinValue;
            isDate = false;
            isUtc = false;
            if (v == null) return false;
            v = v.Trim();
            if (v.Length == 8)
            {
                isDate = true;
                return DateTime.TryParseExact(v, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt);
            }
            if (v.EndsWith("Z", StringComparison.OrdinalIgnoreCase))
            {
                isUtc = true;
                v = v.Substring(0, v.Length - 1);
            }
            return DateTime.TryParseExact(v, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt);
        }

        // +0900, -0330, +013045
        static bool ParseOffset(string v, out TimeSpan offset)
        {
            offset = TimeSpan.Zero;
            if (v == null) return false;
            v = v.Trim();
            if (v.Length < 5) return false;
            int sign = v[0] == '-' ? -1 : 1;
            int h, m, s = 0;
            if (!int.TryParse(v.Substring(1, 2), out h) || !int.TryParse(v.Substring(3, 2), out m)) return false;
            if (v.Length >= 7) int.TryParse(v.Substring(5, 2), out s);
            offset = TimeSpan.FromSeconds(sign * (h * 3600 + m * 60 + s));
            return true;
        }

        // P1D, PT1H30M, P1W, -PT15M
        static bool ParseDuration(string v, out TimeSpan span)
        {
            span = TimeSpan.Zero;
            if (string.IsNullOrEmpty(v)) return false;
            v = v.Trim().ToUpperInvariant();
            int sign = 1;
            int i = 0;
            if (v[i] == '-') { sign = -1; i++; }
            else if (v[i] == '+') i++;
            if (i >= v.Length || v[i] != 'P') return false;
            i++;
            bool time = false;
            long seconds = 0;
            StringBuilder num = new StringBuilder();
            for (; i < v.Length; i++)
            {
                char ch = v[i];
                if (ch == 'T') { time = true; continue; }
                if (char.IsDigit(ch)) { num.Append(ch); continue; }
                long n;
                if (!long.TryParse(num.ToString(), out n)) return false;
                num.Length = 0;
                if (ch == 'W') seconds += n * 7 * 86400;
                else if (ch == 'D') seconds += n * 86400;
                else if (ch == 'H' && time) seconds += n * 3600;
                else if (ch == 'M' && time) seconds += n * 60;
                else if (ch == 'S' && time) seconds += n;
                else return false;
            }
            span = TimeSpan.FromSeconds(sign * seconds);
            return true;
        }

        // ---------- 시간대 ----------

        class TimeRef
        {
            public bool IsDate;
            public bool IsUtc;
            public DateTime Wall;     // 적힌 그대로의 시간
            public IcsZone Zone;      // TZID 가 파일 안의 VTIMEZONE 을 가리키면
            public string Tzid;
        }

        static TimeRef ParseTime(IcsLine line, string valueOverride, Dictionary<string, IcsZone> zones)
        {
            string v = valueOverride ?? line.Value;
            TimeRef t = new TimeRef();
            if (!ParseBasicDateTime(v, out t.Wall, out t.IsDate, out t.IsUtc)) return null;
            string valueType;
            if (line.Params.TryGetValue("VALUE", out valueType) && string.Equals(valueType, "DATE", StringComparison.OrdinalIgnoreCase)) t.IsDate = true;
            string tzid;
            if (!t.IsDate && !t.IsUtc && line.Params.TryGetValue("TZID", out tzid))
            {
                t.Tzid = tzid;
                IcsZone z;
                if (zones.TryGetValue(tzid, out z)) t.Zone = z;
            }
            return t;
        }

        static readonly Dictionary<string, double> KnownOffsets = MakeKnownOffsets();

        static Dictionary<string, double> MakeKnownOffsets()
        {
            // 일광 절약 시간이 없는 흔한 시간대(파일에 VTIMEZONE 이 없을 때만 씁니다)
            Dictionary<string, double> d = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            d["Asia/Seoul"] = 9; d["Asia/Tokyo"] = 9; d["Asia/Pyongyang"] = 9;
            d["Asia/Shanghai"] = 8; d["Asia/Hong_Kong"] = 8; d["Asia/Singapore"] = 8; d["Asia/Taipei"] = 8; d["Asia/Manila"] = 8;
            d["Asia/Bangkok"] = 7; d["Asia/Ho_Chi_Minh"] = 7; d["Asia/Jakarta"] = 7;
            d["Asia/Kolkata"] = 5.5; d["Asia/Dubai"] = 4;
            d["UTC"] = 0; d["Etc/UTC"] = 0; d["GMT"] = 0; d["Etc/GMT"] = 0;
            return d;
        }

        // 적힌 시간을 UTC 로
        static DateTime ToUtc(TimeRef t, DateTime wall)
        {
            if (t.IsUtc) return DateTime.SpecifyKind(wall, DateTimeKind.Utc);
            if (t.Zone != null) return DateTime.SpecifyKind(wall - t.Zone.OffsetAt(wall), DateTimeKind.Utc);
            if (t.Tzid != null)
            {
                double hours;
                if (KnownOffsets.TryGetValue(t.Tzid, out hours))
                    return DateTime.SpecifyKind(wall - TimeSpan.FromHours(hours), DateTimeKind.Utc);
                try
                {
                    TimeZoneInfo tz = TimeZoneInfo.FindSystemTimeZoneById(t.Tzid);
                    DateTime unspecified = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
                    if (tz.IsInvalidTime(unspecified)) unspecified = unspecified.AddHours(1);
                    return TimeZoneInfo.ConvertTimeToUtc(unspecified, tz);
                }
                catch (Exception) { }
            }
            // 시간대가 없으면 이 PC 의 현지 시간으로 봅니다.
            return LocalToUtc(wall);
        }

        static DateTime LocalToUtc(DateTime wall)
        {
            DateTime local = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
            if (TimeZoneInfo.Local.IsInvalidTime(local)) local = local.AddHours(1);
            return TimeZoneInfo.ConvertTimeToUtc(local, TimeZoneInfo.Local);
        }

        static DateTime ToLocal(TimeRef t, DateTime wall)
        {
            if (t.IsDate) return wall.Date;
            return ToUtc(t, wall).ToLocalTime();
        }

        static string Key(TimeRef t, DateTime wall)
        {
            if (t.IsDate) return "D" + wall.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            return "T" + ToUtc(t, wall).Ticks.ToString(CultureInfo.InvariantCulture);
        }

        // ---------- 일정 ----------

        class RawEvent
        {
            public string Uid = "";
            public string Summary = "";
            public string Description = "";
            public string Status = "";
            public TimeRef Start;
            public TimeRef End;
            public bool HasDuration;
            public TimeSpan Duration;
            public RRule Rule;
            public List<string> ExKeys = new List<string>();
            public List<DateTime> RDates = new List<DateTime>();
            public TimeRef RecurrenceId;
        }

        public class ParseResult
        {
            public string CalendarName = "";
            public List<CalEvent> Events = new List<CalEvent>();
            public int UnsupportedRules;
        }

        // ICS 글에서 [fromLocal, toLocal) 에 걸치는 일정을 뽑습니다.
        public static ParseResult Parse(string text, DateTime fromLocal, DateTime toLocal)
        {
            ParseResult result = new ParseResult();
            List<IcsLine> lines = ParseLines(text);
            Dictionary<string, IcsZone> zones = ReadZones(lines);

            List<RawEvent> raws = new List<RawEvent>();
            RawEvent cur = null;
            int depth = 0;   // VEVENT 안의 VALARM 등은 건너뜁니다.
            foreach (IcsLine line in lines)
            {
                if (line.Name == "BEGIN")
                {
                    string what = line.Value.Trim().ToUpperInvariant();
                    if (cur == null && what == "VEVENT") { cur = new RawEvent(); depth = 0; }
                    else if (cur != null) depth++;
                    continue;
                }
                if (line.Name == "END")
                {
                    string what = line.Value.Trim().ToUpperInvariant();
                    if (cur != null && depth == 0 && what == "VEVENT")
                    {
                        if (cur.Start != null) raws.Add(cur);
                        cur = null;
                    }
                    else if (cur != null && depth > 0) depth--;
                    continue;
                }
                if (cur == null)
                {
                    if (line.Name == "X-WR-CALNAME" && result.CalendarName.Length == 0) result.CalendarName = Unescape(line.Value);
                    continue;
                }
                if (depth > 0) continue;

                switch (line.Name)
                {
                    case "UID": cur.Uid = line.Value.Trim(); break;
                    case "SUMMARY": cur.Summary = Unescape(line.Value); break;
                    case "DESCRIPTION": cur.Description = Unescape(line.Value); break;
                    case "STATUS": cur.Status = line.Value.Trim().ToUpperInvariant(); break;
                    case "DTSTART": cur.Start = ParseTime(line, null, zones); break;
                    case "DTEND": cur.End = ParseTime(line, null, zones); break;
                    case "DURATION": cur.HasDuration = ParseDuration(line.Value, out cur.Duration); break;
                    case "RRULE": cur.Rule = RRule.Parse(line.Value); break;
                    case "RECURRENCE-ID": cur.RecurrenceId = ParseTime(line, null, zones); break;
                    case "EXDATE":
                        foreach (string item in line.Value.Split(','))
                        {
                            TimeRef t = ParseTime(line, item, zones);
                            if (t != null) cur.ExKeys.Add(Key(t, t.Wall));
                        }
                        break;
                    case "RDATE":
                        foreach (string item in line.Value.Split(','))
                        {
                            string v = item;
                            int slash = v.IndexOf('/');
                            if (slash > 0) v = v.Substring(0, slash);   // 기간 형식은 시작만 씁니다.
                            TimeRef t = ParseTime(line, v, zones);
                            if (t != null && cur.Start != null)
                            {
                                // RDATE 는 DTSTART 와 같은 종류라고 보고 DTSTART 기준 벽시계 시간으로 바꿉니다.
                                if (cur.Start.IsDate || t.IsDate) cur.RDates.Add(t.Wall.Date);
                                else cur.RDates.Add(WallIn(cur.Start, ToUtc(t, t.Wall)));
                            }
                        }
                        break;
                }
            }

            // 한 번만 바꾼 일정(RECURRENCE-ID)의 원래 시각 목록
            Dictionary<string, bool> overridden = new Dictionary<string, bool>();
            foreach (RawEvent r in raws)
            {
                if (r.RecurrenceId != null) overridden[r.Uid + "|" + Key(r.RecurrenceId, r.RecurrenceId.Wall)] = true;
            }

            foreach (RawEvent r in raws)
            {
                if (r.Status == "CANCELLED") continue;
                TimeSpan duration = DurationOf(r);

                if ((r.Rule == null && r.RDates.Count == 0) || r.RecurrenceId != null)
                {
                    AddInstance(result.Events, r, r.Start.Wall, duration, fromLocal, toLocal);
                    continue;
                }

                // 반복 일정 펼치기. 여유를 두고(일정 길이 + 2일) 범위 끝까지.
                List<DateTime> walls = new List<DateTime>();
                DateTime windowEndWall = toLocal.AddDays(2);
                if (r.Rule != null)
                {
                    if (r.Rule.Unsupported) result.UnsupportedRules++;
                    RawEvent captured = r;
                    walls = r.Rule.Expand(r.Start.Wall, windowEndWall, delegate(DateTime wall) { return UntilOkFor(captured, wall); });
                }
                else if (r.Start.Wall <= windowEndWall)
                {
                    walls.Add(r.Start.Wall);
                }
                foreach (DateTime rd in r.RDates)
                {
                    if (rd <= windowEndWall && !walls.Contains(rd)) walls.Add(rd);
                }
                walls.Sort();
                foreach (DateTime wall in walls)
                {
                    string key = Key(r.Start, wall);
                    if (r.ExKeys.Contains(key)) continue;
                    if (overridden.ContainsKey(r.Uid + "|" + key)) continue;
                    AddInstance(result.Events, r, wall, duration, fromLocal, toLocal);
                }
            }

            result.Events.Sort(delegate(CalEvent a, CalEvent b)
            {
                int c = a.Start.CompareTo(b.Start);
                if (c != 0) return c;
                return string.CompareOrdinal(a.Title, b.Title);
            });
            return result;
        }

        // UTC 시각을 기준 일정(ref)의 시간대 벽시계 시간으로
        static DateTime WallIn(TimeRef reference, DateTime utc)
        {
            if (reference.IsUtc) return utc;
            if (reference.Zone != null)
            {
                // 근사: 먼저 표준 차이로 옮긴 뒤 그 시각의 차이로 다시 맞춥니다.
                DateTime guess = utc + reference.Zone.OffsetAt(utc);
                return utc + reference.Zone.OffsetAt(guess);
            }
            if (reference.Tzid != null)
            {
                double hours;
                if (KnownOffsets.TryGetValue(reference.Tzid, out hours)) return utc + TimeSpan.FromHours(hours);
            }
            return DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
        }

        static bool UntilOkFor(RawEvent r, DateTime wall)
        {
            RRule rule = r.Rule;
            if (!rule.HasUntil) return true;
            if (rule.UntilIsDate || r.Start.IsDate) return wall.Date <= rule.Until.Date;
            if (rule.UntilIsUtc) return ToUtc(r.Start, wall) <= rule.Until;
            return wall <= rule.Until;
        }

        static TimeSpan DurationOf(RawEvent r)
        {
            if (r.End != null)
            {
                if (r.Start.IsDate || r.End.IsDate)
                {
                    TimeSpan d = r.End.Wall.Date - r.Start.Wall.Date;
                    return d.TotalDays >= 1 ? d : TimeSpan.FromDays(1);
                }
                TimeSpan span = ToUtc(r.End, r.End.Wall) - ToUtc(r.Start, r.Start.Wall);
                return span > TimeSpan.Zero ? span : TimeSpan.Zero;
            }
            if (r.HasDuration && r.Duration > TimeSpan.Zero)
            {
                if (r.Start.IsDate && r.Duration.TotalDays < 1) return TimeSpan.FromDays(1);
                return r.Duration;
            }
            return r.Start.IsDate ? TimeSpan.FromDays(1) : TimeSpan.Zero;
        }

        static bool SameZone(TimeRef a, TimeRef b)
        {
            if (a.IsUtc != b.IsUtc) return false;
            return string.Equals(a.Tzid ?? "", b.Tzid ?? "", StringComparison.OrdinalIgnoreCase);
        }

        static void AddInstance(List<CalEvent> into, RawEvent r, DateTime wall, TimeSpan duration, DateTime fromLocal, DateTime toLocal)
        {
            CalEvent ce = new CalEvent();
            ce.Title = string.IsNullOrEmpty(r.Summary) ? "(제목 없음)" : r.Summary.Replace('\n', ' ');
            if (r.Start.IsDate)
            {
                ce.AllDay = true;
                ce.Start = wall.Date;
                ce.End = ce.Start + TimeSpan.FromDays(Math.Max(1, Math.Round(duration.TotalDays)));
            }
            else
            {
                ce.AllDay = false;
                DateTime startUtc = ToUtc(r.Start, wall);
                DateTime endUtc;
                if (r.End != null && !r.End.IsDate && SameZone(r.Start, r.End))
                {
                    // 시작과 끝이 같은 시간대면, 반복될 때마다 '벽시계 기준' 같은 길이를 유지합니다
                    // (예: 9시~10시 일정은 일광 절약 시간이 바뀌어도 9시~10시).
                    endUtc = ToUtc(r.Start, wall + (r.End.Wall - r.Start.Wall));
                }
                else
                {
                    endUtc = startUtc + duration;
                }
                if (endUtc < startUtc) endUtc = startUtc;
                ce.Start = startUtc.ToLocalTime();
                ce.End = endUtc.ToLocalTime();
            }
            // 범위와 겹치는 것만
            DateTime effectiveEnd = ce.End > ce.Start ? ce.End : ce.Start.AddSeconds(1);
            if (ce.Start >= toLocal || effectiveEnd <= fromLocal) return;
            ce.PublicHoliday = r.Description.StartsWith("공휴일", StringComparison.Ordinal)
                || r.Description.StartsWith("Public holiday", StringComparison.OrdinalIgnoreCase);
            into.Add(ce);
        }

        static Dictionary<string, IcsZone> ReadZones(List<IcsLine> lines)
        {
            Dictionary<string, IcsZone> zones = new Dictionary<string, IcsZone>(StringComparer.OrdinalIgnoreCase);
            IcsZone zone = null;
            IcsZone.Observance obs = null;
            foreach (IcsLine line in lines)
            {
                if (line.Name == "BEGIN")
                {
                    string what = line.Value.Trim().ToUpperInvariant();
                    if (what == "VTIMEZONE") zone = new IcsZone();
                    else if (zone != null && (what == "STANDARD" || what == "DAYLIGHT")) obs = new IcsZone.Observance();
                    continue;
                }
                if (line.Name == "END")
                {
                    string what = line.Value.Trim().ToUpperInvariant();
                    if (what == "VTIMEZONE")
                    {
                        if (zone != null && zone.Id.Length > 0 && zone.Items.Count > 0) zones[zone.Id] = zone;
                        zone = null;
                        obs = null;
                    }
                    else if (zone != null && obs != null && (what == "STANDARD" || what == "DAYLIGHT"))
                    {
                        zone.Items.Add(obs);
                        obs = null;
                    }
                    continue;
                }
                if (zone == null) continue;
                if (obs == null)
                {
                    if (line.Name == "TZID") zone.Id = line.Value.Trim();
                    continue;
                }
                bool isDate, isUtc;
                DateTime dt;
                switch (line.Name)
                {
                    case "DTSTART":
                        if (ParseBasicDateTime(line.Value, out dt, out isDate, out isUtc)) obs.Start = dt;
                        break;
                    case "TZOFFSETFROM": ParseOffset(line.Value, out obs.OffsetFrom); break;
                    case "TZOFFSETTO": ParseOffset(line.Value, out obs.OffsetTo); break;
                    case "RRULE": obs.Rule = RRule.Parse(line.Value); break;
                    case "RDATE":
                        foreach (string item in line.Value.Split(','))
                        {
                            if (ParseBasicDateTime(item, out dt, out isDate, out isUtc)) obs.RDates.Add(dt);
                        }
                        break;
                }
            }
            return zones;
        }
    }
}
