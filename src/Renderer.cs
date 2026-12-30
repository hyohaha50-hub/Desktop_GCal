// 월간 달력을 그림으로 그립니다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;

namespace DesktopGCal
{
    public class RenderRequest
    {
        public Size ImageSize;
        public Rectangle WorkArea;      // 그림 안에서 작업 표시줄을 뺀 영역
        public float Scale = 1f;        // 화면 배율(150% 면 1.5)
        public DateTime Today;
        public List<CalEvent> Events = new List<CalEvent>();
        public Settings S;
        public string Notice;           // 달력 위에 작게 보일 알림(없으면 null)
    }

    class Palette
    {
        public Color Panel, Line, Text, Dim, OtherMonth, Accent, AccentText, Sunday, Saturday, TodayCell, Notice;

        public static Palette For(string theme)
        {
            Palette p = new Palette();
            if (theme == "light")
            {
                p.Panel = Color.FromArgb(255, 255, 255);
                p.Line = Color.FromArgb(218, 220, 224);
                p.Text = Color.FromArgb(60, 64, 67);
                p.Dim = Color.FromArgb(112, 117, 122);
                p.OtherMonth = Color.FromArgb(176, 180, 185);
                p.Accent = Color.FromArgb(26, 115, 232);
                p.AccentText = Color.White;
                p.Sunday = Color.FromArgb(217, 48, 37);
                p.Saturday = Color.FromArgb(26, 115, 232);
                p.TodayCell = Color.FromArgb(232, 240, 254);
                p.Notice = Color.FromArgb(176, 96, 0);
            }
            else
            {
                p.Panel = Color.FromArgb(30, 33, 38);
                p.Line = Color.FromArgb(60, 64, 72);
                p.Text = Color.FromArgb(232, 234, 237);
                p.Dim = Color.FromArgb(154, 160, 166);
                p.OtherMonth = Color.FromArgb(95, 99, 104);
                p.Accent = Color.FromArgb(138, 180, 248);
                p.AccentText = Color.FromArgb(32, 33, 36);
                p.Sunday = Color.FromArgb(242, 139, 130);
                p.Saturday = Color.FromArgb(138, 180, 248);
                p.TodayCell = Color.FromArgb(40, 52, 74);
                p.Notice = Color.FromArgb(253, 214, 99);
            }
            return p;
        }
    }

    public static class Renderer
    {
        static readonly string[] WeekdayNames = new string[] { "일", "월", "화", "수", "목", "금", "토" };

        // 그 달 달력의 첫 칸 날짜
        public static DateTime GridStart(DateTime firstOfMonth, bool weekStartsMonday)
        {
            int startDow = weekStartsMonday ? 1 : 0;
            int offset = ((int)firstOfMonth.DayOfWeek - startDow + 7) % 7;
            return firstOfMonth.AddDays(-offset);
        }

        // 그 달 달력의 줄 수(4~6)
        public static int WeekRows(DateTime firstOfMonth, bool weekStartsMonday)
        {
            DateTime start = GridStart(firstOfMonth, weekStartsMonday);
            int lead = (int)(firstOfMonth - start).TotalDays;
            int dim = DateTime.DaysInMonth(firstOfMonth.Year, firstOfMonth.Month);
            return (lead + dim + 6) / 7;
        }

        // 그날 그릴 일정을 순서대로 고릅니다.
        public static List<CalEvent> EventsForDay(List<CalEvent> all, DateTime day)
        {
            return EventsForDay(all, day, null);
        }

