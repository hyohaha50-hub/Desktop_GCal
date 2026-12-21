// 달력 위치 정하기: 바탕화면 위에 반투명 틀을 띄워 마우스로 옮기고 크기를 바꿉니다.
// 틀을 놓은 자리를 그 모니터 작업 영역 대비 여백(%)으로 바꿔 돌려줍니다.
// 창을 끌어 옮기고 가장자리로 크기를 바꾸는 것은 WM_NCHITTEST 응답으로 합니다(마이크로소프트 문서에 있는 방식).
// 근거: https://learn.microsoft.com/en-us/windows/win32/inputdev/wm-nchittest
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace DesktopGCal
{
    public class PositionResult
    {
        public int Left, Top, Right, Bottom;   // 여백(작업 영역 대비 %)
        public string MonitorId = "";
        public bool Primary;
        public int MonitorNumber;              // 1부터(왼쪽 화면부터)
    }

    public class PositionForm : Form
    {
        public event Action<PositionResult> Chosen;

        const int WM_NCHITTEST = 0x0084, WM_DPICHANGED = 0x02E0;
        const int HTCAPTION = 2, HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14,
                  HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

        readonly List<MonitorInfo> monitors;
        readonly Panel card;
        readonly Label lblInfo;
        readonly int grip;

        public PositionForm(Settings s, List<MonitorInfo> monitorList, Icon icon)
        {
            monitors = monitorList ?? new List<MonitorInfo>();
            Text = "달력 위치 정하기";
            if (icon != null) Icon = icon;
            Font = Ui.DialogFont;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(26, 115, 232);
            Opacity = 0.82;
            DoubleBuffered = true;
            ResizeRedraw = true;
            KeyPreview = true;
            grip = Ui.S(12);
            MinimumSize = Ui.S(470, 200);   // 안내와 단추가 다 보이는 크기

            card = new Panel();
            card.BackColor = Color.White;
            card.Padding = Ui.P(12);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 1;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            card.Controls.Add(t);

            Label help = new Label();
            help.AutoSize = true;
            help.MaximumSize = new Size(Ui.S(400), 0);
            help.ForeColor = Color.Black;
            help.Text = "파란 틀이 달력이 그려질 자리입니다.\r\n틀 안쪽을 끌면 옮겨지고, 가장자리를 끌면 크기가 바뀝니다.\r\n다른 모니터로 옮기면 그 모니터에 달력을 그립니다.";
            help.Margin = Ui.P(3, 3, 3, 6);
            t.Controls.Add(help);

            lblInfo = new Label();
            lblInfo.AutoSize = true;
            lblInfo.MaximumSize = new Size(Ui.S(400), 0);
            lblInfo.ForeColor = Color.FromArgb(90, 90, 90);
            lblInfo.Margin = Ui.P(3, 0, 3, 8);
            t.Controls.Add(lblInfo);

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.AutoSize = true;
            buttons.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            buttons.WrapContents = false;
            buttons.Margin = Ui.P(0);
            Button ok = MakeButton("이 자리로 정하기");
            Button reset = MakeButton("처음 자리로");
            Button cancel = MakeButton("취소");
            ok.Click += delegate(object o, EventArgs e) { Accept(); };
            reset.Click += delegate(object o, EventArgs e) { ResetToDefault(); };
            cancel.Click += delegate(object o, EventArgs e) { Close(); };
            buttons.Controls.Add(ok);
            buttons.Controls.Add(reset);
            buttons.Controls.Add(cancel);
            t.Controls.Add(buttons);
            Controls.Add(card);
            AcceptButton = ok;
            CancelButton = cancel;

            // 지금 달력이 그려지는 자리에서 시작합니다.
            List<MonitorInfo> targets = Wallpaper.PickTargets(monitors, s);
            MonitorInfo start = null;
            foreach (MonitorInfo m in targets) if (m.Primary) { start = m; break; }
            if (start == null && targets.Count > 0) start = targets[0];
            Rectangle wa = start != null ? start.WorkArea : Screen.PrimaryScreen.WorkingArea;
            Bounds = PanelRect(wa, s.MarginLeft, s.MarginTop, s.MarginRight, s.MarginBottom);

            LocationChanged += delegate(object o, EventArgs e) { UpdateInfo(); };
            SizeChanged += delegate(object o, EventArgs e) { PlaceCard(); UpdateInfo(); };
            PlaceCard();
            UpdateInfo();
        }

        static Button MakeButton(string text)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.Padding = Ui.P(8, 2, 8, 2);
            b.Margin = Ui.P(3, 3, 6, 3);
            b.UseVisualStyleBackColor = true;
            return b;
        }

        // 여백(%)으로 달력 판의 사각형을 구합니다. Renderer 가 그리는 자리와 같은 식입니다.
        public static Rectangle PanelRect(Rectangle wa, int left, int top, int right, int bottom)
        {
            int x = wa.Left + (int)Math.Round(wa.Width * left / 100.0);
            int y = wa.Top + (int)Math.Round(wa.Height * top / 100.0);
            int w = (int)Math.Round(wa.Width * (100 - left - right) / 100.0);
            int h = (int)Math.Round(wa.Height * (100 - top - bottom) / 100.0);
            return new Rectangle(x, y, Math.Max(1, w), Math.Max(1, h));
        }

        // 틀의 사각형을 그 모니터 작업 영역 대비 여백(%)으로 바꿉니다. 작업 영역 밖으로 나간 부분은 잘라 냅니다.
        public static PositionResult ToMargins(Rectangle frame, List<MonitorInfo> monitors)
        {
            PositionResult r = new PositionResult();
            r.Left = 10; r.Top = 2; r.Right = 2; r.Bottom = 2;
            if (monitors == null || monitors.Count == 0) return r;
            int best = 0;
            long bestArea = -1;
            for (int i = 0; i < monitors.Count; i++)
            {
                Rectangle x = Rectangle.Intersect(frame, monitors[i].Bounds);
                long area = (long)x.Width * x.Height;
                if (area > bestArea) { bestArea = area; best = i; }
            }
            MonitorInfo m = monitors[best];
            r.MonitorId = m.Id;
            r.Primary = m.Primary;
            r.MonitorNumber = best + 1;
            Rectangle wa = m.WorkArea;
            Rectangle c = Rectangle.Intersect(frame, wa);
            if (wa.Width <= 0 || wa.Height <= 0 || c.Width <= 0 || c.Height <= 0) return r;
            int max = Settings.MaxMargin;
            r.Left = Limit((int)Math.Round((c.Left - wa.Left) * 100.0 / wa.Width), 0, max);
            r.Top = Limit((int)Math.Round((c.Top - wa.Top) * 100.0 / wa.Height), 0, max);
            r.Right = Limit((int)Math.Round((wa.Right - c.Right) * 100.0 / wa.Width), 0, max);
            r.Bottom = Limit((int)Math.Round((wa.Bottom - c.Bottom) * 100.0 / wa.Height), 0, max);
            // 달력 너비·높이는 화면의 20% 아래로 줄이지 않습니다(Settings.Normalize 와 같은 규칙).
            if (r.Left + r.Right > max) r.Right = max - r.Left;
            if (r.Top + r.Bottom > max) r.Bottom = max - r.Top;
            return r;
        }

        static int Limit(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

        void PlaceCard()
        {
            Size want = Ui.S(440, 170);
            int w = Math.Min(want.Width, Math.Max(10, ClientSize.Width - grip * 2));
            int h = Math.Min(want.Height, Math.Max(10, ClientSize.Height - grip * 2));
            card.Bounds = new Rectangle((ClientSize.Width - w) / 2, (ClientSize.Height - h) / 2, w, h);
        }

        void UpdateInfo()
        {
            PositionResult r = ToMargins(Bounds, monitors);
            string mon = monitors.Count > 1 ? "모니터 " + r.MonitorNumber.ToString(CultureInfo.InvariantCulture) + (r.Primary ? "(주 모니터)" : "") + " · " : "";
            lblInfo.Text = mon + "여백 왼쪽 " + r.Left + "% · 위 " + r.Top + "% · 오른쪽 " + r.Right + "% · 아래 " + r.Bottom + "%";
        }

        void ResetToDefault()
        {
            PositionResult r = ToMargins(Bounds, monitors);
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            if (r.MonitorNumber >= 1 && r.MonitorNumber <= monitors.Count) wa = monitors[r.MonitorNumber - 1].WorkArea;
            Bounds = PanelRect(wa, 10, 2, 2, 2);
        }

        void Accept()
        {
            PositionResult r = ToMargins(Bounds, monitors);
            Action<PositionResult> h = Chosen;
            Close();
            if (h != null) h(r);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int w = Math.Max(2, Ui.S(3));
            using (Pen p = new Pen(Color.White, w))
            {
                e.Graphics.DrawRectangle(p, w / 2, w / 2, ClientSize.Width - w, ClientSize.Height - w);
            }
            // 모서리 손잡이
            using (SolidBrush b = new SolidBrush(Color.White))
            {
                int g = grip;
                e.Graphics.FillRectangle(b, 0, 0, g, g);
                e.Graphics.FillRectangle(b, ClientSize.Width - g, 0, g, g);
                e.Graphics.FillRectangle(b, 0, ClientSize.Height - g, g, g);
                e.Graphics.FillRectangle(b, ClientSize.Width - g, ClientSize.Height - g, g, g);
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DPICHANGED)
            {
                // 배율이 다른 모니터로 옮겨도 틀 크기(실제 픽셀)를 그대로 둡니다.
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == WM_NCHITTEST)
            {
                int v = unchecked((int)(long)m.LParam);
                Point p = PointToClient(new Point((short)(v & 0xFFFF), (short)((v >> 16) & 0xFFFF)));
                bool l = p.X < grip, r = p.X >= ClientSize.Width - grip, t = p.Y < grip, b = p.Y >= ClientSize.Height - grip;
                int hit = HTCAPTION;
                if (t && l) hit = HTTOPLEFT;
                else if (t && r) hit = HTTOPRIGHT;
                else if (b && l) hit = HTBOTTOMLEFT;
                else if (b && r) hit = HTBOTTOMRIGHT;
                else if (l) hit = HTLEFT;
                else if (r) hit = HTRIGHT;
                else if (t) hit = HTTOP;
                else if (b) hit = HTBOTTOM;
                m.Result = (IntPtr)hit;
                return;
            }
            base.WndProc(ref m);
        }
    }
}
