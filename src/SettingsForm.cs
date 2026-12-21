// 설정 창
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace DesktopGCal
{
    public class SettingsForm : Form
    {
        public event Action<Settings> Saved;
        public event Action PositionRequested;   // '마우스로 정하기…' 단추

        readonly Settings s;
        TableLayoutPanel connectRoot, pnlLogin, pnlWriteHead;
        Label hintWrite;
        // 화면 목록의 셋째 줄부터 들어가는 모니터 id (첫 줄 = 주 모니터, 둘째 줄 = 모든 모니터)
        List<string> monitorIds = new List<string>();
        volatile bool cancelLogin;
        bool loginRunning;
        List<CalendarInfo> calendars = new List<CalendarInfo>();

        // 연결 탭
        RadioButton rbOAuth, rbIcal;
        CheckBox chkWrite;
        TableLayoutPanel pnlOAuth, pnlIcal;
        Button btnClient, btnLogin, btnLogout, btnLoadCals;
        Label lblClient, lblLogin, lblStatus;
        CheckedListBox clbCals;
        CheckBox chkFollowGoogle;
        ListView lvFeeds;
        CheckBox chkHoliday;
        TextBox txtDone;
        Button btnDoneColor;

        // 화면 탭
        ComboBox cbTheme, cbBgKind, cbFont, cbLines, cbWeekStart, cbMonitors;
        Button btnBgColor, btnBgImage;
        Label lblBgImage;
        NumericUpDown numOpacity, numLeft, numTop, numRight, numBottom, numFontScale, numRefresh;

        public SettingsForm(Settings settingsCopy, Icon icon, string status)
        {
            s = settingsCopy;
            Text = Program.Title + " 설정";
            if (icon != null) Icon = icon;
            Font = Ui.DialogFont;
            // 화면 배율은 윈도우 자동 배율에 맡기지 않고 Ui.S 로 직접 곱합니다(글자만 커지고 칸은 그대로라 잘리던 문제).
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.Sizable;   // 창 크기를 마음대로 바꿀 수 있게
            MaximizeBox = true;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = Ui.S(700, 720);
            MinimumSize = Ui.S(560, 480);

            TabControl tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;
            TabPage pageConnect = new TabPage("구글 연결");
            TabPage pageLook = new TabPage("화면");
            pageConnect.Padding = Ui.P(10);
            pageLook.Padding = Ui.P(10);
            pageConnect.UseVisualStyleBackColor = true;
            pageLook.UseVisualStyleBackColor = true;
            tabs.TabPages.Add(pageConnect);
            tabs.TabPages.Add(pageLook);

            FlowLayoutPanel bottom = new FlowLayoutPanel();
            bottom.Dock = DockStyle.Bottom;
            bottom.FlowDirection = FlowDirection.RightToLeft;
            bottom.AutoSize = true;
            bottom.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            bottom.Padding = Ui.P(8);
            Button btnClose = MakeButton("닫기");
            Button btnSave = MakeButton("저장하고 적용");
            btnClose.Click += delegate(object o, EventArgs e) { Close(); };
            btnSave.Click += delegate(object o, EventArgs e) { SaveAndApply(); };
            bottom.Controls.Add(btnClose);
            bottom.Controls.Add(btnSave);

            lblStatus = new Label();
            lblStatus.Dock = DockStyle.Bottom;
            lblStatus.AutoSize = false;
            lblStatus.Height = Ui.S(24);
            lblStatus.Padding = Ui.P(10, 4, 10, 0);
            lblStatus.ForeColor = SystemColors.GrayText;
            lblStatus.Text = status ?? "";

            Controls.Add(tabs);
            Controls.Add(lblStatus);
            Controls.Add(bottom);
            AcceptButton = btnSave;
            CancelButton = btnClose;

            BuildConnectPage(pageConnect);
            BuildLookPage(pageLook);
            LoadValues();
            UpdateEnabled();
        }

        public void SetRefreshMinutes(int minutes)
        {
            if (IsDisposed) return;
            s.RefreshMinutes = minutes;
            if (numRefresh != null && minutes >= numRefresh.Minimum && minutes <= numRefresh.Maximum) numRefresh.Value = minutes;
        }

        public void SetStatus(string text)
        {
            if (IsDisposed) return;
            lblStatus.Text = text ?? "";
        }

        static Button MakeButton(string text)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.Padding = Ui.P(8, 2, 8, 2);
            b.Margin = Ui.P(3, 3, 6, 3);
            return b;
        }

        static Label MakeLabel(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Margin = Ui.P(3, 7, 3, 3);
            return l;
        }

        static Label MakeHint(string text, int width)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.MaximumSize = new Size(Ui.S(width), 0);
            l.ForeColor = SystemColors.GrayText;
            l.Margin = Ui.P(3, 2, 3, 6);
            return l;
        }

        static Label MakeIndentedHint(string text, int width)
        {
            Label l = MakeHint(text, width);
            l.Margin = Ui.P(22, 0, 3, 6);
            return l;
        }

        static FlowLayoutPanel MakeRow()
        {
            FlowLayoutPanel p = new FlowLayoutPanel();
            p.AutoSize = true;
            p.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            p.WrapContents = false;
            p.Margin = Ui.P(0);
            return p;
        }

        static TableLayoutPanel MakeStack(int indent)
        {
            TableLayoutPanel t = new TableLayoutPanel();
            t.ColumnCount = 1;
            t.AutoSize = true;
            t.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            t.Margin = Ui.P(indent, 0, 0, 8);
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            return t;
        }

        // ---------- 구글 연결 탭 ----------

        void BuildConnectPage(TabPage page)
        {
            // 한 줄에 하나씩 쌓고, 비공개 주소 칸(일곱째 줄)만 창 크기를 따라 늘어납니다.
            // 구글 로그인 칸(pnlLogin)은 두 방식이 같이 씁니다: 구글 로그인 방식이면 셋째 줄,
            // 비공개 주소 방식이면 아홉째 줄(일정을 바로 넣을 때만 필요한 선택 단계)에 놓습니다.
            TableLayoutPanel root = new TableLayoutPanel();
            connectRoot = root;
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowCount = 10;
            for (int i = 0; i < 10; i++)
                root.RowStyles.Add(i == 6 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            root.Dock = DockStyle.Fill;
            root.AutoScroll = true;
            page.Controls.Add(root);

            rbOAuth = new RadioButton();
            rbOAuth.Text = "구글 로그인으로 연결";
            rbOAuth.AutoSize = true;
            rbOAuth.CheckedChanged += delegate(object o, EventArgs e) { UpdateEnabled(); };
            root.Controls.Add(rbOAuth, 0, 0);
            root.Controls.Add(MakeIndentedHint("일정 색이 구글 캘린더 그대로 나옵니다. 준비 단계가 더 많습니다.", 460), 0, 1);

            pnlLogin = MakeStack(22);
            FlowLayoutPanel r1 = MakeRow();
            btnClient = MakeButton("① 클라이언트 파일 고르기…");
            btnClient.Click += delegate(object o, EventArgs e) { ChooseClientFile(); };
            lblClient = MakeLabel("");
            r1.Controls.Add(btnClient);
            r1.Controls.Add(lblClient);
            pnlLogin.Controls.Add(r1);

            chkWrite = new CheckBox();
            chkWrite.Text = "이 프로그램에서 일정도 적기 (구글에 일정 관리 권한도 요청)";
            chkWrite.AutoSize = true;
            pnlLogin.Controls.Add(chkWrite);
            hintWrite = MakeHint("켜거나 끈 뒤에는 ② 로 다시 로그인해야 바뀝니다. 끄면 읽기 권한만 요청합니다.", 440);
            pnlLogin.Controls.Add(hintWrite);

            pnlOAuth = MakeStack(22);
            FlowLayoutPanel r2 = MakeRow();
            btnLogin = MakeButton("② 구글 로그인");
            btnLogin.Click += delegate(object o, EventArgs e) { LoginClicked(); };
            btnLogout = MakeButton("연결 끊기");
            btnLogout.Click += delegate(object o, EventArgs e) { LogoutClicked(); };
            lblLogin = MakeLabel("");
            r2.Controls.Add(btnLogin);
            r2.Controls.Add(btnLogout);
            r2.Controls.Add(lblLogin);
            pnlLogin.Controls.Add(r2);
            root.Controls.Add(pnlLogin, 0, 2);

            chkFollowGoogle = new CheckBox();
            chkFollowGoogle.Text = "구글 캘린더 화면에서 체크해 둔 캘린더를 그대로 보여 주기";
            chkFollowGoogle.AutoSize = true;
            chkFollowGoogle.CheckedChanged += delegate(object o, EventArgs e) { UpdateEnabled(); };
            pnlOAuth.Controls.Add(chkFollowGoogle);

            FlowLayoutPanel r3 = MakeRow();
            clbCals = new CheckedListBox();
            clbCals.Size = Ui.S(360, 110);
            clbCals.CheckOnClick = true;
            clbCals.IntegralHeight = false;
            btnLoadCals = MakeButton("캘린더 목록 불러오기");
            btnLoadCals.Click += delegate(object o, EventArgs e) { LoadCalendarsAsync(); };
            r3.Controls.Add(clbCals);
            r3.Controls.Add(btnLoadCals);
            pnlOAuth.Controls.Add(r3);
            root.Controls.Add(pnlOAuth, 0, 3);

            rbIcal = new RadioButton();
            rbIcal.Text = "비공개 주소(iCal)로 연결";
            rbIcal.AutoSize = true;
            rbIcal.Margin = Ui.P(3, 10, 3, 3);
            rbIcal.CheckedChanged += delegate(object o, EventArgs e) { UpdateEnabled(); };
            root.Controls.Add(rbIcal, 0, 4);
            root.Controls.Add(MakeIndentedHint("준비가 간단합니다. 색은 아래 규칙으로 칠합니다.", 460), 0, 5);

            // 비공개 주소 칸: 목록 줄만 늘어나고 나머지는 제 크기
            pnlIcal = new TableLayoutPanel();
            pnlIcal.ColumnCount = 1;
            pnlIcal.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pnlIcal.RowCount = 4;
            pnlIcal.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            pnlIcal.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pnlIcal.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pnlIcal.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pnlIcal.Dock = DockStyle.Fill;
            pnlIcal.Margin = Ui.P(22, 0, 0, 8);

            TableLayoutPanel listRow = new TableLayoutPanel();
            listRow.ColumnCount = 2;
            listRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            listRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            listRow.RowCount = 1;
            listRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            listRow.Dock = DockStyle.Fill;
            listRow.Margin = Ui.P(0);
            listRow.MinimumSize = Ui.S(0, 150);   // 창을 줄여도 여섯 줄쯤은 보이게

            lvFeeds = new ListView();
            lvFeeds.View = View.Details;
            lvFeeds.FullRowSelect = true;
            lvFeeds.HideSelection = false;
            lvFeeds.MultiSelect = false;
            lvFeeds.Dock = DockStyle.Fill;
            lvFeeds.Columns.Add("이름", Ui.S(200));
            lvFeeds.Columns.Add("색", Ui.S(80));
            lvFeeds.Columns.Add("종류", Ui.S(70));
            lvFeeds.SizeChanged += delegate(object o, EventArgs e) { FitFeedColumns(); };
            TableLayoutPanel feedButtons = MakeStack(0);
            Button btnAdd = MakeButton("주소 추가…");
            Button btnRemove = MakeButton("지우기");
            btnAdd.Click += delegate(object o, EventArgs e) { AddFeed(); };
            btnRemove.Click += delegate(object o, EventArgs e) { RemoveFeed(); };
            feedButtons.Controls.Add(btnAdd);
            feedButtons.Controls.Add(btnRemove);
            listRow.Controls.Add(lvFeeds, 0, 0);
            listRow.Controls.Add(feedButtons, 1, 0);
            pnlIcal.Controls.Add(listRow, 0, 0);

            chkHoliday = new CheckBox();
            chkHoliday.Text = "대한민국 공휴일도 표시 (구글의 공개 공휴일 캘린더)";
            chkHoliday.AutoSize = true;
            pnlIcal.Controls.Add(chkHoliday, 0, 1);

            FlowLayoutPanel r5 = MakeRow();
            r5.Controls.Add(MakeLabel("제목에"));
            txtDone = new TextBox();
            txtDone.Width = Ui.S(90);
            txtDone.Margin = Ui.P(3, 4, 3, 3);
            r5.Controls.Add(txtDone);
            r5.Controls.Add(MakeLabel("가 들어 있으면 이 색으로:"));
            btnDoneColor = MakeColorButton();
            btnDoneColor.Click += delegate(object o, EventArgs e) { PickColor(btnDoneColor); };
            r5.Controls.Add(btnDoneColor);
            pnlIcal.Controls.Add(r5, 0, 2);
            pnlIcal.Controls.Add(MakeHint("비공개 주소는 비밀번호처럼 다뤄 주세요. 이 PC 의 윈도우 계정으로만 풀 수 있게 보호해서 저장하고, 화면에는 다시 보여 주지 않습니다.", 460), 0, 3);
            root.Controls.Add(pnlIcal, 0, 6);

            // 비공개 주소로 읽으면서 일정만 구글 로그인으로 바로 넣는 길(선택)
            pnlWriteHead = MakeStack(22);
            pnlWriteHead.Margin = Ui.P(22, 4, 0, 0);
            Label writeTitle = MakeLabel("이 프로그램에서 일정을 바로 넣으려면 (선택)");
            writeTitle.Font = new Font(Font, FontStyle.Bold);
            pnlWriteHead.Controls.Add(writeTitle);
            pnlWriteHead.Controls.Add(MakeHint("비공개 주소는 읽기 전용입니다. 아래 ①, ② 로 구글 로그인을 해 두면, 읽기는 비공개 주소 그대로 두고 '일정 적기…'에서 구글 캘린더에 바로 넣습니다. 하지 않으면 브라우저의 구글 캘린더 화면으로 넘겨서 저장합니다.", 470));
            root.Controls.Add(pnlWriteHead, 0, 7);

            root.Controls.Add(MakeHint("일정 적기를 켜지 않으면 구글 캘린더를 읽기만 합니다. 준비 순서는 함께 드린 설명서에 있습니다.", 480), 0, 9);
        }

        // 목록 폭이 바뀌면 '이름' 열이 남는 폭을 차지하게 합니다.
        void FitFeedColumns()
        {
            try
            {
                if (lvFeeds == null || lvFeeds.Columns.Count < 3) return;
                int rest = lvFeeds.ClientSize.Width - lvFeeds.Columns[1].Width - lvFeeds.Columns[2].Width - Ui.S(4);
                int min = Ui.S(120);
                lvFeeds.Columns[0].Width = rest > min ? rest : min;
            }
            catch (Exception ex) { Log.Error("목록 열 폭", ex); }
        }

        static Button MakeColorButton()
        {
            Button b = new Button();
            b.Size = Ui.S(54, 24);
            b.FlatStyle = FlatStyle.Flat;
            b.Margin = Ui.P(3, 3, 3, 3);
            b.Text = "";
            return b;
        }

        void PickColor(Button target)
        {
            using (ColorDialog dlg = new ColorDialog())
            {
                dlg.Color = target.BackColor;
                dlg.FullOpen = true;
                if (dlg.ShowDialog(this) == DialogResult.OK) target.BackColor = dlg.Color;
            }
        }

        // ---------- 화면 탭 ----------

        void BuildLookPage(TabPage page)
        {
            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 2;
            t.AutoScroll = true;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            page.Controls.Add(t);

            cbTheme = MakeCombo(new string[] { "어두운 바탕", "밝은 바탕" });
            AddRow(t, "달력 색", cbTheme);

            FlowLayoutPanel bg = MakeRow();
            cbBgKind = MakeCombo(new string[] { "단색", "그림 파일" });
            cbBgKind.SelectedIndexChanged += delegate(object o, EventArgs e) { UpdateEnabled(); };
            btnBgColor = MakeColorButton();
            btnBgColor.Click += delegate(object o, EventArgs e) { PickColor(btnBgColor); };
            btnBgImage = MakeButton("그림 고르기…");
            btnBgImage.Click += delegate(object o, EventArgs e) { ChooseBackgroundImage(); };
            bg.Controls.Add(cbBgKind);
            bg.Controls.Add(btnBgColor);
            bg.Controls.Add(btnBgImage);
            AddRow(t, "달력 뒤 배경", bg);

            lblBgImage = MakeHint("", 430);
            AddRow(t, "", lblBgImage);

            numOpacity = MakeNumber(20, 100);
            AddRow(t, "달력 판 불투명도(%)", numOpacity, "그림 배경일 때만 쓰입니다. 낮출수록 뒤 그림이 비칩니다.");

            FlowLayoutPanel margins = MakeRow();
            int mm = Settings.MaxMargin;
            numLeft = MakeNumber(0, mm); numTop = MakeNumber(0, mm); numRight = MakeNumber(0, mm); numBottom = MakeNumber(0, mm);
            margins.Controls.Add(MakeLabel("왼쪽")); margins.Controls.Add(numLeft);
            margins.Controls.Add(MakeLabel("위")); margins.Controls.Add(numTop);
            margins.Controls.Add(MakeLabel("오른쪽")); margins.Controls.Add(numRight);
            margins.Controls.Add(MakeLabel("아래")); margins.Controls.Add(numBottom);
            Button btnPosition = MakeButton("마우스로 정하기…");
            btnPosition.Click += delegate(object o, EventArgs e)
            {
                Action h = PositionRequested;
                if (h != null) h();
            };
            AddRow(t, "달력 자리 · 여백(화면의 %)", margins);
            AddRow(t, "", btnPosition, "여백이 달력의 자리와 크기를 정합니다. '마우스로 정하기…'를 누르면 바탕화면에 틀이 떠서 끌어 옮길 수 있습니다(정하면 바로 적용). 왼쪽+오른쪽, 위+아래는 각각 80 까지.");

            cbFont = new ComboBox();
            cbFont.DropDownStyle = ComboBoxStyle.DropDown;
            cbFont.Width = Ui.S(200);
            cbFont.Items.AddRange(new object[] { "맑은 고딕", "나눔고딕", "나눔바른고딕", "Pretendard", "굴림" });
            AddRow(t, "글꼴", cbFont);

            numFontScale = MakeNumber(50, 250);
            numFontScale.Increment = 5;
            AddRow(t, "글자 크기(%)", numFontScale);

            cbLines = MakeCombo(new string[] { "한 줄 (넘치면 …)", "두 줄까지" });
            AddRow(t, "일정 제목", cbLines);

            cbWeekStart = MakeCombo(new string[] { "일요일", "월요일" });
            AddRow(t, "한 주의 시작", cbWeekStart);

            numRefresh = MakeNumber(1, 240);
            AddRow(t, "갱신 시간(분)", numRefresh, "구글 캘린더를 몇 분마다 새로 읽을지 정합니다. 1~240분.");

            cbMonitors = MakeCombo(new string[] { "주 모니터에만", "모든 모니터에" });
            cbMonitors.Width = Ui.S(280);
            AddRow(t, "달력을 보여 줄 화면", cbMonitors, "달력을 그리지 않는 모니터의 배경화면은 건드리지 않습니다. 모니터 번호는 왼쪽 화면부터 셉니다. 고른 모니터가 연결돼 있지 않을 때는 주 모니터에 그립니다.");
        }

        // 화면 목록을 지금 연결된 모니터로 채우고, 설정값에 맞는 줄을 고릅니다.
        void FillMonitors()
        {
            cbMonitors.Items.Clear();
            monitorIds.Clear();
            cbMonitors.Items.Add("주 모니터에만");
            cbMonitors.Items.Add("모든 모니터에");
            try
            {
                List<MonitorInfo> list = Wallpaper.ListMonitors();
                if (list.Count > 1)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (list[i].Id.Length == 0) continue;
                        cbMonitors.Items.Add(Wallpaper.Describe(list[i], i + 1) + "에만");
                        monitorIds.Add(list[i].Id);
                    }
                }
            }
            catch (Exception ex) { Log.Error("모니터 목록", ex); }
            int sel = 0;
            if (s.AllMonitors) sel = 1;
            else if (s.MonitorId.Length > 0)
            {
                int at = -1;
                for (int i = 0; i < monitorIds.Count; i++)
                    if (string.Equals(monitorIds[i], s.MonitorId, StringComparison.OrdinalIgnoreCase)) { at = i; break; }
                if (at < 0)
                {
                    // 전에 고른 모니터가 지금은 연결돼 있지 않음: 고른 것을 잃지 않게 한 줄로 남깁니다.
                    cbMonitors.Items.Add("전에 고른 모니터에만 (지금은 연결 안 됨)");
                    monitorIds.Add(s.MonitorId);
                    at = monitorIds.Count - 1;
                }
                sel = 2 + at;
            }
            cbMonitors.SelectedIndex = sel;
        }

        // '달력 위치 정하기'로 자리가 바뀌었을 때 열려 있는 설정 창의 값도 맞춥니다(나중에 저장할 때 옛 값으로 되돌아가지 않게).
        public void SetPosition(Settings current)
        {
            if (IsDisposed) return;
            s.MarginLeft = current.MarginLeft; s.MarginTop = current.MarginTop;
            s.MarginRight = current.MarginRight; s.MarginBottom = current.MarginBottom;
            s.AllMonitors = current.AllMonitors;
            s.MonitorId = current.MonitorId;
            numLeft.Value = s.MarginLeft; numTop.Value = s.MarginTop; numRight.Value = s.MarginRight; numBottom.Value = s.MarginBottom;
            FillMonitors();
        }

        static ComboBox MakeCombo(string[] items)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.Width = Ui.S(160);
            c.Items.AddRange(items);
            c.Margin = Ui.P(3, 4, 3, 3);
            return c;
        }

        static NumericUpDown MakeNumber(int min, int max)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min;
            n.Maximum = max;
            n.Width = Ui.S(60);
            n.Margin = Ui.P(3, 4, 8, 3);
            return n;
        }

        static void AddRow(TableLayoutPanel t, string label, Control control)
        {
            AddRow(t, label, control, null);
        }

        static void AddRow(TableLayoutPanel t, string label, Control control, string hint)
        {
            int row = t.RowCount;
            t.RowCount = row + 1;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label l = MakeLabel(label);
            l.Margin = Ui.P(3, 8, 12, 3);
            t.Controls.Add(l, 0, row);
            if (hint == null)
            {
                t.Controls.Add(control, 1, row);
            }
            else
            {
                TableLayoutPanel stack = MakeStack(0);
                stack.Margin = Ui.P(0);
                stack.Controls.Add(control);
                stack.Controls.Add(MakeHint(hint, 430));
                t.Controls.Add(stack, 1, row);
            }
        }

        // ---------- 값 싣기 / 읽기 ----------

        void LoadValues()
        {
            rbOAuth.Checked = s.Mode != "ical";
            rbIcal.Checked = s.Mode == "ical";
            chkFollowGoogle.Checked = s.CalendarIds.Count == 0;
            chkWrite.Checked = s.AllowWrite;
            RefreshOAuthLabels();

            lvFeeds.Items.Clear();
            int dupRows = 0;
            foreach (FeedConfig f in s.Feeds)
            {
                if (FindSameFeed(f) != null) { dupRows++; continue; }   // 같은 주소가 두 번 저장돼 있으면 한 줄만
                lvFeeds.Items.Add(MakeFeedItem(f));
            }
            if (dupRows > 0) SetStatus("같은 주소가 두 번 들어 있어 한 줄로 합쳤습니다. '저장하고 적용'을 누르면 정리됩니다.");
            chkHoliday.Checked = s.ShowKoreanHolidays;
            txtDone.Text = s.DoneMarker;
            btnDoneColor.BackColor = ColorUtil.Parse(s.DoneColor, Color.FromArgb(97, 97, 97));

            cbTheme.SelectedIndex = s.Theme == "light" ? 1 : 0;
            cbBgKind.SelectedIndex = s.BackgroundKind == "image" ? 1 : 0;
            btnBgColor.BackColor = ColorUtil.Parse(s.BackgroundColor, Color.FromArgb(20, 23, 28));
            lblBgImage.Text = s.BackgroundImagePath;
            numOpacity.Value = s.PanelOpacity;
            numLeft.Value = s.MarginLeft; numTop.Value = s.MarginTop; numRight.Value = s.MarginRight; numBottom.Value = s.MarginBottom;
            cbFont.Text = s.FontName;
            numFontScale.Value = s.FontScale;
            cbLines.SelectedIndex = s.TitleLines > 1 ? 1 : 0;
            cbWeekStart.SelectedIndex = s.WeekStartsMonday ? 1 : 0;
            numRefresh.Value = s.RefreshMinutes;
            FillMonitors();

            if (s.Mode == "oauth" && GoogleAuth.HasToken) LoadCalendarsAsync();
        }

        ListViewItem MakeFeedItem(FeedConfig f)
        {
            ListViewItem item = new ListViewItem(new string[] { f.Name, f.Color, f.Holiday ? "공휴일" : "일정" });
            item.Tag = f;
            item.UseItemStyleForSubItems = false;
            item.SubItems[1].BackColor = ColorUtil.Parse(f.Color, Color.Gray);
            item.SubItems[1].ForeColor = ColorUtil.TextOn(item.SubItems[1].BackColor);
            return item;
        }

        void RefreshOAuthLabels()
        {
            bool hasClient = GoogleAuth.HasClient;
            bool hasToken = GoogleAuth.HasToken;
            lblClient.Text = hasClient ? "파일을 받아 두었습니다" : "아직 없습니다";
            if (!loginRunning) lblLogin.Text = hasToken ? (GoogleAuth.CanWrite ? "연결돼 있습니다 · 일정 적기 가능" : "연결돼 있습니다 · 읽기만") : "연결 전입니다";
            btnLogin.Text = loginRunning ? "로그인 취소" : (hasToken ? "② 다시 로그인" : "② 구글 로그인");
        }

        void UpdateEnabled()
        {
            if (pnlOAuth == null || pnlIcal == null || cbBgKind == null) return;
            bool oauth = rbOAuth.Checked;
            pnlOAuth.Enabled = oauth;
            pnlIcal.Enabled = !oauth;
            // 고른 방식의 칸만 보여 줍니다(창이 길어져 글자가 잘리거나 스크롤이 생기지 않게).
            pnlOAuth.Visible = oauth;
            pnlIcal.Visible = !oauth;
            // 구글 로그인 칸은 두 방식이 같이 씁니다. 비공개 주소 방식에서는 일정 넣기 전용이라 권한 체크 칸을 숨깁니다.
            pnlWriteHead.Visible = !oauth;
            chkWrite.Visible = oauth;
            hintWrite.Visible = oauth;
            int loginRow = oauth ? 2 : 8;
            if (connectRoot.GetRow(pnlLogin) != loginRow) connectRoot.SetRow(pnlLogin, loginRow);
            bool hasClient = GoogleAuth.HasClient;
            bool hasToken = GoogleAuth.HasToken;
            btnLogin.Enabled = hasClient;
            btnLogout.Enabled = hasToken && !loginRunning;
            btnLoadCals.Enabled = hasToken && !loginRunning && !chkFollowGoogle.Checked;
            clbCals.Enabled = !chkFollowGoogle.Checked;
            bool image = cbBgKind.SelectedIndex == 1;
            btnBgImage.Enabled = image;
            numOpacity.Enabled = image;
        }

        bool ReadValues()
        {
            if (rbOAuth.Checked)
            {
                if (!GoogleAuth.HasToken)
                {
                    MessageBox.Show(this, "아직 구글 로그인이 끝나지 않았습니다. ①, ② 를 먼저 해 주세요.", Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return false;
                }
                s.Mode = "oauth";
                s.CalendarIds.Clear();
                if (!chkFollowGoogle.Checked)
                {
                    foreach (object item in clbCals.CheckedItems)
                    {
                        CalendarItem ci = item as CalendarItem;
                        if (ci != null) s.CalendarIds.Add(ci.Info.Id);
                    }
                    if (s.CalendarIds.Count == 0)
                    {
                        MessageBox.Show(this, "보여 줄 캘린더를 하나 이상 체크하거나, '구글 캘린더 화면에서 체크해 둔 캘린더를 그대로'를 켜 주세요.", Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return false;
                    }
                }
            }
            else
            {
                s.Feeds.Clear();
                foreach (ListViewItem item in lvFeeds.Items)
                {
                    FeedConfig f = item.Tag as FeedConfig;
                    if (f != null) s.Feeds.Add(f);
                }
                if (s.Feeds.Count == 0)
                {
                    MessageBox.Show(this, "비공개 주소를 하나 이상 추가해 주세요.", Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return false;
                }
                s.Mode = "ical";
            }
            s.AllowWrite = chkWrite.Checked;
            s.ShowKoreanHolidays = chkHoliday.Checked;
            s.DoneMarker = txtDone.Text.Trim();
            s.DoneColor = ColorUtil.ToHex(btnDoneColor.BackColor);

            s.Theme = cbTheme.SelectedIndex == 1 ? "light" : "dark";
            s.BackgroundKind = cbBgKind.SelectedIndex == 1 ? "image" : "color";
            s.BackgroundColor = ColorUtil.ToHex(btnBgColor.BackColor);
            s.BackgroundImagePath = lblBgImage.Text;
            if (s.BackgroundKind == "image" && s.BackgroundImagePath.Length == 0)
            {
                MessageBox.Show(this, "배경으로 쓸 그림 파일을 골라 주세요.", Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            s.PanelOpacity = (int)numOpacity.Value;
            s.MarginLeft = (int)numLeft.Value; s.MarginTop = (int)numTop.Value;
            s.MarginRight = (int)numRight.Value; s.MarginBottom = (int)numBottom.Value;
            s.FontName = cbFont.Text.Trim();
            s.FontScale = (int)numFontScale.Value;
            s.TitleLines = cbLines.SelectedIndex == 1 ? 2 : 1;
            s.WeekStartsMonday = cbWeekStart.SelectedIndex == 1;
            s.RefreshMinutes = (int)numRefresh.Value;
            int mon = cbMonitors.SelectedIndex;
            s.AllMonitors = mon == 1;
            s.MonitorId = mon >= 2 && mon - 2 < monitorIds.Count ? monitorIds[mon - 2] : "";
            s.Normalize();
            return true;
        }

        void SaveAndApply()
        {
            if (!ReadValues()) return;
            Action<Settings> handler = Saved;
            if (handler != null) handler(s.Clone());
            lblStatus.Text = "저장했습니다. 잠시 뒤 바탕화면에 반영됩니다.";
        }

        // ---------- 구글 로그인 ----------

        void ChooseClientFile()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "구글 클라우드에서 내려받은 클라이언트 파일(client_secret_….json)";
                dlg.Filter = "JSON 파일 (*.json)|*.json|모든 파일 (*.*)|*.*";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    GoogleAuth.ImportClientFile(dlg.FileName);
                    MessageBox.Show(this, "클라이언트 파일을 받아 두었습니다. 이제 ② 구글 로그인을 눌러 주세요.\n\n내려받은 원래 파일은 지워도 됩니다.", Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            RefreshOAuthLabels();
            UpdateEnabled();
        }

        void LoginClicked()
        {
            if (loginRunning)
            {
                cancelLogin = true;
                return;
            }
            loginRunning = true;
            cancelLogin = false;
            // 일정 적기를 켰을 때만 쓰기 권한도 요청. 비공개 주소 방식에서의 로그인은 일정 넣기가 목적이라 늘 요청합니다.
            GoogleAuth.RequestWrite = chkWrite.Checked || rbIcal.Checked;
            lblLogin.Text = "브라우저에서 로그인해 주세요…";
            RefreshOAuthLabels();
            UpdateEnabled();
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                string error = null;
                bool cancelled = false;
                try { GoogleAuth.Login(delegate { return cancelLogin || IsDisposed; }); }
                catch (OperationCanceledException ex) { cancelled = true; error = ex.Message; }
                catch (Exception ex) { error = ex.Message; Log.Error("구글 로그인", ex); }
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        loginRunning = false;
                        RefreshOAuthLabels();
                        UpdateEnabled();
                        if (error != null)
                        {
                            lblLogin.Text = cancelled ? "로그인하지 않았습니다" : "로그인하지 못했습니다";
                            if (!cancelled) MessageBox.Show(this, error, Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        else
                        {
                            Activate();
                            LoadCalendarsAsync();
                        }
                    }));
                }
                catch (Exception) { }   // 창이 이미 닫힘
            });
        }

        void LogoutClicked()
        {
            if (MessageBox.Show(this, "구글 연결을 끊을까요? 이 PC 에 저장한 로그인 정보를 지우고, 구글 쪽에도 권한을 되돌려 달라고 요청합니다.", Program.Title,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Cursor = Cursors.WaitCursor;
            try { GoogleAuth.Logout(); }
            finally { Cursor = Cursors.Default; }
            clbCals.Items.Clear();
            calendars.Clear();
            RefreshOAuthLabels();
            UpdateEnabled();
        }

        class CalendarItem
        {
            public CalendarInfo Info;
            public override string ToString() { return Info.Name; }
        }

        void LoadCalendarsAsync()
        {
            lblLogin.Text = "캘린더 목록을 읽는 중…";
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                List<CalendarInfo> list = null;
                string error = null;
                try { list = GoogleApi.ListCalendars(); }
                catch (Exception ex) { error = ex.Message; Log.Error("캘린더 목록", ex); }
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (error != null)
                        {
                            lblLogin.Text = "캘린더 목록을 읽지 못했습니다";
                            MessageBox.Show(this, error, Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            RefreshOAuthLabels();
                            UpdateEnabled();
                            return;
                        }
                        calendars = list;
                        clbCals.Items.Clear();
                        foreach (CalendarInfo c in list)
                        {
                            CalendarItem item = new CalendarItem();
                            item.Info = c;
                            bool check = s.CalendarIds.Count > 0 ? s.CalendarIds.Contains(c.Id) : c.Selected;
                            clbCals.Items.Add(item, check);
                        }
                        lblLogin.Text = "연결돼 있습니다 · 캘린더 " + list.Count + "개";
                        UpdateEnabled();
                    }));
                }
                catch (Exception) { }
            });
        }

        // ---------- 비공개 주소 ----------

        void AddFeed()
        {
            using (FeedDialog dlg = new FeedDialog(Icon))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                ListViewItem same = FindSameFeed(dlg.Result);
                if (same != null)
                {
                    same.Selected = true;
                    MessageBox.Show(this, "이미 목록에 있는 주소입니다('" + same.Text + "'). 같은 주소는 한 번만 넣으면 됩니다.", Program.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                lvFeeds.Items.Add(MakeFeedItem(dlg.Result));
            }
        }

        // 목록에 같은 주소가 이미 있으면 그 줄을 돌려줍니다.
        ListViewItem FindSameFeed(FeedConfig f)
        {
            string key = CalendarService.NormalizeUrl(Secret.Unprotect(f.UrlProtected));
            if (key.Length == 0) return null;
            foreach (ListViewItem item in lvFeeds.Items)
            {
                FeedConfig other = item.Tag as FeedConfig;
                if (other == null) continue;
                if (CalendarService.NormalizeUrl(Secret.Unprotect(other.UrlProtected)) == key) return item;
            }
            return null;
        }

        void RemoveFeed()
        {
            if (lvFeeds.SelectedItems.Count == 0) return;
            lvFeeds.Items.Remove(lvFeeds.SelectedItems[0]);
        }

        void ChooseBackgroundImage()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "달력 뒤에 깔 그림";
                dlg.Filter = "그림 파일 (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp|모든 파일 (*.*)|*.*";
                if (dlg.ShowDialog(this) == DialogResult.OK) lblBgImage.Text = dlg.FileName;
            }
        }

        // 화면보다 창이 크면 화면 안에 들어오게 줄이고 가운데에 둡니다.
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            try
            {
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                if (MinimumSize.Width > wa.Width || MinimumSize.Height > wa.Height)
                    MinimumSize = new Size(Math.Min(MinimumSize.Width, wa.Width), Math.Min(MinimumSize.Height, wa.Height));
                int w = Math.Min(Width, wa.Width), h = Math.Min(Height, wa.Height);
                if (w != Width || h != Height) Size = new Size(w, h);
                Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);
                FitFeedColumns();
            }
            catch (Exception ex)
            {
                Log.Error("설정 창 위치", ex);
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            cancelLogin = true;
            base.OnFormClosed(e);
        }
    }

    // 비공개 주소 하나를 넣는 작은 창
    class FeedDialog : Form
    {
        public FeedConfig Result;
        readonly TextBox txtName, txtUrl;
        readonly Button btnColor;
        readonly CheckBox chkHoliday;

        public FeedDialog(Icon icon)
        {
            Text = "비공개 주소 추가";
            if (icon != null) Icon = icon;
            Font = Ui.DialogFont;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = Ui.S(520, 250);
            Padding = Ui.P(12);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 2;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(t);

            txtName = new TextBox();
            txtName.Width = Ui.S(240);
            txtName.Text = "내 일정";
            AddRow(t, "이름", txtName);

            txtUrl = new TextBox();
            txtUrl.Width = Ui.S(380);
            txtUrl.UseSystemPasswordChar = true;   // 붙여 넣은 주소가 화면에 보이지 않게
            AddRow(t, "주소", txtUrl);

            Label hint = new Label();
            hint.AutoSize = true;
            hint.MaximumSize = Ui.S(380, 0);
            hint.ForeColor = SystemColors.GrayText;
            hint.Text = "구글 캘린더 > 설정 > 내 캘린더 이름 > 캘린더 통합 > 'iCal 형식의 비공개 주소'를 복사해 붙여 넣으세요.";
            AddRow(t, "", hint);

            btnColor = new Button();
            btnColor.Size = Ui.S(54, 24);
            btnColor.FlatStyle = FlatStyle.Flat;
            btnColor.BackColor = Color.FromArgb(213, 0, 0);
            btnColor.Click += delegate(object o, EventArgs e)
            {
                using (ColorDialog dlg = new ColorDialog())
                {
                    dlg.Color = btnColor.BackColor;
                    dlg.FullOpen = true;
                    if (dlg.ShowDialog(this) == DialogResult.OK) btnColor.BackColor = dlg.Color;
                }
            };
            AddRow(t, "일정 색", btnColor);

            chkHoliday = new CheckBox();
            chkHoliday.AutoSize = true;
            chkHoliday.Text = "공휴일 캘린더입니다 (쉬는 날 숫자를 빨갛게)";
            AddRow(t, "", chkHoliday);

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.Dock = DockStyle.Bottom;
            buttons.AutoSize = true;
            Button cancel = new Button();
            cancel.Text = "취소";
            cancel.AutoSize = true;
            cancel.DialogResult = DialogResult.Cancel;
            Button ok = new Button();
            ok.Text = "추가";
            ok.AutoSize = true;
            ok.Click += delegate(object o, EventArgs e) { Accept(); };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            Controls.Add(buttons);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        static void AddRow(TableLayoutPanel t, string label, Control c)
        {
            int row = t.RowCount;
            t.RowCount = row + 1;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label l = new Label();
            l.Text = label;
            l.AutoSize = true;
            l.Margin = Ui.P(3, 7, 12, 3);
            t.Controls.Add(l, 0, row);
            t.Controls.Add(c, 1, row);
        }

        void Accept()
        {
            string name = txtName.Text.Trim();
            string url = txtUrl.Text.Trim();
            if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url.Substring(9);
            if (name.Length == 0)
            {
                MessageBox.Show(this, "이름을 적어 주세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.IndexOf(' ') >= 0 || url.Length < 20)
            {
                MessageBox.Show(this, "주소는 https:// 로 시작해야 합니다. 구글 캘린더의 'iCal 형식의 비공개 주소'를 그대로 붙여 넣어 주세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            FeedConfig f = new FeedConfig();
            f.Name = name;
            f.UrlProtected = Secret.Protect(url);
            f.Color = ColorUtil.ToHex(btnColor.BackColor);
            f.Holiday = chkHoliday.Checked;
            Result = f;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    // 갱신 시간(구글 캘린더를 새로 읽는 간격)만 바꾸는 작은 창
    class RefreshDialog : Form
    {
        public event Action<int> Saved;
        readonly NumericUpDown num;

        public RefreshDialog(Icon icon, int minutes)
        {
            Text = "갱신 시간 바꾸기";
            if (icon != null) Icon = icon;
            Font = Ui.DialogFont;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = Ui.S(400, 190);
            Padding = Ui.P(14);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 1;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(t);

            Label q = new Label();
            q.AutoSize = true;
            q.MaximumSize = Ui.S(360, 0);
            q.Text = "구글 캘린더를 몇 분마다 새로 읽을까요?";
            q.Margin = Ui.P(3, 3, 3, 8);
            t.Controls.Add(q);

            FlowLayoutPanel row = new FlowLayoutPanel();
            row.AutoSize = true;
            row.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            row.WrapContents = false;
            row.Margin = Ui.P(0);
            num = new NumericUpDown();
            num.Minimum = 1;
            num.Maximum = 240;
            num.Width = Ui.S(70);
            num.Value = Math.Max(1, Math.Min(240, minutes));
            Label unit = new Label();
            unit.AutoSize = true;
            unit.Text = "분마다";
            unit.Margin = Ui.P(3, 6, 3, 3);
            row.Controls.Add(num);
            row.Controls.Add(unit);
            t.Controls.Add(row);

            Label hint = new Label();
            hint.AutoSize = true;
            hint.MaximumSize = Ui.S(360, 0);
            hint.ForeColor = SystemColors.GrayText;
            hint.Margin = Ui.P(3, 8, 3, 3);
            hint.Text = "1분부터 240분까지 넣을 수 있습니다. 지금은 " + minutes + "분마다 읽고 있습니다. 저장하면 바로 한 번 읽고 그다음부터 새 간격으로 읽습니다.";
            t.Controls.Add(hint);

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.Dock = DockStyle.Bottom;
            buttons.AutoSize = true;
            Button cancel = new Button();
            cancel.Text = "취소";
            cancel.AutoSize = true;
            cancel.Click += delegate(object o, EventArgs e) { Close(); };
            Button ok = new Button();
            ok.Text = "저장";
            ok.AutoSize = true;
            ok.Click += delegate(object o, EventArgs e)
            {
                int v = (int)num.Value;
                Action<int> h = Saved;
                if (h != null) h(v);
                Close();
            };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            Controls.Add(buttons);
            AcceptButton = ok;
            CancelButton = cancel;
        }
    }

    // 화면 배율: 96dpi 기준으로 적은 픽셀 값을 실제 화면에 맞게 키웁니다.
    static class Ui
    {
        static float k;
        static Font font;

        public static float K
        {
            get
            {
                if (k <= 0) k = Compute();
                return k;
            }
        }

        static float Compute()
        {
            float v = 1f;
            try
            {
                // 시험할 때만: DESKTOPGCAL_UISCALE=1.5 처럼 주면 그 배율을 흉내 냅니다.
                string over = Environment.GetEnvironmentVariable("DESKTOPGCAL_UISCALE");
                float f;
                if (!string.IsNullOrEmpty(over) && float.TryParse(over, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f))
                {
                    font = new Font(SystemFonts.MessageBoxFont.FontFamily, 9f * f, FontStyle.Regular, GraphicsUnit.Point);
                    return Clamp(f);
                }
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) v = g.DpiY / 96f;
                // 글꼴을 9pt 보다 크게 쓰는 PC 는 그만큼 더 키웁니다.
                float pt = SystemFonts.MessageBoxFont.SizeInPoints;
                if (pt > 9.5f) v *= pt / 9f;
            }
            catch (Exception ex) { Log.Error("화면 배율", ex); }
            return Clamp(v);
        }

        static float Clamp(float v) { return v < 1f ? 1f : (v > 4f ? 4f : v); }

        public static Font DialogFont
        {
            get
            {
                float unused = K;
                return font ?? SystemFonts.MessageBoxFont;
            }
        }

        public static int S(int v) { return (int)Math.Round(v * K); }
        public static Size S(int w, int h) { return new Size(S(w), S(h)); }
        public static Padding P(int all) { return new Padding(S(all)); }
        public static Padding P(int l, int t, int r, int b) { return new Padding(S(l), S(t), S(r), S(b)); }
    }

    // 일정 하나를 적어 구글 캘린더에 넣는 작은 창. 넣기만 하고, 고치거나 지우지 않습니다.
    class AddEventDialog : Form
    {
        public event Action<string, DateTime> Added;   // 구글에 바로 넣은 뒤(제목, 날짜)
        public event Action OpenedBrowser;   // 구글 캘린더 화면으로 넘긴 뒤
        readonly DateTimePicker dtp;
        readonly TextBox txtTitle;
        readonly Label lblMode, lblStatus;
        readonly Button btnAdd;
        bool busy;

        public AddEventDialog(Icon icon)
        {
            Text = "일정 적기";
            if (icon != null) Icon = icon;
            Font = Ui.DialogFont;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = Ui.S(460, 250);
            Padding = Ui.P(14);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 2;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(t);

            dtp = new DateTimePicker();
            dtp.Format = DateTimePickerFormat.Long;
            dtp.Width = Ui.S(230);
            dtp.Value = DateTime.Today;
            AddRow(t, "날짜", dtp);

            txtTitle = new TextBox();
            txtTitle.Width = Ui.S(340);
            txtTitle.MaxLength = 300;
            AddRow(t, "제목", txtTitle);

            lblMode = new Label();
            lblMode.AutoSize = true;
            lblMode.MaximumSize = new Size(Ui.S(340), 0);
            lblMode.ForeColor = SystemColors.GrayText;
            AddRow(t, "", lblMode);

            lblStatus = new Label();
            lblStatus.AutoSize = true;
            lblStatus.MaximumSize = new Size(Ui.S(340), 0);
            lblStatus.Margin = Ui.P(3, 8, 3, 3);
            AddRow(t, "", lblStatus);

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.Dock = DockStyle.Bottom;
            buttons.AutoSize = true;
            Button close = new Button();
            close.Text = "닫기";
            close.AutoSize = true;
            close.Click += delegate(object o, EventArgs e) { Close(); };
            btnAdd = new Button();
            btnAdd.AutoSize = true;
            btnAdd.Click += delegate(object o, EventArgs e) { AddClicked(); };
            buttons.Controls.Add(close);
            buttons.Controls.Add(btnAdd);
            Controls.Add(buttons);
            AcceptButton = btnAdd;
            CancelButton = close;
            RefreshMode();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            txtTitle.Focus();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (!busy) RefreshMode();   // 설정에서 로그인이 바뀌었을 수 있음
        }

        static void AddRow(TableLayoutPanel t, string label, Control c)
        {
            int row = t.RowCount;
            t.RowCount = row + 1;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label l = new Label();
            l.Text = label;
            l.AutoSize = true;
            l.Margin = Ui.P(3, 7, 12, 3);
            t.Controls.Add(l, 0, row);
            t.Controls.Add(c, 1, row);
        }

        void RefreshMode()
        {
            bool direct = GoogleAuth.CanWrite;
            btnAdd.Text = direct ? "구글 캘린더에 넣기" : "구글 캘린더에서 열기";
            lblMode.Text = direct
                ? "구글 캘린더(내 기본 캘린더)에 종일 일정으로 바로 넣습니다. 빨간색, 알림 없음. 넣으면 바탕화면 달력에도 곧바로 나옵니다."
                : "브라우저에 구글 캘린더의 새 일정 화면이 날짜와 제목이 채워진 채 열립니다. 거기서 '저장'을 눌러야 들어갑니다. 바로 넣으려면 설정 > 구글 연결에서 ①, ② 구글 로그인을 해 주세요.";
        }

        void AddClicked()
        {
            if (busy) return;
            string title = txtTitle.Text.Trim();
            DateTime day = dtp.Value.Date;
            if (title.Length == 0)
            {
                lblStatus.Text = "제목을 적어 주세요.";
                txtTitle.Focus();
                return;
            }
            if (!GoogleAuth.CanWrite)
            {
                OpenInBrowser(title, day);
                return;
            }
            busy = true;
            btnAdd.Enabled = false;
            lblStatus.Text = "넣는 중…";
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                string error = null;
                try { GoogleApi.InsertAllDayEvent("primary", title, day, "11"); }
                catch (Exception ex) { error = ex.Message; Log.Error("일정 넣기", ex); }
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        busy = false;
                        btnAdd.Enabled = true;
                        if (error == null)
                        {
                            lblStatus.Text = "넣었습니다: " + day.ToString("M월 d일", System.Globalization.CultureInfo.InvariantCulture) + " " + title;
                            txtTitle.Text = "";
                            txtTitle.Focus();
                            Action<string, DateTime> h = Added;
                            if (h != null) h(title, day);
                        }
                        else
                        {
                            lblStatus.Text = "넣지 못했습니다.";
                            if (MessageBox.Show(this, error + "\r\n\r\n대신 구글 캘린더의 새 일정 화면을 열까요?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                                OpenInBrowser(title, day);
                        }
                    }));
                }
                catch (Exception) { }   // 창이 이미 닫힘
            });
        }

        void OpenInBrowser(string title, DateTime day)
        {
            try
            {
                System.Diagnostics.Process.Start(GoogleApi.NewEventUrl(title, day));
                lblStatus.Text = "브라우저에 열린 구글 캘린더에서 '저장'을 눌러 주세요. 저장한 뒤 다음에 새로 읽을 때 배경화면에 나옵니다.";
                txtTitle.Text = "";
                Action h = OpenedBrowser;
                if (h != null) h();
            }
            catch (Exception ex)
            {
                Log.Error("브라우저 열기", ex);
                lblStatus.Text = "브라우저를 열지 못했습니다: " + ex.Message;
            }
        }
    }
}