        // 제목에 완료 표시가 든 일정인지(공휴일 캘린더 일정은 빼고)
        public static bool IsDone(CalEvent ev, string doneMarker)
        {
            if (string.IsNullOrEmpty(doneMarker) || ev.HolidayCalendar || ev.Title == null) return false;
            return ev.Title.IndexOf(doneMarker, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // doneMarker 가 있으면 완료 일정을 진행 중인 일정 아래에 놓습니다.
        public static List<CalEvent> EventsForDay(List<CalEvent> all, DateTime day, string doneMarker)
        {
            List<KeyValuePair<int, CalEvent>> hits = new List<KeyValuePair<int, CalEvent>>();
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Covers(day)) hits.Add(new KeyValuePair<int, CalEvent>(i, all[i]));
            }
            hits.Sort(delegate(KeyValuePair<int, CalEvent> x, KeyValuePair<int, CalEvent> y)
            {
                CalEvent a = x.Value, b = y.Value;
                if (a.HolidayCalendar != b.HolidayCalendar) return a.HolidayCalendar ? -1 : 1;
                bool da = IsDone(a, doneMarker), db = IsDone(b, doneMarker);
                if (da != db) return da ? 1 : -1;
                if (a.AllDay != b.AllDay) return a.AllDay ? -1 : 1;
                if (a.AllDay)
                {
                    double la = (a.End - a.Start).TotalDays, lb = (b.End - b.Start).TotalDays;
                    if (la != lb) return lb.CompareTo(la);
                    if (a.Order != b.Order) return a.Order.CompareTo(b.Order);
                }
                else
                {
                    int c = a.Start.CompareTo(b.Start);
                    if (c != 0) return c;
                }
                return x.Key.CompareTo(y.Key);
            });
            List<CalEvent> list = new List<CalEvent>();
            foreach (KeyValuePair<int, CalEvent> kv in hits) list.Add(kv.Value);
            return list;
        }

        public static string TimeLabel(DateTime t)
        {
            string ampm = t.Hour < 12 ? "오전" : "오후";
            int h = t.Hour % 12;
            if (h == 0) h = 12;
            if (t.Minute == 0) return ampm + " " + h + "시";
            return ampm + " " + h + ":" + t.Minute.ToString("00", CultureInfo.InvariantCulture);
        }

        public static Bitmap Render(RenderRequest q)
        {
            Settings s = q.S;
            Palette pal = Palette.For(s.Theme);
            int W = Math.Max(320, q.ImageSize.Width), H = Math.Max(240, q.ImageSize.Height);
            Bitmap bmp = new Bitmap(W, H, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                DrawBackground(g, s, W, H);

                Rectangle wa = q.WorkArea;
                if (wa.Width < 200 || wa.Height < 150) wa = new Rectangle(0, 0, W, H);
                float u = Math.Max(0.5f, q.Scale) * s.FontScale / 100f;

                RectangleF panel = new RectangleF(
                    wa.Left + wa.Width * s.MarginLeft / 100f,
                    wa.Top + wa.Height * s.MarginTop / 100f,
                    wa.Width * (100 - s.MarginLeft - s.MarginRight) / 100f,
                    wa.Height * (100 - s.MarginTop - s.MarginBottom) / 100f);

                u *= SmallPanelFactor(s);

                int alpha = s.BackgroundKind == "image" ? (int)Math.Round(255 * s.PanelOpacity / 100.0) : 255;
                using (GraphicsPath path = RoundRect(panel, 12f * u))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, pal.Panel)))
                {
                    g.FillPath(b, path);
                }

                DrawCalendar(g, q, pal, panel, u);
            }
            return bmp;
        }

        // 달력 판을 작게 잡았을 때 글자도 따라 줄이는 배수(0.6~1).
        // 판이 화면의 75% 보다 넓고 높으면 1 이라, 여백을 조금 늘린 정도로는 글자 크기가 바뀌지 않습니다.
        public static float SmallPanelFactor(Settings s)
        {
            float w = (100 - s.MarginLeft - s.MarginRight) / 75f;
            float h = (100 - s.MarginTop - s.MarginBottom) / 75f;
            float f = Math.Min(w, h);
            if (f >= 1f) return 1f;
            return Math.Max(0.6f, (float)Math.Sqrt(f));
        }

        static void DrawBackground(Graphics g, Settings s, int W, int H)
        {
            Color bg = ColorUtil.Parse(s.BackgroundColor, Color.FromArgb(20, 23, 28));
            g.Clear(bg);
            if (s.BackgroundKind != "image" || string.IsNullOrEmpty(s.BackgroundImagePath)) return;
            try
            {
                if (!File.Exists(s.BackgroundImagePath)) return;
                // 파일을 잠그지 않도록 메모리로 읽어서 엽니다.
                byte[] data = File.ReadAllBytes(s.BackgroundImagePath);
                using (MemoryStream ms = new MemoryStream(data))
                using (Image img = Image.FromStream(ms))
                {
                    // 화면을 꽉 채우도록(넘치는 부분은 잘라서) 그립니다.
                    double scale = Math.Max((double)W / img.Width, (double)H / img.Height);
                    float dw = (float)(img.Width * scale), dh = (float)(img.Height * scale);
                    g.DrawImage(img, new RectangleF((W - dw) / 2f, (H - dh) / 2f, dw, dh));
                }
            }
            catch (Exception ex)
            {
                Log.Error("배경 그림 읽기", ex);
            }
        }

        static Font MakeFont(string family, float px, FontStyle style)
        {
            try { return new Font(family, Math.Max(6f, px), style, GraphicsUnit.Pixel); }
            catch (ArgumentException) { return new Font(FontFamily.GenericSansSerif, Math.Max(6f, px), style, GraphicsUnit.Pixel); }
        }

        static void DrawCalendar(Graphics g, RenderRequest q, Palette pal, RectangleF panel, float u)
        {
            Settings s = q.S;
            DateTime today = q.Today.Date;
            DateTime first = new DateTime(today.Year, today.Month, 1);
            DateTime gridStart = GridStart(first, s.WeekStartsMonday);
            int rows = WeekRows(first, s.WeekStartsMonday);

            float pad = 14f * u;
            float headerH = 54f * u;
            float weekdayH = 28f * u;

            using (Font titleFont = MakeFont(s.FontName, 30f * u, FontStyle.Bold))
            using (Font subFont = MakeFont(s.FontName, 15f * u, FontStyle.Regular))
            using (Font weekdayFont = MakeFont(s.FontName, 14f * u, FontStyle.Bold))
            using (Font dayFont = MakeFont(s.FontName, 15f * u, FontStyle.Regular))
            using (Font dayBoldFont = MakeFont(s.FontName, 15f * u, FontStyle.Bold))
            using (Font eventFont = MakeFont(s.FontName, 13.5f * u, FontStyle.Regular))
            using (StringFormat near = MakeFormat(StringAlignment.Near, false))
            using (StringFormat center = MakeFormat(StringAlignment.Center, false))
            using (StringFormat far = MakeFormat(StringAlignment.Far, false))
            using (StringFormat chipFormat = MakeFormat(StringAlignment.Near, false))
            using (StringFormat chipFormat2 = MakeFormat(StringAlignment.Near, true))
            using (SolidBrush textBrush = new SolidBrush(pal.Text))
            using (SolidBrush dimBrush = new SolidBrush(pal.Dim))
            using (Pen linePen = new Pen(pal.Line, Math.Max(1f, (float)Math.Round(u))))
            {
                // ----- 머리글 -----
                RectangleF header = new RectangleF(panel.Left + pad, panel.Top + pad * 0.6f, panel.Width - pad * 2, headerH);
                string title = today.Year + "년 " + today.Month + "월";
                g.DrawString(title, titleFont, textBrush, header, near);

                string todayText = "오늘 " + today.Month + "월 " + today.Day + "일 (" + WeekdayNames[(int)today.DayOfWeek] + ")";
                bool hasNotice = !string.IsNullOrEmpty(q.Notice);
                RectangleF right = new RectangleF(header.Left + header.Width * 0.35f, header.Top, header.Width * 0.65f, hasNotice ? header.Height * 0.5f : header.Height);
                g.DrawString(todayText, subFont, dimBrush, right, far);
                if (hasNotice)
                {
                    using (SolidBrush nb = new SolidBrush(pal.Notice))
                    {
                        RectangleF nr = new RectangleF(right.Left, header.Top + header.Height * 0.5f, right.Width, header.Height * 0.5f);
                        g.DrawString(q.Notice, subFont, nb, nr, far);
                    }
                }

                // ----- 요일 줄 -----
                float gridLeft = panel.Left + pad;
                float gridTop = header.Bottom + weekdayH;
                float gridW = panel.Width - pad * 2;
                float gridH = panel.Bottom - pad - gridTop;
                if (gridH < 50 || gridW < 70) return;
                float colW = gridW / 7f;
                float rowH = gridH / rows;
                int startDow = s.WeekStartsMonday ? 1 : 0;

                for (int c = 0; c < 7; c++)
                {
                    int dow = (startDow + c) % 7;
                    Color col = dow == 0 ? pal.Sunday : (dow == 6 ? pal.Saturday : pal.Dim);
                    using (SolidBrush b = new SolidBrush(col))
                    {
                        g.DrawString(WeekdayNames[dow], weekdayFont, b, new RectangleF(gridLeft + c * colW, header.Bottom, colW, weekdayH), center);
                    }
                }

                // ----- 날짜 칸 -----
                float numH = 28f * u;                         // 날짜 숫자 줄 높이
                float lineH = eventFont.GetHeight(g);
                float chipGap = 3f * u;
                float chipPadX = 6f * u;
                float chipPadY = 2.5f * u;

                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < 7; c++)
                    {
                        DateTime day = gridStart.AddDays(r * 7 + c);
                        bool inMonth = day.Month == first.Month && day.Year == first.Year;
                        bool isToday = day == today;
                        RectangleF cell = new RectangleF(gridLeft + c * colW, gridTop + r * rowH, colW, rowH);

                        if (isToday)
                        {
                            using (SolidBrush tb = new SolidBrush(pal.TodayCell)) g.FillRectangle(tb, cell);
                        }

                        List<CalEvent> dayEvents = EventsForDay(q.Events, day, q.S == null ? null : q.S.DoneMarker);
                        bool holiday = false;
                        foreach (CalEvent ev in dayEvents) if (ev.PublicHoliday) { holiday = true; break; }

                        // 날짜 숫자
                        string num = day.Day == 1 ? (day.Month + "월 1일") : day.Day.ToString(CultureInfo.InvariantCulture);
                        Color numColor;
                        if (!inMonth) numColor = pal.OtherMonth;
                        else if (holiday || day.DayOfWeek == DayOfWeek.Sunday) numColor = pal.Sunday;
                        else if (day.DayOfWeek == DayOfWeek.Saturday) numColor = pal.Saturday;
                        else numColor = pal.Text;
                        if (!inMonth && (holiday || day.DayOfWeek == DayOfWeek.Sunday)) numColor = ColorUtil.Blend(pal.Sunday, pal.Panel, 0.55);
                        if (!inMonth && !holiday && day.DayOfWeek == DayOfWeek.Saturday) numColor = ColorUtil.Blend(pal.Saturday, pal.Panel, 0.55);

                        RectangleF numRect = new RectangleF(cell.Left + 5f * u, cell.Top + 3f * u, cell.Width - 10f * u, numH - 4f * u);
                        if (isToday)
                        {
                            SizeF sz = g.MeasureString(num, dayBoldFont, 1000, near);
                            float bw = Math.Max(sz.Width + 12f * u, numRect.Height);
                            RectangleF badge = new RectangleF(numRect.Left, numRect.Top, bw, numRect.Height);
                            using (GraphicsPath bp = RoundRect(badge, numRect.Height / 2f))
                            using (SolidBrush ab = new SolidBrush(pal.Accent))
                            using (SolidBrush at = new SolidBrush(pal.AccentText))
                            {
                                g.FillPath(ab, bp);
                                g.DrawString(num, dayBoldFont, at, badge, center);
                            }
                        }
                        else
                        {
                            using (SolidBrush nb = new SolidBrush(numColor))
                            {
                                RectangleF nr = new RectangleF(numRect.Left + 4f * u, numRect.Top, numRect.Width - 4f * u, numRect.Height);
                                g.DrawString(num, dayFont, nb, nr, near);
                            }
                        }

                        // 일정: 칸에 들어가는 만큼 그리고, 남으면 "+N개 더"
                        int count = dayEvents.Count;
                        string[] labels = new string[count];
                        float[] heights = new float[count];
                        bool[] twoLines = new bool[count];
                        float textW = cell.Width - 6f * u - chipPadX * 2;
                        float timedTextW = cell.Width - 6f * u - chipPadX - 8f * u - 5f * u;
                        for (int i = 0; i < count; i++)
                        {
                            CalEvent ev = dayEvents[i];
                            labels[i] = ev.AllDay ? ev.Title : ((ev.Start.Date == day ? TimeLabel(ev.Start) + " " : "") + ev.Title);
                            int lines = 1;
                            if (s.TitleLines > 1)
                            {
                                float w = g.MeasureString(labels[i], eventFont, 100000, near).Width;
                                if (w > (ev.AllDay ? textW : timedTextW)) lines = 2;
                            }
                            twoLines[i] = lines == 2;
                            heights[i] = lineH * lines + chipPadY * 2;
                        }
                        float avail = cell.Bottom - (cell.Top + numH) - 3f * u;
                        float used = 0f;
                        int show = 0;
                        for (int i = 0; i < count; i++)
                        {
                            float need = used + (i > 0 ? chipGap : 0f) + heights[i];
                            float reserve = i == count - 1 ? 0f : chipGap + lineH + chipPadY;
                            if (need + reserve > avail + 0.5f) break;
                            used = need;
                            show++;
                        }
                        bool overflow = show < count;

                        float y = cell.Top + numH;
                        float fade = inMonth ? 0.0f : 0.55f;   // 다른 달 일정은 흐리게
                        for (int i = 0; i < show; i++)
                        {
                            CalEvent ev = dayEvents[i];
                            RectangleF chip = new RectangleF(cell.Left + 3f * u, y, cell.Width - 6f * u, heights[i]);
                            float textH = heights[i] - chipPadY * 2;
                            Color evColor = ev.GetColor();
                            if (ev.AllDay)
                            {
                                Color fill = ColorUtil.Blend(evColor, pal.Panel, fade);
                                Color tc = ColorUtil.Blend(ColorUtil.TextOn(evColor), fill, fade * 0.6);
                                using (GraphicsPath cp = RoundRect(chip, 4f * u))
                                using (SolidBrush fb = new SolidBrush(fill))
                                using (SolidBrush tb = new SolidBrush(tc))
                                {
                                    g.FillPath(fb, cp);
                                    RectangleF tr = new RectangleF(chip.Left + chipPadX, chip.Top + chipPadY, textW, textH + (twoLines[i] ? 1.5f : 0f));
                                    g.DrawString(labels[i], eventFont, tb, tr, twoLines[i] ? chipFormat2 : chipFormat);
                                }
                            }
                            else
                            {
                                float dot = 8f * u;
                                using (SolidBrush db = new SolidBrush(ColorUtil.Blend(evColor, pal.Panel, fade)))
                                {
                                    g.FillEllipse(db, chip.Left + chipPadX * 0.5f, chip.Top + chipPadY + (lineH - dot) / 2f, dot, dot);
                                }
                                using (SolidBrush tb = new SolidBrush(ColorUtil.Blend(pal.Text, pal.Panel, fade)))
                                {
                                    float tx = chip.Left + chipPadX * 0.5f + dot + 5f * u;
                                    RectangleF tr = new RectangleF(tx, chip.Top + chipPadY, timedTextW, textH + (twoLines[i] ? 1.5f : 0f));
                                    g.DrawString(labels[i], eventFont, tb, tr, twoLines[i] ? chipFormat2 : chipFormat);
                                }
                            }
                            y += heights[i] + chipGap;
                        }
                        if (overflow && y + lineH <= cell.Bottom)
                        {
                            int more = count - show;
                            RectangleF mr = new RectangleF(cell.Left + 3f * u + chipPadX, y + chipPadY * 0.5f, textW, lineH);
                            g.DrawString("+" + more + "개 더", eventFont, dimBrush, mr, near);
                        }
                    }
                }

                // ----- 칸 선 -----
                for (int r = 0; r <= rows; r++)
                {
                    float yy = (float)Math.Round(gridTop + r * rowH);
                    g.DrawLine(linePen, gridLeft, yy, gridLeft + gridW, yy);
                }
                for (int c = 0; c <= 7; c++)
                {
                    float xx = (float)Math.Round(gridLeft + c * colW);
                    g.DrawLine(linePen, xx, gridTop, xx, gridTop + gridH);
                }
            }
        }

        static StringFormat MakeFormat(StringAlignment align, bool multiLine)
        {
            StringFormat f = new StringFormat(StringFormat.GenericTypographic);
            f.Alignment = align;
            f.LineAlignment = multiLine ? StringAlignment.Near : StringAlignment.Center;
            f.Trimming = StringTrimming.EllipsisCharacter;
            // 여러 줄: 줄바꿈을 허용하고, 칸을 넘는 줄은 잘라 냅니다(NoClip 을 끕니다).
            if (multiLine) f.FormatFlags = (StringFormatFlags)0;
            else f.FormatFlags = StringFormatFlags.NoWrap;
            return f;
        }

        static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
